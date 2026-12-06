# Quick Note (Hızlı Not)

A tiny Windows tray app for capturing a thought in two seconds, by typing or by voice.
Press **AltGr+O**, a one-line box opens in the middle of the screen, type, press **Enter**: the note is saved with date and time and the box closes.
Voice notes are transcribed **fully offline** with Whisper, and the app learns from the corrections you make.

C# WinForms tray app (~1.1k lines) + Python speech-to-text worker (~250 lines).

> Built with Claude Code assistance. / Claude Code yardımıyla geliştirildi.

![Screenshot placeholder](docs/screenshot-1.png)
<!-- Ekran görüntüsü: AltGr+O kutusu ve tepsi simgesi buraya. -->

## English

### Features
- Global hotkey (`RegisterHotKey`), single-instance tray app that starts with Windows.
- Notes are appended to a plain Markdown checklist (`- [ ] 2026-11-10 14:32 | note`), easy to read by humans and scripts.
- **Voice notes**: press the hotkey again to record, once more to stop. The microphone audio is transcribed locally by faster-whisper `large-v3-turbo` (int8, CPU). No audio leaves the computer.
- **Latency trick**: the Python worker starts loading the model the moment recording starts, so a 10-second note is text in about 5-6 seconds.
- **Audio clean-up** before recognition: high-pass at 80 Hz, noise estimate from the leading silence, mild noise reduction and level normalisation.
- **Self-learning vocabulary**: if you fix 1-3 words in a transcription before saving, the app stores a `wrong => right` rule and adds the right word to the prompt dictionary. Rules are whole-word, case-insensitive and keep Turkish suffixes (`Klod'a` becomes `Claude'a`).
- Optional sync: saved notes can be queued and sent to a small self-hosted endpoint (server not included in this repo); without internet they wait in a local queue.

### Measured, not guessed
I compared model and settings combinations on 10 Turkish sentences with a simulated bad laptop microphone (band limit, echo, pink noise, 50 Hz hum, quiet level). The current setup cut the word error rate from 0.41 to 0.13 on medium noise and from 1.01 to 0.35 on heavy noise, and recognised 20 of 28 custom names instead of 11. Full table: [docs/KULLANIM.md](docs/KULLANIM.md) (Turkish).

### Build and run
Needs only Windows: `kur.ps1` compiles it with the C# compiler that ships with the .NET Framework, adds it to startup and runs it. Voice notes also need Python 3 with `faster-whisper` and `numpy`.
```powershell
powershell -ExecutionPolicy Bypass -File kur.ps1
```

### My role
I designed the tool for my own daily workflow, chose the hotkey and note format, ran the voice tests and decided which model and settings to keep. The code was written together with Claude Code (AI coding assistant) under my direction.

## Türkçe

**AltGr+O** → ekranın ortasında tek satırlık kutu → yaz → **Enter** kaydeder ve kapanır. Kutu açıkken tekrar AltGr+O sesli not alır; ses tamamen bilgisayarda, faster-whisper ile yazıya çevrilir. Yazıda düzelttiğin kelimeleri öğrenir.

- C# WinForms tepsi uygulaması + Python ses-yazı çevirici.
- Ses tanıma öncesi temizlik (uğultu kesme, gürültü azaltma, seviye).
- Model kayıt başlarken yüklenir: 10 sn'lik not ~5-6 sn'de yazı olur.
- Ölçüm: orta gürültüde hata oranı 0,41'den 0,13'e, ağır gürültüde 1,01'den 0,35'e indi. Ayrıntı: [docs/KULLANIM.md](docs/KULLANIM.md).

### Benim rolüm
Aracı kendi günlük işim için tasarladım, kısayolu ve not biçimini seçtim, ses testlerini yapıp hangi model ve ayarın kalacağına karar verdim. Kod, benim yönlendirmemle Claude Code (YZ kod asistanı) ile birlikte yazıldı.
