# Üçüncü taraf bileşenler / Third-party notices

## Microsoft Edge WebView2 SDK (Microsoft.Web.WebView2)
NuGet paketi olarak derlemede indirilir; sürüm zip'inde `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll` ve `WebView2Loader.dll` olarak gelir.
Lisans: BSD 3-Clause tarzı Microsoft lisansı. Tam metin: [lisanslar/WebView2_LICENSE.txt](lisanslar/WebView2_LICENSE.txt), bildirimler: [lisanslar/WebView2_NOTICE.txt](lisanslar/WebView2_NOTICE.txt). Sürüm zip'lerinde bu iki dosya bulunmalıdır.
WebView2 **Runtime** bu projeyle dağıtılmaz; Microsoft'tan (Evergreen) kurulur.

## Türkçe kelime sıklık listesi (src/config/kelimeler.txt)
FrequencyWords (Hermit Dave), OpenSubtitles 2018 verisinden türetilmiş Türkçe liste, bakım kelimeleriyle genişletilmiştir.
Kaynak: https://github.com/hermitdave/FrequencyWords
Lisans: **CC BY-SA 4.0** (https://creativecommons.org/licenses/by-sa/4.0/). Bu dosyada yapılan değişiklikler de aynı lisansla paylaşılır. MIT lisansı bu dosyayı kapsamaz.

## Tobii Stream Engine (tobii_stream_engine.dll) — DAHİL DEĞİL / NOT INCLUDED
Tobii AB'ye aittir. Bu repo ve sürüm zip'leri bu dosyayı **içermez**. Kullanıcı kendisi Tobii'den indirir ve Tobii'nin şartlarını kendisi kabul eder. Kod yalnızca DLL'i çalışma anında yükler ve Stream Engine'in açık C arayüzünü çağırır (tobii_api_create, tobii_device_create, tobii_gaze_point_subscribe vb.). Tobii başlık dosyaları kopyalanmamıştır.
Kısıtlar (özet): yalnızca etkileşimli kullanım (bakış verisi kaydedilmez, aktarılmaz, analiz edilmez); tıbbi ve yüksek riskli kullanım Tobii sözleşmesince yasaktır.

## hls.js (src/web/hls.min.js)
TV ve radyo yayınlarını oynatmak için kullanılır. Kaynak: https://github.com/video-dev/hls.js
Lisans: Apache License 2.0. Bildirim: [lisanslar/hls.js_LICENSE.txt](lisanslar/hls.js_LICENSE.txt).

## Yayınlar ve Kur'an-ı Kerim sesleri (src/config/aktiviteler.json)
Yalnızca yayın adresleri listelenir (TRT canlı yayınları, mp3quran.net); hiçbir yayın ya da ses kaydı repoda yoktur. İçerik hakları sahiplerine aittir.

## Haber kaynakları (src/config/haberler.json)
Yalnızca RSS adresleri listelenir; haber içeriği repoda yoktur. Program haberi kullanıcının bilgisayarında, kişisel okuma için o anda indirir. Her yayıncının RSS kullanım şartları kendine aittir. Haber içeriğini kaydedip yeniden yayımlayan bir özellik eklenmemelidir.

## OpenAI API
İsteğe bağlıdır; kullanıcının kendi anahtarı ve hesabı ile, OpenAI'nin kullanım şartları altında çalışır. OpenAI kodu veya SDK'sı projede yoktur (doğrudan HTTPS/WebSocket çağrısı).

## WhatsApp Web, YouTube
Bu sitelerin kodu projede yoktur; yalnızca kullanıcının kendi hesabıyla, gömülü tarayıcıda açılır. Resmî entegrasyon değildir; bkz. README'deki uyarı.

## Microsoft .NET Framework, System.Speech, Windows OneCore sesleri
Windows'un parçasıdır, projeyle dağıtılmaz.
