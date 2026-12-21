using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Speech.Synthesis;

namespace GozIletisim.Audio
{
    /// <summary>
    /// Çevrimdışı Türkçe konuşma. Önce klasik (SAPI) Türkçe sesi, yoksa Windows 10'un
    /// "OneCore" Türkçe sesini (Ayarlar > Konuşma'dan kurulan Tolga) COM ile kullanır.
    /// </summary>
    public sealed class Speaker : IDisposable
    {
        SpeechSynthesizer sapi;
        dynamic oneCore;     // SAPI.SpVoice (OneCore ses kategorisiyle)
        public string VoiceInfo { get; private set; } = "Ses yok";
        public bool HasTurkish { get; private set; }

        public void Init(string preferredName)
        {
            try
            {
                sapi = new SpeechSynthesizer();
                sapi.SetOutputToDefaultAudioDevice();
                var voices = sapi.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo).ToList();
                var pick = voices.FirstOrDefault(v => !string.IsNullOrEmpty(preferredName) && v.Name.IndexOf(preferredName, StringComparison.OrdinalIgnoreCase) >= 0)
                        ?? voices.FirstOrDefault(v => v.Culture.TwoLetterISOLanguageName == "tr");
                if (pick != null)
                {
                    sapi.SelectVoice(pick.Name);
                    VoiceInfo = pick.Name;
                    HasTurkish = pick.Culture.TwoLetterISOLanguageName == "tr";
                    return;
                }
            }
            catch { sapi = null; }

            // OneCore Türkçe ses (Windows 10 dil paketi ile gelir)
            try
            {
                var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
                var catType = Type.GetTypeFromProgID("SAPI.SpObjectTokenCategory");
                if (voiceType != null && catType != null)
                {
                    dynamic cat = Activator.CreateInstance(catType);
                    cat.SetId(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices", false);
                    dynamic tokens = cat.EnumerateTokens("Language=41F", "");
                    if (tokens.Count > 0)
                    {
                        object v = Activator.CreateInstance(voiceType);
                        object token = tokens.Item(0);
                        // SpVoice.Voice "putref" özelliğidir; dynamic ile atama her sistemde çalışmayabilir
                        voiceType.InvokeMember("Voice", System.Reflection.BindingFlags.PutRefDispProperty, null, v, new[] { token });
                        oneCore = v;
                        VoiceInfo = (string)tokens.Item(0).GetDescription(0);
                        HasTurkish = true;
                        return;
                    }
                }
            }
            catch { oneCore = null; }

            try
            {
                if (sapi != null && sapi.GetInstalledVoices().Any())
                    VoiceInfo = "Türkçe ses bulunamadı (" + sapi.Voice.Name + " kullanılıyor)";
                else VoiceInfo = "Türkçe ses bulunamadı";
            }
            catch { VoiceInfo = "Türkçe ses bulunamadı"; }
        }

        public void Speak(string text, int rate, int volume)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            try
            {
                if (oneCore != null)
                {
                    oneCore.Rate = rate;
                    oneCore.Volume = volume;
                    oneCore.Speak(text, 1 | 2); // SVSFlagsAsync | SVSFPurgeBeforeSpeak
                    return;
                }
                if (sapi != null)
                {
                    sapi.SpeakAsyncCancelAll();
                    sapi.Rate = rate;
                    sapi.Volume = volume;
                    sapi.SpeakAsync(text);
                }
            }
            catch { }
        }

        public void Stop()
        {
            try
            {
                if (oneCore != null) oneCore.Speak("", 2);
                sapi?.SpeakAsyncCancelAll();
            }
            catch { }
        }

        public void Dispose() { try { sapi?.Dispose(); } catch { } }
    }

    /// <summary>Bakıcıyı çağırma alarmı. Ses dosyası gerektirmez, sesi kendisi üretir.</summary>
    public sealed class Alarm : IDisposable
    {
        SoundPlayer player;
        MemoryStream wav;

        public bool Active { get; private set; }

        public void Start()
        {
            if (Active) return;
            Active = true;
            try
            {
                if (wav == null) wav = BuildWav();
                wav.Position = 0;
                player = new SoundPlayer(wav);
                player.PlayLooping();
            }
            catch { SystemSounds.Exclamation.Play(); }
        }

        public void Stop()
        {
            Active = false;
            try { player?.Stop(); } catch { }
        }

        static MemoryStream BuildWav()
        {
            const int rate = 22050;
            // iki tonlu, dikkat çekici ama kulak tırmalamayan desen
            var parts = new[] { (880.0, 0.22), (0.0, 0.05), (660.0, 0.22), (0.0, 0.05), (880.0, 0.22), (0.0, 0.05), (660.0, 0.22), (0.0, 0.6) };
            int total = parts.Sum(p => (int)(p.Item2 * rate));
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write("RIFF".ToCharArray()); w.Write(36 + total * 2); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(total * 2);
            foreach (var (freq, dur) in parts)
            {
                int n = (int)(dur * rate);
                for (int i = 0; i < n; i++)
                {
                    double env = Math.Min(1, Math.Min(i, n - i) / (rate * 0.01)); // tıkırtı olmasın
                    double s = freq == 0 ? 0 : Math.Sin(2 * Math.PI * freq * i / rate) * 0.8 * env;
                    w.Write((short)(s * short.MaxValue));
                }
            }
            w.Flush();
            ms.Position = 0;
            return ms;
        }

        public static void PlayFile(string path)
        {
            try { if (File.Exists(path)) new SoundPlayer(path).Play(); } catch { }
        }

        public void Dispose() { Stop(); player?.Dispose(); wav?.Dispose(); }
    }
}
