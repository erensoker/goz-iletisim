using System.Diagnostics;

namespace GozIletisim.Core
{
    /// <summary>
    /// Program açıldığından beri geçen süre (ms). Environment.TickCount yerine kullanılır: o sayaç Windows 25 gün açık
    /// kalınca eksiye döner (Hızlı Başlatma yüzünden bilgisayar kapatılsa da sıfırlanmaz) ve "son bakıştan beri geçen süre"
    /// hesapları bozulur; WhatsApp ve YouTube'un durumu haftalarca hiç yoklanmazdı.
    /// </summary>
    public static class Uptime
    {
        static readonly Stopwatch sw = Stopwatch.StartNew();
        public static long Ms => sw.ElapsedMilliseconds;
    }
}
