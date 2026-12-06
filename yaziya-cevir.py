# Hızlı Not: a recorded voice note (WAV) to text, fully local (faster-whisper, CPU int8).
# HizliNot.exe starts this with --bekle as soon as recording starts: the model loads while
# the user speaks, then the WAV path arrives as one UTF-8 line on stdin (an empty line or
# a closed stdin means the note was dropped). The process ends after that one note.
# The audio is cleaned first (low rumble cut, mild noise reduction, level), then sozluk.txt
# becomes the prompt and duzeltmeler.txt ("wrong => right") is applied afterwards
# (case-insensitive, whole words). Both files sit next to this script.
# Prints the text (UTF-8) on stdout.
# Usage: python -I yaziya-cevir.py <wav> [--model turbo|small|medium] [--beam N] [--ham] [--zaman]
#        python -I yaziya-cevir.py --bekle [same options]
#   --ham: skip the audio cleaning (for comparing).
import os
import re
import sys
import time
import wave

# 2026-11-25: large-v3-turbo (int8, CPU) replaces small: far better Turkish on a poor laptop
# microphone, see README for the measurements. small and medium stay on disk (--model).
# Older notes: small was ~5 s for a 10 s note; greedy decoding (beam 1) halved that.
MODEL = "large-v3-turbo"
MODEL_NAMES = {"turbo": "large-v3-turbo"}
BEAM_SIZE = 5
TEMPERATURES = (0.0, 0.5)  # at most one retry, so a noisy stretch is not decoded six times over
PROMPT_TOKENS = 220        # Whisper reads at most ~223 prompt tokens; the rest would be cut
HERE = os.path.dirname(os.path.abspath(__file__))
VOICE_HOME = os.path.join(os.environ.get("LOCALAPPDATA", ""), "NightweftStudio", "voice")
LIB = os.path.join(VOICE_HOME, "py")
MODEL_DIR = os.path.join(VOICE_HOME, "models")
RATE = 16000


def read_lines(name):
    path = os.path.join(HERE, name)
    if not os.path.exists(path):
        return []
    with open(path, encoding="utf-8-sig") as f:
        return [line.strip() for line in f if line.strip() and not line.strip().startswith("#")]


def fold(text):
    """Lower case where I/ı/İ/i all meet (same idea as HizliNot.cs)."""
    return text.replace("İ", "i").replace("I", "i").lower().replace("ı", "i")


def build_prompt(count_tokens):
    """sozluk.txt -> one prompt that fits Whisper's window.

    Lines ending in . ! ? are sentences (written by hand, most important first). Other lines
    are single words or phrases (many learned by HizliNot.exe from the user's corrections,
    newest at the bottom). Words already inside a sentence are skipped; the rest go in front
    of the sentences as a short list. When it does not fit, the oldest words go first, then
    the sentences from the bottom up.
    """
    lines = read_lines("sozluk.txt")
    sentences = [line for line in lines if line[-1] in ".!?…"]
    covered = fold(" ".join(sentences))
    words, seen = [], set()
    for line in lines:
        key = fold(line)
        if line in sentences or key in seen or re.search(r"(?<!\w)" + re.escape(key) + r"(?!\w)", covered):
            continue
        seen.add(key)
        words.append(line)

    def join(ws, ss):
        head = (", ".join(ws) + ".") if ws else ""
        return " ".join(part for part in [head] + ss if part)

    while words and count_tokens(join(words, sentences)) > PROMPT_TOKENS:
        words.pop(0)
    while len(sentences) > 1 and count_tokens(join(words, sentences)) > PROMPT_TOKENS:
        sentences.pop()
    return join(words, sentences) or None


def load_corrections():
    rules = []
    for line in read_lines("duzeltmeler.txt"):
        if "=>" not in line:
            continue
        wrong, right = (part.strip() for part in line.split("=>", 1))
        if wrong:
            rules.append((wrong, right))
    # Longer phrases first, so "Night weft" is fixed before a rule for "Night" could touch it.
    rules.sort(key=lambda rule: len(rule[0]), reverse=True)
    return rules


def apply_corrections(text, rules):
    for wrong, right in rules:
        pattern = r"(?<!\w)" + r"\s+".join(re.escape(word) for word in wrong.split()) + r"(?!\w)"
        text = re.sub(pattern, lambda _m, r=right: r, text, flags=re.IGNORECASE)
    return text


def read_wav(path, np):
    with wave.open(path, "rb") as w:
        channels, width, rate = w.getnchannels(), w.getsampwidth(), w.getframerate()
        raw = w.readframes(w.getnframes())
    if width == 2:
        samples = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
    elif width == 1:
        samples = (np.frombuffer(raw, dtype=np.uint8).astype(np.float32) - 128.0) / 128.0
    else:
        raise SystemExit("Desteklenmeyen WAV: %d bayt örnek" % width)
    if channels > 1:
        samples = samples.reshape(-1, channels).mean(axis=1)
    if rate != RATE and len(samples):
        count = int(len(samples) * RATE / rate)
        samples = np.interp(np.linspace(0, len(samples) - 1, count), np.arange(len(samples)), samples)
    return samples.astype(np.float32)


def clean_audio(x, np):
    """Light clean-up for a poor laptop microphone; kept mild so Whisper is not confused.

    1. DC and rumble (fan, desk knocks, mains hum) below ~80 Hz are cut in one FFT.
    2. Steady background noise is lowered by spectral subtraction, at most ~10 dB, with
       the noise taken from the quietest frames (the pause before you start talking).
    3. The speech is brought to about -20 dBFS (a quiet microphone gets louder), peaks kept
       under full scale.
    """
    n = len(x)
    x = x.astype(np.float64) - float(np.mean(x))

    # 1. High-pass: 0 below 60 Hz, a smooth rise to 1 at 100 Hz.
    spectrum = np.fft.rfft(x)
    freqs = np.fft.rfftfreq(n, 1.0 / RATE)
    ramp = np.clip((freqs - 60.0) / 40.0, 0.0, 1.0)
    x = np.fft.irfft(spectrum * (0.5 - 0.5 * np.cos(np.pi * ramp)), n)

    # 2. Spectral subtraction on 32 ms frames, 50 % overlap (sqrt-Hann in and out).
    size, hop = 512, 256
    pad = (-(n + size) % hop) + size
    padded = np.concatenate([np.zeros(size // 2), x, np.zeros(pad - size // 2)])
    window = np.sqrt(0.5 - 0.5 * np.cos(2 * np.pi * np.arange(size) / size))
    count = (len(padded) - size) // hop + 1
    if count >= 20:
        index = np.arange(size)[None, :] + hop * np.arange(count)[:, None]
        frames = np.fft.rfft(padded[index] * window, axis=1)
        power = np.abs(frames) ** 2
        energy = power.sum(axis=1)
        quiet = power[np.argsort(energy)[: max(10, count // 10)]]
        noise = quiet.mean(axis=0)
        loud = np.median(energy[energy >= np.percentile(energy, 70)])
        if loud > 4.0 * noise.sum():  # only when the speech clearly stands above the noise
            gain = np.maximum(1.0 - 1.5 * noise[None, :] / np.maximum(power, 1e-12), 0.0)
            gain = np.sqrt(gain)
            # Smooth over time and frequency against "musical" noise, then floor at -10 dB.
            kernel = np.ones(3) / 3.0
            gain = np.apply_along_axis(lambda g: np.convolve(g, kernel, "same"), 0, gain)
            gain = np.apply_along_axis(lambda g: np.convolve(g, kernel, "same"), 1, gain)
            gain = np.maximum(gain, 0.316)
            out = np.fft.irfft(frames * gain, size, axis=1) * window
            y = np.zeros(len(padded))
            np.add.at(y, index, out)
            x = y[size // 2: size // 2 + n]

    # 3. Level: loudest third of 32 ms frames to -20 dBFS, at most +30 dB, peak under 0.97.
    frame_rms = np.sqrt(np.mean(x[: n // 512 * 512].reshape(-1, 512) ** 2, axis=1)) if n >= 512 else np.array([0.0])
    speech = np.percentile(frame_rms, 67) if len(frame_rms) else 0.0
    if speech > 1e-6:
        gain = min(0.1 / speech, 31.6)
        peak = float(np.max(np.abs(x))) * gain
        if peak > 0.97:
            gain *= 0.97 / peak
        x = x * gain
    return x.astype(np.float32)


def load_model(model_name, WhisperModel):
    return WhisperModel(
        model_name, device="cpu", compute_type="int8", download_root=MODEL_DIR,
        local_files_only=True, cpu_threads=min(8, os.cpu_count() or 4),
    )


def transcribe(model, samples, np, beam_size=BEAM_SIZE, clean=True):
    if clean:
        samples = clean_audio(samples, np)
    tokenizer = getattr(model, "hf_tokenizer", None)
    if tokenizer is not None:
        count = lambda text: len(tokenizer.encode(" " + text, add_special_tokens=False).ids)
    else:
        count = lambda text: len(text) // 2
    prompt = build_prompt(count)
    # The word list goes in as hotwords, not initial_prompt: with
    # condition_on_previous_text=False (Antigravity's 2026-11-22 change, kept: one misheard
    # window cannot drag the next into a repeat loop) initial_prompt only reaches the first
    # 30 s; hotwords reach every window of a long note.
    segments, _info = model.transcribe(
        samples, language="tr", vad_filter=True, hotwords=prompt,
        beam_size=beam_size, temperature=TEMPERATURES, condition_on_previous_text=False,
    )
    text = " ".join(segment.text.strip() for segment in segments).strip()
    return re.sub(r"\s+", " ", apply_corrections(text, load_corrections())).strip()


def main():
    args = sys.argv[1:]
    options = {"--model": MODEL, "--beam": str(BEAM_SIZE)}
    for flag in options:
        if flag in args:
            i = args.index(flag)
            options[flag] = args[i + 1]
            del args[i:i + 2]
    model_name = MODEL_NAMES.get(options["--model"], options["--model"])
    timing = "--zaman" in args
    waiting = "--bekle" in args
    clean = "--ham" not in args
    args = [a for a in args if a not in ("--zaman", "--bekle", "--ham")]
    if len(args) != (0 if waiting else 1):
        raise SystemExit("usage: yaziya-cevir.py <wav> | --bekle [--model turbo|small|medium] [--beam N] [--ham] [--zaman]")

    sys.stdout.reconfigure(encoding="utf-8")
    os.environ["HF_HUB_OFFLINE"] = "1"  # never touch the network; the models are already on disk
    sys.path.insert(0, LIB)
    started = time.perf_counter()
    import numpy
    from faster_whisper import WhisperModel

    model = load_model(model_name, WhisperModel)
    loaded = time.perf_counter()
    if waiting:
        wav = sys.stdin.buffer.readline().decode("utf-8-sig").strip()
        if not wav:
            return  # the note was dropped before it was sent
    else:
        wav = args[0]
    got = time.perf_counter()

    samples = read_wav(wav, numpy)
    if len(samples) < RATE * 0.3:
        return  # under 0.3 s: nothing said
    text = transcribe(model, samples, numpy, int(options["--beam"]), clean)
    done = time.perf_counter()
    sys.stdout.write(text)
    if timing:
        sys.stderr.write(
            "model=%s beam=%s temizlik=%s yukleme=%.2fs bekleme=%.2fs cevirme=%.2fs ses=%.1fs\n"
            % (model_name, options["--beam"], "acik" if clean else "kapali",
               loaded - started, got - loaded, done - got, len(samples) / RATE)
        )


if __name__ == "__main__":
    main()
