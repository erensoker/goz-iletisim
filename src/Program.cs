using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace GozIletisim
{
    static class Program
    {
        static Mutex mutex;
        static string[] startArgs = new string[0];
        static int uiErrors; static DateTime uiErrorWindow = DateTime.Now;

        [STAThread]
        static void Main(string[] args)
        {
            startArgs = args ?? new string[0];
            mutex = new Mutex(true, "GozIletisim_TekKopya", out bool first);
            if (!first)
            {
                // Kendini yeniden başlatmada eski süreç daha kapanıyor olabilir: onu bekle
                if (RestartCount() == 0) return;   // program zaten açık
                try { if (!mutex.WaitOne(15000)) return; }
                catch (AbandonedMutexException) { /* eski süreç çöktü: kilit bizim */ }
            }
            try
            {
                // OpenAI ve haber siteleri için TLS 1.2/1.3 (eski Windows ayarlarında kapalı olabilir)
                try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12 | (System.Net.SecurityProtocolType)12288; }
                catch { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Arayüz hatası: hasta kapatamayacağı bir hata kutusu görmesin. Kayda yaz, çalışmaya devam et.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => OnUiError(e.Exception);
                // Arka plan iş parçacığı hatası süreci kapatır: kayda yaz ve programı yeniden başlat.
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log("ÇÖKME", e.ExceptionObject as Exception); Restart(); };
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Log("Arka plan görevi", e.Exception); e.SetObserved(); };

                UI.MainForm form;
                try { form = new UI.MainForm(); }
                catch (Exception ex)
                {
                    // açılışta (pencere henüz yok): bakıcı görsün diye kutu göster
                    Log("Açılış hatası", ex);
                    MessageBox.Show("Program açılamadı:\n\n" + ex.Message +
                        "\n\nAyar dosyasını (layout.json vb.) son değiştirdiyseniz yazım hatası olabilir. Ayrıntı: kayit.txt",
                        "Göz İletişim", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                try { Application.Run(form); }
                catch (Exception ex) { Log("ÇÖKME", ex); Restart(); }
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        static void OnUiError(Exception ex)
        {
            Log("Arayüz hatası", ex);
            // aynı hata durmadan tekrarlıyorsa (ör. her karede çizim hatası) program kullanılamaz: yeniden başlat
            if ((DateTime.Now - uiErrorWindow).TotalSeconds > 60) { uiErrorWindow = DateTime.Now; uiErrors = 0; }
            if (++uiErrors > 20) { Log("Çok fazla arayüz hatası, yeniden başlatılıyor", null); Restart(); }
        }

        static int restarting;

        /// <summary>Programı yeniden başlatır. 10 dakikada 3'ten fazla çökme olursa döngüye girmesin diye durur.</summary>
        static void Restart()
        {
            if (Interlocked.Exchange(ref restarting, 1) == 1) return;
            try
            {
                int n = RestartCount();
                long firstAt = RestartFirst();
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (n == 0 || now - firstAt > 600) { n = 0; firstAt = now; }
                if (n >= 3) { Log("10 dakikada 3 kez çöktü, yeniden başlatılmıyor", null); return; }
                try { mutex.ReleaseMutex(); } catch { }
                Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                    "--yeniden " + (n + 1).ToString(CultureInfo.InvariantCulture) + " " + firstAt.ToString(CultureInfo.InvariantCulture))
                { UseShellExecute = false, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory });
            }
            catch (Exception ex) { Log("Yeniden başlatılamadı", ex); }
            finally { Environment.Exit(1); }
        }

        static int RestartCount()
        {
            int i = Array.IndexOf(startArgs, "--yeniden");
            return i >= 0 && i + 1 < startArgs.Length && int.TryParse(startArgs[i + 1], out int n) ? n : 0;
        }

        static long RestartFirst()
        {
            int i = Array.IndexOf(startArgs, "--yeniden");
            return i >= 0 && i + 2 < startArgs.Length && long.TryParse(startArgs[i + 2], out long t) ? t : 0;
        }

        /// <summary>Hataları kurulu klasördeki kayit.txt'ye yazar (MainForm.LogError ile aynı dosya).</summary>
        public static void Log(string what, Exception ex)
        {
            try
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kayit.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                string detail = ex == null ? "" : "  " + ex.GetType().Name + ": " + ex.Message +
                    Environment.NewLine + "    " + (ex.StackTrace ?? "").Replace(Environment.NewLine, Environment.NewLine + "    ");
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + what + detail + Environment.NewLine);
            }
            catch { }
        }
    }
}
