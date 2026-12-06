# Quick Note (Hızlı Not)

**A tiny Windows app for saving a thought in two seconds, by typing or by voice: press AltGr+O, type, press Enter.**

> Built with Claude Code assistance. / Claude Code yardımıyla geliştirildi.

![The Quick Note box: typing a note, the red "listening" state for voice notes, and the saved line in the notes file](docs/quick-note-box.webp)
*The real note box, rendered from the app's own window code with example text. Red border = recording a voice note ("Dinliyorum" = "Listening").*

## English

### What it does
- **Note in two seconds**: AltGr+O opens a one-line box in the middle of the screen; Enter saves the note with date and time and closes it, Esc closes without saving.
- **Voice notes without internet**: press AltGr+O again to speak; speech is turned into text on the computer itself (faster-whisper), no audio leaves the PC.
- **Learns from corrections**: if you fix a misheard word before saving, it remembers the fix next time (it also keeps Turkish suffixes: `Klod'a` becomes `Claude'a`).
- **Plain-text notes**: everything goes into one Markdown checklist (`- [ ] 2026-11-10 14:32 | note`) that people and scripts can both read.
- **Measured, not guessed**: on noisy test recordings the chosen settings cut the word error rate from 0.41 to 0.13 (see below).

**Tech:** C# WinForms tray app (~1.1k lines, built with the C# compiler that ships with Windows' .NET Framework) + Python speech-to-text worker (~250 lines, faster-whisper `large-v3-turbo`, NumPy).

### Run it
Needs only Windows. Voice notes also need Python 3 with `faster-whisper` and `numpy`.
```powershell
powershell -ExecutionPolicy Bypass -File kur.ps1   # compile, add to startup, run
```

### Technical details
- Global hotkey with `RegisterHotKey`; single-instance tray app that starts with Windows.
- **Latency trick**: the Python worker starts loading the model the moment recording starts, so a 10-second note is text in about 5-6 seconds.
- **Audio clean-up** before recognition: 80 Hz high-pass, noise estimate from the leading silence, mild noise reduction, level normalisation.
- **Self-learning vocabulary**: fixing 1-3 words stores a whole-word, case-insensitive `wrong => right` rule and adds the right word to the recognition prompt.
- **Measurement**: 10 Turkish sentences through a simulated bad laptop microphone (band limit, echo, pink noise, 50 Hz hum, low level). Word error rate went from 0.41 to 0.13 on medium noise and from 1.01 to 0.35 on heavy noise; 20 of 28 custom names were recognised instead of 11. Full table: [docs/KULLANIM.md](docs/KULLANIM.md) (Turkish).
- Optional sync: saved notes can be queued and sent to a small self-hosted endpoint (server not included in this repo); offline, they wait in a local queue.

### My role
I designed the tool for my own daily workflow, chose the hotkey and note format, ran the voice tests and decided which model and settings to keep. The code was written together with Claude Code (AI coding assistant) under my direction.

## Türkçe

**İki saniyede not almak için küçük bir Windows uygulaması: AltGr+O'ya bas, yaz, Enter'a bas.**

### Ne yapar
- **İki saniyede not**: AltGr+O ekranın ortasında tek satırlık bir kutu açar; Enter notu tarih ve saatle kaydedip kapatır, Esc kaydetmeden kapatır.
- **İnternetsiz sesli not**: kutu açıkken tekrar AltGr+O ile konuşursun; ses bilgisayarın kendisinde yazıya çevrilir (faster-whisper), hiçbir ses dışarı gitmez.
- **Düzeltmelerden öğrenir**: yanlış duyulan kelimeyi kaydetmeden önce düzeltirsen bir dahakine doğru yazar (Türkçe ekleri korur: `Klod'a` → `Claude'a`).
- **Düz metin notlar**: her şey tek bir Markdown yapılacaklar listesine yazılır; hem insan hem program okuyabilir.
- **Ölçerek seçildi**: gürültülü test kayıtlarında seçilen ayarlar kelime hata oranını 0,41'den 0,13'e, ağır gürültüde 1,01'den 0,35'e indirdi.

**Teknoloji:** C# WinForms tepsi uygulaması + Python ses-yazı çevirici (faster-whisper, NumPy).

**Çalıştırma:** `powershell -ExecutionPolicy Bypass -File kur.ps1` (derler, açılışa ekler, başlatır). Ayrıntı: [docs/KULLANIM.md](docs/KULLANIM.md).

### Benim rolüm
Aracı kendi günlük işim için tasarladım, kısayolu ve not biçimini seçtim, ses testlerini yapıp hangi model ve ayarın kalacağına karar verdim. Kod, benim yönlendirmemle Claude Code (YZ kod asistanı) ile birlikte yazıldı.
