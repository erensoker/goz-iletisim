# Göz İletişim

**Türkçe konuşan ALS, MS, felç ve benzeri durumdaki kişiler için, Tobii Eye Tracker 5 ile gözle iletişim programı.** Windows'ta çalışır, düşük donanımlı bilgisayarlarda bile hızlıdır, internet olmadan da konuşur.

> ⚠️ **Tıbbi cihaz değildir.** Bu program hiçbir sağlık kurumu tarafından onaylanmamıştır ve hayati bir durumda tek çağrı yolu olarak kullanılmamalıdır. Tobii'nin tüketici sensörlerinin lisansı da tıbbi ve yüksek riskli kullanımı dışarıda tutar (bkz. [Tobii](#tobii-kurulumu)). Bakıcıyı çağırmak için mutlaka ikinci bir yol (zil, bebek telsizi vb.) bulundurun.

*English summary below: [English](#english)*

---

## Ne yapar?

Bir butona bakınca etrafında bir halka dolar; halka dolunca seçim yapılır ve cümle sesli okunur. Göz kırpmak seçimi bozmaz. Fareyle de çalışır, sensör olmadan denenebilir.

- **Bakıcıyı çağır:** sesli alarm ve kırmızı yanıp sönen ekran (internete bağlı değildir).
- **İhtiyaçlar:** "Su istiyorum", "Pozisyonumu değiştirin", "Balgamım var, aspirasyon lazım" gibi hazır cümleler.
- **Ağrı haritası:** vücutta yeri (ön/arka) → ne hissettiğini (ağrı, kaşıntı, uyuşma…) → şiddetini seç; "Sol omzumda çok kaşıntı var." diye söyler.
- **Gruplu Türkçe klavye:** önce harf grubu, sonra harf. Kişinin kendi kelimelerini öğrenen kelime tahmini.
- **Dinlen noktası:** sol üstteki noktaya bakınca bakış kilitlenir; göz ekranda serbestçe gezinir, hiçbir şey seçilmez.
- **Kayıtlı cümleler** ve her ekranın üstünde kalan son cümle + "Tekrar söyle".
- **Haberler:** RSS kaynaklarından haber okuma, bakışla kaydırma.
- **Notlarım:** uzun yazı yazma, kendiliğinden kaydetme, sonradan okuma ve düzenleme.
- **Aktiviteler:** TRT televizyon ve radyo yayınları, Kur'an-ı Kerim dinleme.
- **WhatsApp ve YouTube** program içinden (deneysel, aşağıdaki uyarıya bakın).
- **İsteğe bağlı OpenAI:** daha doğal ses, kelimelerden "Cümle yap", haberde "Özetle". Anahtar olmadan program tam çalışır.

## Kimler için?

Konuşamayan ama gözlerini kontrol edebilen, Türkçe konuşan kişiler ve onların bakıcıları. Ekranlar büyük butonlu ve az adımlıdır; bakıcı ayarları fareyle de yapabilir.

## Ekranlar

> Görseller programın kendi ekranlarıdır (v0.10). Kişi, sohbet, haber ve video adları uydurmadır.

| Ana ekran | Klavye | Ağrı haritası |
|---|---|---|
| ![Ana ekran](docs/ekranlar/home.png) | ![Klavye](docs/ekranlar/keyboard.png) | ![Ağrı haritası](docs/ekranlar/body_front.png) |
| **Ne hissediyorsunuz?** | **Haber okuma** | **Ayarlar** |
| ![His seçimi](docs/ekranlar/pain_type.png) | ![Haber](docs/ekranlar/news_read.png) | ![Ayarlar](docs/ekranlar/settings.png) |
| **WhatsApp sohbeti** | **YouTube** | **Aktiviteler** |
| ![WhatsApp](docs/ekranlar/wa_chat.png) | ![YouTube](docs/ekranlar/yt_home.png) | ![Aktiviteler](docs/ekranlar/activities.png) |

Diğer ekranlar: [docs/ekranlar](docs/ekranlar/).

## Kurulum

Gereken: Windows 10 veya 11 (64 bit). .NET Framework 4.7.2 Windows 10 ile hazır gelir. WhatsApp/YouTube ekranları için Microsoft Edge WebView2 Runtime gerekir (çoğu bilgisayarda vardır; yoksa kurulum uyarır).

1. [Releases](../../releases) sayfasından son sürümün zip'ini indirin ve bir klasöre çıkarın.
2. `Kur.bat` dosyasına çift tıklayın. Program `%LOCALAPPDATA%\GozIletisim` içine kurulur, yönetici izni gerekmez; masaüstüne kısayol ekler.
3. Program imzasız olduğu için Windows SmartScreen uyarabilir: "Ek bilgi" > "Yine de çalıştır".
4. Kaldırmak için `Kaldir.bat`.

Ayrıntılı Türkçe kullanım kılavuzu: [kurulum/BENIOKU.txt](kurulum/BENIOKU.txt).

### Kaynaktan derleme

```
dotnet build src/GozIletisim.csproj -c Release
```

.NET SDK 8 veya üstü yeterlidir (hedef `net472`; referans derlemeleri NuGet'ten gelir, Linux'ta da derlenir ama yalnız Windows'ta çalışır). Çıktı `src/bin/Release/` altına düşer; `kurulum/` içindeki betiklerle birlikte zip'lenir.

Çekirdek testleri (bakışla seçme, kelime tahmini, ayar ve ekran dosyaları):

```
dotnet test testler/Testler.csproj
```

## Tobii kurulumu

1. Tobii Eye Tracker 5'i takın ve Tobii'nin kendi programı **Tobii Experience**'ı kurun (Windows önerir ya da Microsoft Store'da bulunur). Kalibrasyonu orada yapın.
2. Programın bakış verisini okuması için **`tobii_stream_engine.dll` (64 bit)** gerekir. **Bu dosya bu repoda ve sürüm zip'lerinde yoktur ve olmayacaktır**, çünkü Tobii'ye aittir ve lisansı bizim dağıtmamıza izin vermiyor. Tobii'nin geliştirici sitesinden (developer.tobii.com, "Stream Engine") kendiniz indirin; Tobii'nin şartlarını kabul etmek size aittir.
3. DLL'i kurulu klasöre (`%LOCALAPPDATA%\GozIletisim`) ya da içindeki `tobii` klasörüne koyun. Program ayrıca `C:\Program Files\Tobii` altına da bakar.
4. Programın üstündeki gri satırda "Tobii bağlı" yazmalı.

**Tobii lisansı hakkında bilmeniz gerekenler (özet, hukuki tavsiye değildir):**
- Tüketici sensörleri yalnızca **etkileşimli kullanım** içindir: bakış verisi yalnızca ekranı kontrol etmek için kullanılabilir, **kaydedilemez, başka bir cihaza gönderilemez, analiz edilemez.** Bu program da bakış noktasını yalnızca seçim için kullanır, hiçbir yere yazmaz. Bakış verisini kaydeden ya da gönderen bir katkı kabul edilmez.
- Tobii'nin son kullanıcı sözleşmesi **tıbbi kullanımı** (hastane, klinik gibi sağlık ortamları, tıbbi sınıflı cihazlar) ve **yüksek riskli kullanımı** yasaklar. Bu program evde, kişisel iletişim için yazılmıştır. Hastane veya klinikte kullanacaksanız Tobii Dynavox gibi tıbbi sınıflı bir çözüm düşünün.
- Sensör yoksa ya da DLL bulunamazsa program fareyle çalışır; gözle fare imlecini hareket ettiren başka bir yazılımla da kullanılabilir.

## OpenAI (isteğe bağlı)

Program anahtar olmadan tam çalışır ve Windows'un Türkçe sesiyle konuşur. Kendi OpenAI API anahtarınızı girerseniz doğal ses, "Cümle yap" ve "Özetle" açılır.

- Anahtar **Ayarlar > Ses, yapay zekâ ve hesaplar > Anahtar** ile girilir ve bilgisayarda Windows DPAPI ile, yalnızca o Windows kullanıcısının açabileceği şekilde şifreli saklanır. Repoda ya da yapılandırma dosyalarında anahtar yoktur.
- Kurulumu kolaylaştırmak için `openai_anahtar.txt` dosyası `Kur.bat`'ın yanına konabilir; program ilk açılışta onu şifreleyip düz dosyayı siler. **Bu dosyanın bulunduğu bir zip'i asla paylaşmayın ya da repoya eklemeyin** (`.gitignore` bunu engeller).
- Bu program için ayrı bir anahtar açın ve OpenAI hesabınızda düşük bir harcama sınırı koyun.
- Model adları `src/config/yapay_zeka.json` içinde, OpenAI değiştirdikçe güncellenebilir. OpenAI, v0.9 ve öncesinin kullandığı metin modellerini 14 Ocak 2027'de kapatıyor; v0.10 yerine geçen modeli kullanır.

## Gizlilik

- **Bakış verisi** bilgisayardan çıkmaz ve kaydedilmez.
- **OpenAI açıksa** OpenAI'ye giden: sesli okunacak cümleler, "Cümle yap"ta yazılan kelimeler, "Özetle"de haber metni, "Sesli oku" ile okutulan haber ve notlar. **Konuşma sesi OpenAI seçiliyse WhatsApp'ta "Sesli oku" ile okutulan mesajlar da OpenAI'ye gider** (v0.9'dan beri); istemiyorsanız konuşma sesini Windows seçin. "Cümle yap"ın sohbet mesajlarını bağlam olarak göndermesi varsayılan olarak kapalıdır.
- **YouTube araması** yazılırken öneriler için harfler Google'a gider.
- **Öğrenilen kelimeler** (`ogrenilen_kelimeler.json`), kayıtlı cümleler, notlar, video listeleri, ses önbelleği ve WhatsApp/YouTube oturumu yalnızca kurulu klasörde, o bilgisayarda durur. Ayarlardan sıfırlanabilir.
- **Hata kaydı** (`kayit.txt`) mesaj içeriği ve (v0.10'dan beri) sohbet adı yazmaz. Yine de bir hata bildirirken paylaşmadan önce içine bakın.
- Program kendisi hiçbir sunucuya istatistik göndermez.

## WhatsApp ve YouTube hakkında uyarı

Bu ekranlar WhatsApp Web'i ve YouTube'u program içindeki bir tarayıcıda (WebView2) açar ve bakışla kullanılabilsin diye sayfaya tıklama/yazma betikleri gönderir. **Bu resmî bir WhatsApp ya da YouTube entegrasyonu değildir.** WhatsApp'ın kullanım şartları hizmete yetkisiz otomatik yollarla erişimi yasaklar; WhatsApp bu tür kullanımı fark ederse hesabı kısıtlayabilir. Bu modüller **deneysel**dir, sorumluluk kullanıcıya aittir ve sayfa yapısı değişince bozulabilir (betikler `src/config/webapps.json` içindedir, güncellemeye katkı çok değerlidir).

## Katkı

Katkılarınızı bekliyoruz: hata bildirimleri, gerçek kullanım deneyimi, ekran görüntüleri, başka dillere çeviri, yeni sensör desteği. Başlamadan önce [CONTRIBUTING.md](CONTRIBUTING.md) dosyasını okuyun. Özellikle aradıklarımız:

- Gerçek bir Tobii Eye Tracker 5 ile test ve geri bildirim
- Bakıcılardan ve kullanıcılardan ekran düzeni önerileri
- Başka göz izleme cihazları (ör. web kamerası tabanlı izleme) için `IGazeSource` uygulamaları
- İngilizce ve diğer diller için arayüz çevirisi

## Yol haritası

- [x] Gerçek Tobii Eye Tracker 5 bağlantısı
- [ ] Tobii ile uzun süreli saha testi ve ayarların (bakma süresi, yapışma) ince ayarı
- [x] Gerçek ekran görüntüleri
- [ ] Kısa tanıtım videosu
- [ ] İmzalı kurulum dosyası (SmartScreen uyarısı olmadan)
- [ ] Arayüz metinlerini dosyaya taşıyıp çok dilli hale getirme (önce İngilizce)
- [ ] Web kamerası ile bakış (Tobii'siz) seçeneği
- [ ] Kelime tahmini ve bakış filtresini ayrı, yeniden kullanılabilir kütüphane olarak yayınlama
- [ ] Bakıcı için uzaktan bildirim (telefona alarm)

## Lisans

Kaynak kod [MIT Lisansı](LICENSE) ile dağıtılır. Kelime listesi (`src/config/kelimeler.txt`) FrequencyWords'ten türetilmiştir ve **CC BY-SA 4.0** lisanslıdır. Üçüncü taraf bileşenler için: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Tobii, Tobii Eye Tracker 5 ve Tobii Experience, Tobii AB'nin markalarıdır; bu proje Tobii ile bağlantılı değildir. WhatsApp ve YouTube da kendi sahiplerinin markalarıdır.

---

## English

**Göz İletişim** ("eye communication") is a free Windows app that lets people who cannot speak, such as people with ALS, communicate with their eyes using a **Tobii Eye Tracker 5**. The interface and speech are **Turkish**; translations are welcome.

> ⚠️ **Not a medical device.** Do not rely on it as the only way to call for help. Tobii's consumer licence excludes medical and high-risk use.

**Features:** dwell selection with a fill ring (blink-tolerant), caregiver alarm (works offline), quick needs phrases, a three-step pain map (body area → sensation → severity → spoken sentence), grouped Turkish keyboard with adaptive word prediction, one-look undo for cleared text, gaze lock ("rest" point), saved phrases, notes, news reader, Turkish live TV/radio and Quran audio, experimental in-app WhatsApp Web and YouTube, and optional OpenAI features (natural voice, sentence expansion, news summary) with the user's own API key.

**Install:** download the release zip, unzip, run `Kur.bat` (per-user install, no admin rights). Requires Windows 10/11 64-bit; WebView2 Runtime for WhatsApp/YouTube.

**Tobii:** install Tobii Experience and calibrate there. The app needs `tobii_stream_engine.dll` (x64), which is **not included** and must be downloaded by the user from Tobii's developer site under Tobii's terms. Gaze data is used only as live input and is never stored or transmitted, as Tobii's interactive-use licence requires. Without the DLL the app works with the mouse.

**OpenAI (optional):** the key is entered in Settings and stored encrypted with Windows DPAPI. No key is in this repository. Use a separate key with a low spending limit.

**Privacy:** gaze data never leaves the PC. With OpenAI on, spoken sentences, typed words for "make a sentence" and news text for summaries are sent to OpenAI, as is any text read aloud with the OpenAI voice, **including WhatsApp messages** (choose the Windows voice to keep them local). YouTube search text goes to Google for suggestions. Learned words and logs stay on the PC.

**WhatsApp/YouTube:** these drive the websites inside an embedded browser. This is not an official integration; WhatsApp's terms forbid unauthorised automated access and accounts may be restricted. Experimental, use at your own risk.

**Build:** `dotnet build src/GozIletisim.csproj -c Release` (targets .NET Framework 4.7.2; builds with .NET SDK 8+). Core tests: `dotnet test testler/Testler.csproj`.

**Contributing:** see [CONTRIBUTING.md](CONTRIBUTING.md). Real-device testing, translations and new gaze sources are most wanted.

**Licence:** code under [MIT](LICENSE); word list under CC BY-SA 4.0; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Not affiliated with Tobii, WhatsApp or YouTube.
