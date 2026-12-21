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

        void WinSpeak(string text, int volume = -1)
        {
            LastEngine = "Windows";
            OnUi(() => win.Speak(text, Rate(), volume >= 0 ? volume : Volume()));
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
                for (int i = 0; i < parts.Count; i++)
                {
                    if (myGen != Volatile.Read(ref gen) || disposed) break;
                    int timeout = ai.Cfg.TtsTimeoutMs + parts[i].Length * 30;
                    string file = GetOrFetch(parts[i], timeout);
                    if (myGen != Volatile.Read(ref gen)) break;
                    if (file == null)
                    {
                        // yedek: kalan her şeyi Windows sesiyle söyle
                        WinSpeak(string.Join("\n", parts.GetRange(i, parts.Count - i)));
                        LastEngine = "Windows (yedek)";
                        try { Fallback?.Invoke(LastError); } catch { }
                        break;
                    }
                    LastEngine = "OpenAI";
                    if (!PlayWav(file, myGen))
                    {
                        WinSpeak(string.Join("\n", parts.GetRange(i, parts.Count - i)));
                        LastEngine = "Windows (yedek)";
                        LastError = "ses dosyası çalınamadı";
                        try { Fallback?.Invoke(LastError); } catch { }
                        break;
                    }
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
        string GetOrFetch(string text, int timeoutMs)
        {
            text = text.Trim();
            string path = CachePath(text);
            if (File.Exists(path)) return path;
            var t = Fetch(text, path);
            try
            {
                if (t.Wait(timeoutMs)) return t.Result;
                LastError = "OpenAI sesi " + (timeoutMs / 1000.0).ToString("0.#") + " saniyede gelmedi (internet yavaş olabilir); bu cümle bir dahakine hazır olur";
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
                            string tmp = path + ".tmp";
                            File.WriteAllBytes(tmp, OpenAiClient.Wav(pcm));
                            if (File.Exists(path)) File.Delete(tmp); else File.Move(tmp, path);
                            return path;
                        }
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
                        if (!File.Exists(p)) Fetch(t, p).Wait();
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
            if (mciSendString("open \"" + file + "\" type waveaudio alias " + alias, null, 0, IntPtr.Zero) != 0)
            {
                // çalınamadıysa bu sefer Windows sesiyle söylenir
                return false;
            }
            mciSendString("play " + alias, null, 0, IntPtr.Zero);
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
