using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GozIletisim.Ai;

namespace GozIletisim.Audio
{
    /// <summary>
    /// Konuşma yöneticisi. OpenAI sesi seçiliyse önce diskteki önbelleğe bakar (aynı cümle bir kez indirilir,
    /// sonra internetsiz ve anında çalar). Anahtar yok, internet yok, süre aşımı ya da hata olursa
    /// hemen Windows'un Türkçe sesiyle konuşur. Alarm her zaman yerel kalır.
    /// </summary>
    public sealed class SpeechService : IDisposable
    {
        readonly Speaker win;
        readonly Control ui;
        readonly string cacheDir;
        OpenAiClient ai;
        public Func<bool> UseOpenAi = () => false;
        public Func<string> Voice = () => "marin";
        public Func<int> Rate = () => 0, Volume = () => 100;

        readonly object lk = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<string, Task<string>> inflight = new Dictionary<string, Task<string>>();
        List<string> pendingParts; int pendingGen;
        int gen;
        volatile bool disposed;
        readonly Thread worker;

        public string LastEngine { get; private set; } = "";
        public string LastError { get; private set; } = "";
        /// <summary>OpenAI sesi kullanılamayıp Windows sesine düşülünce, nedeniyle (arka plan iş parçacığından).</summary>
        public event Action<string> Fallback;

        public SpeechService(Speaker win, Control ui, string cacheDir)
        {
            this.win = win; this.ui = ui; this.cacheDir = cacheDir;
            try { Directory.CreateDirectory(cacheDir); } catch { }
            worker = new Thread(Loop) { IsBackground = true, Name = "Konusma" };
            worker.Start();
            // açılıştan biraz sonra, programı yavaşlatmadan önbelleği temizle
            Task.Delay(60000).ContinueWith(_ => CleanCache());
        }

        const long CacheMaxBytes = 400L * 1024 * 1024, CacheKeepBytes = 250L * 1024 * 1024;

        /// <summary>
        /// Her okunan cümle/haber paragrafı WAV olarak saklanır (~1 MB/paragraf); silinmezse aylar içinde disk dolar.
        /// 400 MB'ı geçince en uzun süredir kullanılmayanlardan başlayarak 250 MB'a indirir. Yarım kalmış .tmp'leri siler.
        /// Sık kullanılan cümleler (ihtiyaçlar, kayıtlı cümleler) her kullanımda "tazelendiği" için kalır.
        /// </summary>
        public void CleanCache()
        {
            try
            {
                var di = new DirectoryInfo(cacheDir);
                if (!di.Exists) return;
                foreach (var t in di.GetFiles("*.tmp"))
                    if ((DateTime.UtcNow - t.LastWriteTimeUtc).TotalHours > 1) try { t.Delete(); } catch { }
                var files = di.GetFiles("*.wav");
                long total = 0;
                foreach (var f in files) total += f.Length;
                if (total <= CacheMaxBytes) return;
                Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));   // en eski kullanılan önce
                foreach (var f in files)
                {
                    if (total <= CacheKeepBytes) break;
                    try { long len = f.Length; f.Delete(); total -= len; } catch { }
                }
            }
            catch { }
        }

        static void Touch(string path)
        {
            // önbellekten çalınan dosyayı "yeni kullanıldı" diye işaretle (temizlikte silinmesin)
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { }
        }

        public void SetClient(OpenAiClient c) { ai = c; }

        bool OpenAiReady => ai != null && ai.HasKey && UseOpenAi();

        double Speed => Math.Max(0.5, Math.Min(1.5, 1.0 + Rate() * 0.05));

        public void Say(string text) => SayMany(new List<string> { text });

        /// <summary>Önceki konuşmayı keser, parçaları sırayla söyler (haber okuma için).</summary>
        public void SayMany(List<string> parts)
        {
            parts = parts.FindAll(p => !string.IsNullOrWhiteSpace(p));
            if (parts.Count == 0) return;
            Stop();
            if (!OpenAiReady) { WinSpeak(string.Join("\n", parts)); return; }
            lock (lk) { pendingParts = parts; pendingGen = gen; }
            wake.Set();
        }

        /// <summary>Yerel Windows sesi (alarm ve yedek).</summary>
        public void SayLocal(string text, int volume = -1)
        {
            Stop();
            WinSpeak(text, volume);
        }

        public void Stop()
        {
            Interlocked.Increment(ref gen);
            OnUi(() => win.Stop());
        }

        void WinSpeak(string text, int volume = -1, int forGen = int.MinValue)
        {
            LastEngine = "Windows";
            // Arka plandan gelen yedek konuşma kuyruktayken yeni bir konuşma/alarm başladıysa söyleme:
            // yoksa eski cümle "Lütfen yanıma gelin"i kesip yerine geçebiliyordu.
            OnUi(() =>
            {
                if (forGen != int.MinValue && forGen != Volatile.Read(ref gen)) return;
                win.Speak(text, Rate(), volume >= 0 ? volume : Volume());
            });
        }

        void OnUi(Action a)
        {
            try
            {
                if (ui.IsHandleCreated && ui.InvokeRequired) ui.BeginInvoke(a);
                else a();
            }
            catch { }
        }

        // ------------------------------------------------------------ arka plan
        void Loop()
        {
            while (!disposed)
            {
                wake.WaitOne();
                List<string> parts; int myGen;
                lock (lk) { parts = pendingParts; myGen = pendingGen; pendingParts = null; }
                if (parts == null) continue;
                try { SpeakParts(parts, myGen); }
                catch (Exception ex)
                {
                    // bu iş parçacığında yakalanmayan hata bütün programı kapatır: cümleyi Windows sesiyle söyle, devam et
                    LastError = ex.Message;
                    Program.Log("Konuşma hatası", ex);
                    WinSpeak(string.Join("\n", parts), -1, myGen);
                }
            }
        }

        void SpeakParts(List<string> parts, int myGen)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                if (myGen != Volatile.Read(ref gen) || disposed) break;
                // sonraki iki parçayı şimdiden indir: haber okurken paragraflar arasında sessizlik olmasın
                for (int k = i + 1; k <= i + 2 && k < parts.Count; k++) Prefetch(parts[k]);
                // ilk parça hastayı bekletir: en fazla TtsTimeoutMs; sonrakiler zaten iniyor, biraz daha beklenebilir
                int timeout = Math.Min(ai.Cfg.TtsTimeoutMs + parts[i].Length * 30, (i == 0 ? 1 : 3) * ai.Cfg.TtsTimeoutMs);
                string file = GetOrFetch(parts[i], timeout);
                if (myGen != Volatile.Read(ref gen)) break;
                if (file == null)
                {
                    // yedek: kalan her şeyi Windows sesiyle söyle
                    WinSpeak(string.Join("\n", parts.GetRange(i, parts.Count - i)), -1, myGen);
                    LastEngine = "Windows (yedek)";
                    try { Fallback?.Invoke(LastError); } catch { }
                    break;
                }
                LastEngine = "OpenAI";
                if (!PlayWav(file, myGen))
                {
                    WinSpeak(string.Join("\n", parts.GetRange(i, parts.Count - i)), -1, myGen);
                    LastEngine = "Windows (yedek)";
                    LastError = "ses dosyası çalınamadı";
                    try { Fallback?.Invoke(LastError); } catch { }
                    break;
                }
            }
        }

        public bool IsCached(string text) => File.Exists(CachePath(text));

        string CachePath(string text)
        {
            string k = ai.TtsKey(text.Trim(), Voice(), Speed);
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(k));
                return Path.Combine(cacheDir, BitConverter.ToString(h).Replace("-", "").ToLowerInvariant() + ".wav");
            }
        }

        /// <summary>Önbellekte varsa yolu döner; yoksa indirmeyi başlatır ve en fazla timeoutMs bekler.
        /// Süre dolsa da indirme arkada sürer, bir sonraki sefere hazır olur.</summary>
        // Art arda hata olursa (internet yok, anahtar geçersiz) bir süre OpenAI'yi beklemeden hemen Windows sesiyle konuş:
        // hasta her cümlede saniyelerce sessiz kalmasın. Arkada indirme yine denenir, internet gelince kendiliğinden düzelir.
        int failStreak;
        long skipUntil;   // Environment.TickCount64 yok (.NET Framework): Stopwatch ile
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static long Now => clock.ElapsedMilliseconds;

        void NoteResult(bool ok, string error)
        {
            if (ok) { failStreak = 0; skipUntil = 0; return; }
            failStreak++;
            string m = (error ?? "").ToLowerInvariant();
            bool account = m.Contains("401") || m.Contains("api key") || m.Contains("quota") || m.Contains("billing");
            if (account) skipUntil = Now + 10 * 60 * 1000;                 // anahtar/kredi sorunu: 10 dk deneme
            else if (failStreak >= 2) skipUntil = Now + Math.Min(5 * 60 * 1000, 30000L * failStreak);
        }

        void Prefetch(string text)
        {
            text = text.Trim();
            if (text.Length == 0 || Now < skipUntil) return;
            string p = CachePath(text);
            if (!File.Exists(p)) { var _ = Fetch(text, p); }
        }

        string GetOrFetch(string text, int timeoutMs)
        {
            text = text.Trim();
            string path = CachePath(text);
            if (File.Exists(path)) { Touch(path); return path; }
            var t = Fetch(text, path);
            if (Now < skipUntil)
            {
                // yakın zamanda hep hata verdi: bekleme, arkada indirmeye devam etsin
                if (t.IsCompleted && t.Status == TaskStatus.RanToCompletion) return t.Result;
                return null;
            }
            try
            {
                if (t.Wait(timeoutMs)) return t.Result;
                LastError = "OpenAI sesi " + (timeoutMs / 1000.0).ToString("0.#") + " saniyede gelmedi (internet yavaş olabilir); bu cümle bir dahakine hazır olur";
                NoteResult(false, LastError);
            }
            catch (AggregateException ex) { LastError = ex.InnerException?.Message ?? ex.Message; }
            return null;
        }

        Task<string> Fetch(string text, string path)
        {
            lock (inflight)
            {
                if (inflight.TryGetValue(path, out var existing)) return existing;
                string voice = Voice(); double speed = Speed;
                var t = Task.Run(async () =>
                {
                    try
                    {
                        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
                        {
                            var pcm = await ai.TtsPcm(text, voice, speed, cts.Token).ConfigureAwait(false);
                            if (pcm == null || pcm.Length < 2000) throw new AiException("Ses boş geldi");
                            string tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
                            File.WriteAllBytes(tmp, OpenAiClient.Wav(pcm));
                            try { if (File.Exists(path)) File.Delete(tmp); else File.Move(tmp, path); }
                            catch { try { File.Delete(tmp); } catch { } if (!File.Exists(path)) throw; }
                            NoteResult(true, null);
                            return path;
                        }
                    }
                    catch (Exception ex)
                    {
                        NoteResult(false, ex.Message);
                        throw;
                    }
                    finally { lock (inflight) inflight.Remove(path); }
                });
                inflight[path] = t;
                return t;
            }
        }

        /// <summary>Verilen cümlelerin seslerini önceden indirir (ihtiyaçlar, kayıtlı cümleler).</summary>
        public Task<(int done, int failed)> Prepare(IList<string> texts, Action<int, int> progress)
        {
            return Task.Run(() =>
            {
                int done = 0, failed = 0;
                for (int i = 0; i < texts.Count && !disposed; i++)
                {
                    string t = texts[i].Trim();
                    if (t.Length == 0) continue;
                    try
                    {
                        string p = CachePath(t);
                        if (!File.Exists(p)) Fetch(t, p).Wait(); else Touch(p);
                        done++;
                    }
                    catch (Exception ex) { failed++; LastError = ex.InnerException?.Message ?? ex.Message; }
                    progress?.Invoke(i + 1, texts.Count);
                }
                return (done, failed);
            });
        }

        // ------------------------------------------------------------ çalma (winmm MCI, ek kütüphane gerektirmez)
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendString(string command, StringBuilder ret, int retLen, IntPtr hwnd);

        bool PlayWav(string file, int myGen)
        {
            const string alias = "gozses";
            mciSendString("close " + alias, null, 0, IntPtr.Zero);
            // "mpegvideo" sürücüsü ses seviyesi ayarını destekler (Ayarlar > Ses seviyesi OpenAI sesine de uygulansın);
            // olmazsa klasik waveaudio
            bool mpeg = mciSendString("open \"" + file + "\" type mpegvideo alias " + alias, null, 0, IntPtr.Zero) == 0;
            if (!mpeg && mciSendString("open \"" + file + "\" type waveaudio alias " + alias, null, 0, IntPtr.Zero) != 0)
            {
                // çalınamadıysa bu sefer Windows sesiyle söylenir
                return false;
            }
            if (mpeg)
            {
                int vol = Math.Max(0, Math.Min(100, Volume())) * 10;   // 0..1000
                mciSendString("setaudio " + alias + " volume to " + vol, null, 0, IntPtr.Zero);
            }
            if (mciSendString("play " + alias, null, 0, IntPtr.Zero) != 0)
            {
                mciSendString("close " + alias, null, 0, IntPtr.Zero);
                return false;
            }
            var sb = new StringBuilder(64);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!disposed && myGen == Volatile.Read(ref gen) && sw.Elapsed.TotalMinutes < 10)
            {
                Thread.Sleep(50);
                sb.Clear();
                mciSendString("status " + alias + " mode", sb, sb.Capacity, IntPtr.Zero);
                if (sb.ToString() != "playing" && sw.ElapsedMilliseconds > 200) break;
            }
            mciSendString("stop " + alias, null, 0, IntPtr.Zero);
            mciSendString("close " + alias, null, 0, IntPtr.Zero);
            return true;
        }

        public void Dispose()
        {
            disposed = true;
            Interlocked.Increment(ref gen);
            wake.Set();
        }
    }
}
