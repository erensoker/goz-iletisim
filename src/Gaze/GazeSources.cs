using System;
using System.Drawing;
using System.Windows.Forms;
using GozIletisim.Core;

namespace GozIletisim.Gaze
{
    public interface IGazeSource : IDisposable
    {
        /// <summary>Son bakış noktası (ekran pikseli). Geçerli veri yoksa null.</summary>
        PointF? Current { get; }
        string Status { get; }
        bool IsEyeTracker { get; }
    }

    /// <summary>Test için: fareyi göz gibi kullanır. Fare 10 sn kıpırdamazsa veri yok sayılır,
    /// böylece fare bir tuşun üstünde unutulursa tekrar tekrar seçim yapılmaz.</summary>
    public class MouseGazeSource : IGazeSource
    {
        const int IdleMs = 10000;
        Point last = Cursor.Position; long lastMoveTick = -IdleMs - 1;   // fare oynatılana kadar seçim yapmaz

        /// <summary>Göz izleyici çalışırken çağrılır: imlecin yerini "duruyor" diye not eder. Böylece bağlantı kopunca
        /// ekranda unutulmuş (gizli) imleç altındaki butonu kendiliğinden seçmez, ancak biri fareyi oynatırsa devreye girer.</summary>
        public void Park() { last = Cursor.Position; lastMoveTick = Uptime.Ms - IdleMs - 1; }

        public PointF? Current
        {
            get
            {
                var p = Cursor.Position;
                long now = Uptime.Ms;
                if (p != last) { last = p; lastMoveTick = now; }
                if (now - lastMoveTick > IdleMs) return null;
                return new PointF(p.X, p.Y);
            }
        }

        public string Status => "Fare modu";
        public bool IsEyeTracker => false;
        public void Dispose() { }
    }

    /// <summary>"auto": Tobii veri gönderiyorsa onu, göndermiyorsa fareyi kullanır.</summary>
    public class AutoGazeSource : IGazeSource
    {
        readonly TobiiGazeSource tobii;
        readonly MouseGazeSource mouse = new MouseGazeSource();

        public AutoGazeSource(TobiiGazeSource t) { tobii = t; }

        public bool IsEyeTracker => tobii.Connected;
        public PointF? Current
        {
            get
            {
                if (!tobii.Connected) return mouse.Current;
                mouse.Park();
                return tobii.Current;
            }
        }
        public string Status => tobii.Connected ? tobii.Status : tobii.Status + " · fare kullanılıyor";
        public void Dispose() { tobii.Dispose(); }
    }
}
