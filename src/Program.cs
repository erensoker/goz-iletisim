using System;
using System.Threading;
using System.Windows.Forms;

namespace GozIletisim
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            using (var mutex = new Mutex(true, "GozIletisim_TekKopya", out bool first))
            {
                if (!first) return; // program zaten açık
                // OpenAI ve haber siteleri için TLS 1.2/1.3 (eski Windows ayarlarında kapalı olabilir)
                try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12 | (System.Net.SecurityProtocolType)12288; }
                catch { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => ShowError(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);
                try { Application.Run(new UI.MainForm()); }
                catch (Exception ex) { ShowError(ex); }
            }
        }

        static void ShowError(Exception ex)
        {
            MessageBox.Show("Bir hata oluştu:\n\n" + ex?.Message +
                "\n\nAyar dosyasını (settings.json / layout.json) son değiştirdiyseniz yazım hatası olabilir.",
                "Göz İletişim", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
