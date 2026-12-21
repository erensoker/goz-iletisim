using System;
using System.Collections.Generic;
using System.Drawing;

namespace GozIletisim.Core
{
    /// <summary>1€ filtresi: bakarken titremeyi siler, göz hızlı hareket edince gecikme yapmaz.</summary>
    public class OneEuro
    {
        public double MinCutoff, Beta, DCutoff = 1.0;
        double x, dx; bool has;

        public OneEuro(double minCutoff, double beta) { MinCutoff = minCutoff; Beta = beta; }

        static double Alpha(double cutoff, double dt) { double tau = 1.0 / (2 * Math.PI * cutoff); return 1.0 / (1.0 + tau / dt); }

        public double Filter(double v, double dt)
        {
            if (!has || dt <= 0) { x = v; dx = 0; has = true; return v; }
            double ndx = (v - x) / dt;
            dx += Alpha(DCutoff, dt) * (ndx - dx);
            double cutoff = MinCutoff + Beta * Math.Abs(dx);
            x += Alpha(cutoff, dt) * (v - x);
            return x;
        }

        public void Reset() { has = false; }
    }

    /// <summary>Bakarak seçme (dwell) motoru. Arayüzden bağımsızdır, test edilebilir.</summary>
    public class DwellEngine
    {
        public Btn Current { get; private set; }
        public double Progress { get; private set; }   // 0..1
        public double CooldownLeft { get; private set; }

        PointF? leavePoint;     // seçimden sonra bakış buradan uzaklaşmadan yeni seçim başlamaz
        double lostMs;          // bakış verisinin olmadığı süre (göz kapalı / ekrana bakmıyor)
        double offMs;           // bakışın hedeften ayrı kaldığı süre
        double elapsed;

        public Func<Btn, double> DwellFor = b => 1000;
        public double GraceMs = 350, CooldownMs = 700, SnapMargin = 45;
        public double LeaveDistance = 100; // px: seçimden sonra bakışın bu kadar uzaklaşması gerekir

        public void Reset() { SoftReset(); leavePoint = null; CooldownLeft = 0; }

        /// <summary>Ekran değişince: hedefi bırak ama "önce bakışı ayır" kuralını ve bekleme süresini koru,
        /// böylece yeni ekranda aynı noktadaki butona zincirleme seçim olmaz.</summary>
        public void SoftReset() { Current = null; Progress = 0; elapsed = 0; offMs = 0; }

        public bool WaitingForLeave => leavePoint.HasValue;

        /// <summary>En yakın hedefi bulur; mevcut hedefe biraz daha geniş pay verir (titreşimde zıplamasın).</summary>
        public Btn HitTest(IList<Btn> targets, PointF p)
        {
            Btn best = null; double bestD = double.MaxValue;
            foreach (var b in targets)
            {
                if (!b.IsTarget) continue;
                double d = Dist(b, p);
                double margin = b == Current ? SnapMargin * 1.6 : SnapMargin;
                if (d > margin) continue;
                // içerideyse hedefe öncelik ver; mevcut hedefe küçük avantaj
                double score = d - (b == Current ? 8 : 0);
                if (d == 0) score = -1000 + CenterDist(b, p) * 0.01 - (b == Current ? 1 : 0);
                if (score < bestD) { bestD = score; best = b; }
            }
            return best;
        }

        static double Dist(Btn b, PointF p)
        {
            var r = b.Rect;
            if (b.Shape == "ellipse")
            {
                double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, rx = r.Width / 2, ry = r.Height / 2;
                double nx = (p.X - cx) / rx, ny = (p.Y - cy) / ry;
                double n = Math.Sqrt(nx * nx + ny * ny);
                if (n <= 1) return 0;
                return (n - 1) * Math.Min(rx, ry);
            }
            double dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
            double dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static double CenterDist(Btn b, PointF p)
        {
            double dx = b.Rect.X + b.Rect.Width / 2 - p.X, dy = b.Rect.Y + b.Rect.Height / 2 - p.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Her karede çağrılır. Seçim tamamlandıysa seçilen butonu döndürür.</summary>
        public Btn Update(IList<Btn> targets, PointF? gaze, double dtMs)
        {
            if (CooldownLeft > 0) CooldownLeft = Math.Max(0, CooldownLeft - dtMs);
            if (!gaze.HasValue) { lostMs += dtMs; if (lostMs > 400) leavePoint = null; }
            else
            {
                lostMs = 0;
                if (leavePoint.HasValue)
                {
                    double ddx = gaze.Value.X - leavePoint.Value.X, ddy = gaze.Value.Y - leavePoint.Value.Y;
                    if (Math.Sqrt(ddx * ddx + ddy * ddy) > LeaveDistance) leavePoint = null;
                }
            }

            Btn hit = gaze.HasValue ? HitTest(targets, gaze.Value) : null;

            if (hit == null)
            {
                // göz kırpma veya anlık kayma: kısa süre hedefi koru
                offMs += dtMs;
                if (offMs > GraceMs)
                {
                    if (Current != null)
                    {
                        Progress -= dtMs / Math.Max(1, DwellFor(Current)) * 2; // yavaşça boşalt
                        // sayaç da halkayla birlikte boşalsın: yoksa geri dönünce halka bir anda eski dolu hâline
                        // zıplayıp hasta beklemeden seçim yapılıyordu
                        elapsed = Math.Max(0, Progress) * Math.Max(100, DwellFor(Current));
                        if (Progress <= 0) { Current = null; Progress = 0; elapsed = 0; }
                    }
                }
                return null;
            }

            offMs = 0;
            if (hit != Current)
            {
                Current = hit; Progress = 0; elapsed = 0;
            }

            if (CooldownLeft > 0 || leavePoint.HasValue) return null;

            elapsed += dtMs;
            Progress = Math.Min(1, elapsed / Math.Max(100, DwellFor(hit)));
            if (Progress >= 1)
            {
                var fired = hit;
                Progress = 0; elapsed = 0;
                CooldownLeft = CooldownMs;
                leavePoint = fired.IsRepeatable ? (PointF?)null : gaze;
                return fired;
            }
            return null;
        }
    }
}
