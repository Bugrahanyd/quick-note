# Hızlı Not

**AltGr+O** → ekranın ortasında tek satırlık kutu açılır → yaz → **Enter** kaydeder ve kapanır. **Esc** kaydetmeden kapatır.

- Notlar bu klasördeki `notlar.md` dosyasına tarih ve saatle eklenir (`- [ ] 2026-11-10 14:32 | not`). Bu dosya git'e girmez.
- Sağ alttaki simge: sağ tık → "Notları aç" / "Çıkış"; çift tık notları açar.
- Windows açılınca kendiliğinden başlar.
- Kurulum ya da yeniden derleme: `powershell -ExecutionPolicy Bypass -File kur.ps1`

## Sesli not

1. **AltGr+O** → kutu açılır.
2. Kutu açıkken tekrar **AltGr+O** → mikrofon dinler (çerçeve kırmızı, "● Dinliyorum").
3. Bir daha **AltGr+O** → kayıt durur, yazıya çevrilir ("Yazıya çeviriyorum…", birkaç saniye). Yazı kutudakinin sonuna eklenir; düzelt, **Enter** kaydeder.

- Dinlerken **Enter** kaydı durdurup yazıya çevirir (kaydetmez), **Esc** kaydı atar ve kutuyu kapatır.
- Tamamen bu bilgisayarda çalışır, internet yok, ses PC'den çıkmaz: `yaziya-cevir.py` + faster-whisper **large-v3-turbo** modeli (int8, CPU, beam 5; `%LOCALAPPDATA%\NightweftStudio\voice`). Model sen konuşurken (kayıt başlayınca) yüklenir (~5 sn, ~1,6 GB RAM), not bitince kapanır. 10 sn'lik not ~5-6 sn'de yazıya döner. 90 sn + kayıt süresinin 1,5 katını aşan çeviri durdurulur ("çok uzun sürdü").
- Eski modeller duruyor: elle denemek için `python -I yaziya-cevir.py kayit.wav --model small --zaman` (`medium` da var; `--beam 1` daha hızlı, `--ham` ses temizliğini kapatır).
- Ses önce hafifçe temizlenir: 80 Hz altı uğultu (fan, masa, şebeke) kesilir, konuşmaya başlamadan önceki sessizlikten gürültü ölçülüp en çok ~10 dB azaltılır, kısık ses yükseltilir. Bu yüzden kayıt başlayınca yarım saniye bekleyip konuşmak iyi gelir.
- `sozluk.txt`: ses tanımaya verilen ipucu (yalnız ~220 parça okunur). Nokta ile biten satırlar senin kelimelerini içeren doğal cümlelerdir (en önemlisi üstte); diğer satırlar tek kelimedir (öğrenilenler en alta eklenir, yer kalmazsa en eskisi düşer). Virgüllü liste yerine cümle: liste verince model de virgülle yazıyordu. İpucu uzun notlarda her 30 sn'lik parçaya verilir.
- `duzeltmeler.txt`: `yanlış => doğru` satırları (ör. `Klod => Claude`, `Pixel Plus => Pixel+`). Büyük-küçük harf fark etmez, tam kelimeye uygulanır, ek korunur (`Klod'a` → `Claude'a`).
- Kendi kendine öğrenir: sesten gelen yazıda 1-3 kelimeyi düzeltip Enter'a basarsan (`kano` → `cano`) kural `duzeltmeler.txt`'ye, doğru hâli `sozluk.txt`'ye eklenir. Ekleme, silme, noktalama, büyük-küçük harf ve bambaşka kelimeyle değiştirme öğrenilmez. Yanlış bir kural oluşursa o satırı silmen yeter.
- Bu iki dosya da `notlar.md` gibi git'e girmez.

### Model kıyası (2026-11-25)

Microsoft Tolga (Türkçe TTS) ile 10 cümle, kötü laptop mikrofonu taklidi (bant kısıtı, yankı, pembe gürültü, 50 Hz uğultu, -26 dBFS kısık ses). 5 not × ~13 sn, iki gürültü seviyesi, bir de 62 sn'lik uzun not. Test cümleleri sözlükteki cümlelerden farklı. WER = yanlış kelime oranı (düşük iyi); özel kelime = 28 adın kaçı doğru yazıldı.

| Düzen | WER orta | WER kötü | Özel kelime orta / kötü | 10 sn not | 62 sn not |
|---|---|---|---|---|---|
| Eski: small, beam 1, virgüllü liste, temizlik yok | 0,41 | 1,01 (bir notta tekrar döngüsü) | 11 / 4 | ~3,3 sn | ~16 sn |
| turbo, beam 5, sözlük ve düzeltme yok | 0,30 | 0,49 | 10 / 6 | - | - |
| turbo, beam 1, yeni sözlük + temizlik | 0,20 | 0,38 | 19 / 16 | ~4,4 sn | 21-36 sn |
| turbo, beam 5, yeni sözlük, temizlik yok | 0,19 | 0,36 | 18 / 15 | ~5,9 sn | ~28 sn |
| **Şimdiki: turbo, beam 5, yeni sözlük + temizlik** | **0,13** | **0,35** | **20 / 18** | **~5,6 sn** | **~26 sn** |
