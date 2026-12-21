# Katkı rehberi / Contributing

Göz İletişim'e katkı vermek istediğiniz için teşekkürler. Bu program konuşamayan insanların her gün kullandığı bir araç olmak için yazılıyor; o yüzden **güvenilirlik ve sadelik yeni özellikten önce gelir.**

*English: issues and pull requests in English are welcome too. The UI is Turkish; please keep Turkish strings correct (ı/i, ş, ğ).*

## Nasıl yardım edebilirsiniz?

- **Test:** Gerçek bir Tobii Eye Tracker 5 ya da başka bir göz izleme yoluyla deneyip ne zorladı, ne kolaydı yazın. Bakıcı ve kullanıcı deneyimi en değerli katkıdır.
- **Hata bildirimi:** "Hata bildir" şablonunu kullanın. `kayit.txt` eklerseniz önce içine bakın; eski sürümlerin satırlarında sohbet adları geçebilir.
- **Ekran ve cümle önerileri:** `src/config/layout.json` ve `kayitli_cumleler.txt` kodsuz düzenlenebilir.
- **WhatsApp/YouTube betikleri:** siteler değiştikçe `src/config/webapps.json` içindeki seçiciler bozulur; güncel tutmak büyük yardım.
- **Çeviri ve yeni bakış kaynakları:** `src/Gaze/GazeSources.cs` içindeki `IGazeSource` arayüzünü uygulayarak yeni cihaz eklenebilir.

## Geliştirme ortamı

- Windows 10/11, .NET SDK 8+ (Visual Studio 2022 ya da `dotnet` CLI).
- Derleme: `dotnet build src/GozIletisim.csproj -c Release`
- Testler: `dotnet test testler/Testler.csproj`
- Sensör olmadan fareyle çalışır (Ayarlar > Bakış kaynağı: mouse).
- Ekran düzeni: `python araclar/make_layout.py src/config/layout.json` (layout'u üretir), program açıkken F5 yeniden yükler.
- Önizleme çizimi: `python araclar/preview.py src/config/layout.json cikti_klasoru` (Pillow gerekir, yazı tipi `GOZ_FONT` ile).

## Kurallar

1. **Bakış verisi asla kaydedilmez, gönderilmez, analiz edilmez.** Tobii'nin lisansı bunu yasaklar; bu kuralı bozan katkı kabul edilmez.
2. **`tobii_stream_engine.dll` ya da başka bir Tobii dosyası repoya eklenmez.**
3. **Anahtar, şifre, gerçek kişi adı, telefon numarası ya da hasta bilgisi eklemeyin.** Örneklerde uydurma adlar kullanın. Yanlışlıkla eklediyseniz hemen bildirin ve anahtarı iptal edin.
4. **Bakıcıyı çağır alarmı internete, OpenAI'ye ya da WebView2'ye bağlı olamaz.** Her durumda çalışmalıdır.
5. Program düşük donanımlı bilgisayarlarda (4 GB RAM, HDD) akıcı kalmalı. Ağır bağımlılık eklemeden önce bir issue açıp konuşalım.
6. Yeni kişisel veri dosyası ekleyen değişiklikler README'deki Gizlilik bölümünü de güncellemelidir.
7. Kod yorumları ve arayüz metinleri Türkçe olabilir; değişken adları mevcut stile uysun.

## Pull request

- Küçük ve tek konulu tutun. Ne değiştiğini ve nasıl denediğinizi yazın (sensörle mi, fareyle mi).
- Arayüz değişikliği varsa ekran görüntüsü ekleyin.
- Katkınız MIT lisansıyla (kelime listesindeki değişiklikler CC BY-SA 4.0 ile) yayımlanmayı kabul eder.

## Davranış

Saygılı ve sabırlı olun. Bu projenin kullanıcıları ve bakıcıları zor bir dönemden geçiyor olabilir; issue'larda onların deneyimine öncelik verin.
