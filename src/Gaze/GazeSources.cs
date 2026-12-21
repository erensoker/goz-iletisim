using System;
using System.Drawing;
using System.Windows.Forms;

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
        Point last; int lastMoveTick = Environment.TickCount;

        public PointF? Current
        {
            get
            {
                var p = Cursor.Position;
                int now = Environment.TickCount;
                if (p != last) { last = p; lastMoveTick = now; }
                if (now - lastMoveTick > 10000) return null;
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
        public PointF? Current => tobii.Connected ? tobii.Current : mouse.Current;
        public string Status => tobii.Connected ? tobii.Status : tobii.Status + " · fare kullanılıyor";
        public void Dispose() { tobii.Dispose(); }
    }
}
