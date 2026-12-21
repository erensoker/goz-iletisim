using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using GozIletisim.Audio;
using GozIletisim.Core;
using GozIletisim.Gaze;
using LayoutModel = GozIletisim.Core.Layout;
using ScreenModel = GozIletisim.Core.Screen;

namespace GozIletisim.UI
{
    public sealed partial class MainForm : Form
    {
        static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
        readonly string dir = AppDomain.CurrentDomain.BaseDirectory;
        string P(string name) => Path.Combine(dir, name);

        Settings S;
        LayoutModel L;
        ScreenModel cur;
        readonly Stack<string> history = new Stack<string>();
        readonly DwellEngine dwell = new DwellEngine();
        OneEuro fx, fy;
        IGazeSource gaze;
        readonly Speaker speaker = new Speaker();
        SpeechService voice;
        readonly Alarm alarm = new Alarm();
        Predictor pred;
        readonly Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> saved = new List<string>();
        int savedPage;

        // her yazma ekranının kendi metni (ana klavye, WhatsApp, YouTube araması birbirini silmesin)
        readonly Dictionary<string, string> buffers = new Dictionary<string, string> { { "main", "" } };
        string activeBuf = "main";
        string text
        {
            get => buffers.TryGetValue(activeBuf, out var t) ? t : "";
            set => buffers[activeBuf] = value ?? "";
        }
        string lastSpoken = "";
        string flash = ""; int flashUntil;
        bool paused;
        int alarmStartTick;
        List<string> suggestions = new List<string>();

        // her ekranda duran parçalar
        readonly Btn repeatBtn = new Btn { Label = "Tekrar\nsöyle", Action = "repeat", Color = "#3D5A80", Repeatable = false };
        readonly Btn resumeBtn = new Btn { Label = "DEVAM ET", Action = "resume", Color = "#2E7D32", DwellScale = 1.5 };
        readonly Btn alarmOkBtn = new Btn { Label = "TAMAM\n(alarmı sustur)", Action = "alarmOk", Color = "#FFFFFF", TextColor = "#B00020" };
        RectangleF headerRect, spokenRect, statusRect;
        readonly List<Btn> targets = new List<Btn>();

        readonly Timer timer = new Timer { Interval = 33 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastMs;
        int lastGazeTick;
        PointF? dot;               // ekranda çizilen (yumuşatılmış) bakış noktası
        Btn lastDrawnTarget; double lastDrawnProgress;
        bool cursorHidden; int lastMouseMove; Point lastMousePos;
        Rectangle screenBounds;
        int lastFlashPhase = -1;

        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint esFlags);
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;

        public MainForm()
        {
            Text = "Göz İletişim";
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            LoadAll();
            speaker.Init(S.VoiceName);
            voice = new SpeechService(speaker, this, P("ses_onbellek"))
            {
                UseOpenAi = () => S.TtsProvider == "openai",
                Voice = () => string.IsNullOrEmpty(S.OpenAiVoice) ? ai.Cfg.Voice : S.OpenAiVoice,
                Rate = () => S.SpeechRate,
                Volume = () => S.SpeechVolume,
            };
            voice.SetClient(ai);
            int lastFallbackFlash = 0;
            voice.Fallback += err =>
            {
                if (Environment.TickCount - lastFallbackFlash < 20000) return;   // her cümlede değil
                lastFallbackFlash = Environment.TickCount;
                try { BeginInvoke(new Action(() => Flash("Windows sesi kullanıldı: " + Friendly(err), 9000))); } catch { }
            };
            CreateGazeSource();

            timer.Tick += (s, e) => Tick();
            Shown += (s, e) => { screenBounds = System.Windows.Forms.Screen.FromHandle(Handle).Bounds; Arrange(); timer.Start(); };
            Resize += (s, e) => { screenBounds = System.Windows.Forms.Screen.FromHandle(Handle).Bounds; Arrange(); Invalidate(); };
            // ekran koruyucu / uyku devreye girmesin
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
        }

        // ------------------------------------------------------------ yükleme
        void LoadAll()
        {
            S = Settings.Load(P("settings.json"));
            L = LayoutModel.Load(P("layout.json"));
            pred = new Predictor(P("kelimeler.txt"), P("ogrenilen_kelimeler.json"));
            saved = File.Exists(P("kayitli_cumleler.txt"))
                ? File.ReadAllLines(P("kayitli_cumleler.txt"), Encoding.UTF8).Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#")).ToList()
                : new List<string>();
            BackColor = ParseColor(L.Background);
            TopMost = S.TopMost;
            ApplySettings();
            LoadApps();
            history.Clear();
            SetScreen(L.Screens[L.Start]);
            UpdateSuggestions();
        }

        void ApplySettings()
        {
            fx = new OneEuro(S.SmoothMinCutoff, S.SmoothBeta);
            fy = new OneEuro(S.SmoothMinCutoff, S.SmoothBeta);
            dwell.GraceMs = S.GraceMs;
            dwell.CooldownMs = S.CooldownMs;
            dwell.SnapMargin = S.SnapMarginPx;
            dwell.DwellFor = b =>
            {
                bool chrome = b == repeatBtn || b == resumeBtn || b == alarmOkBtn;
                int baseMs = cur != null && cur.Keyboard && !chrome ? S.KeyboardDwellMs : S.DwellMs;
                return baseMs * b.DwellScale;
            };
            TopMost = S.TopMost;
        }

        void CreateGazeSource()
        {
            gaze?.Dispose();
            Func<Rectangle> bounds = () => screenBounds;
            switch ((S.GazeSource ?? "auto").ToLowerInvariant())
            {
                case "mouse": gaze = new MouseGazeSource(); break;
                case "tobii": gaze = new TobiiGazeSource(bounds); break;
                default: gaze = new AutoGazeSource(new TobiiGazeSource(bounds)); break;
            }
        }

        // ------------------------------------------------------------ yerleşim
        void Arrange()
        {
            var c = ClientRectangle;
            if (c.Width < 50 || c.Height < 50) return;
            float g = (float)L.Gap;
            float hh = Math.Max(70, c.Height * 0.14f);
            headerRect = new RectangleF(g, g, c.Width - 2 * g, hh);
            float rw = Math.Min(260, headerRect.Width * 0.2f);
            repeatBtn.Rect = new RectangleF(headerRect.Right - rw, headerRect.Y, rw, hh);
            spokenRect = new RectangleF(headerRect.X, headerRect.Y, headerRect.Width - rw - g, hh);
            statusRect = new RectangleF(spokenRect.X + 12, spokenRect.Bottom - 20, spokenRect.Width - 24, 18);
            var content = new RectangleF(g, headerRect.Bottom + g, c.Width - 2 * g, c.Height - headerRect.Bottom - 2 * g);
            L.Arrange(cur, content);
            foreach (var kp in cur.AllButtons().Where(b => b.Type == "keypad").ToList()) BuildKeypad(kp);
            float bw = c.Width * 0.5f, bh = c.Height * 0.4f;
            resumeBtn.Rect = new RectangleF((c.Width - bw) / 2, (c.Height - bh) / 2 + c.Height * 0.08f, bw, bh);
            alarmOkBtn.Rect = new RectangleF((c.Width - bw) / 2, c.Height * 0.5f, bw, c.Height * 0.35f);
            RefreshDynamic();
            RebuildTargets();
        }

        void RebuildTargets()
        {
            targets.Clear();
            if (alarm.Active) { targets.Add(alarmOkBtn); }
            else if (paused) { targets.Add(resumeBtn); }
            else
            {
                targets.AddRange(cur.AllButtons().Where(b => b.IsTarget));
                repeatBtn.Enabled = lastSpoken.Length > 0;
                targets.Add(repeatBtn);
            }
            dwell.SoftReset();
            PlaceWeb();
        }

        /// <summary>Tahmin, kayıtlı cümle ve ayar değeri gösteren butonların yazılarını günceller.</summary>
        void RefreshDynamic()
        {
            int pageSize = cur.AllButtons().Count(b => b.Type == "saved");
            int pages = Math.Max(1, (saved.Count + Math.Max(1, pageSize) - 1) / Math.Max(1, pageSize));
            savedPage = Math.Max(0, Math.Min(savedPage, pages - 1));
            foreach (var b in cur.AllButtons())
            {
                if (b.Type == "predict")
                {
                    b.Enabled = b.Index < suggestions.Count;
                    b.Label = b.Enabled ? suggestions[b.Index] : "";
                }
                else if (b.Type == "saved")
                {
                    int i = savedPage * pageSize + b.Index;
                    b.Enabled = i < saved.Count;
                    b.Label = b.Enabled ? saved[i] : "";
                }
                else if (b.Action == "savedPage")
                {
                    b.Enabled = b.Delta < 0 ? savedPage > 0 : savedPage < pages - 1;
                }
                else RefreshListCell(b);
            }
        }

        // ------------------------------------------------------------ döngü
        void Tick()
        {
            double now = clock.Elapsed.TotalMilliseconds;
            double dt = Math.Min(200, now - lastMs);
            lastMs = now;

            PointF? raw = gaze.Current;
            PointF? pt = null;
            if (raw.HasValue)
            {
                var cp = PointToClient(Point.Round(raw.Value));
                if (Environment.TickCount - lastGazeTick > 300) { fx.Reset(); fy.Reset(); } // yeni bakış: eski noktadan sürüklenmesin
                lastGazeTick = Environment.TickCount;
                pt = new PointF((float)fx.Filter(cp.X, dt / 1000.0), (float)fy.Filter(cp.Y, dt / 1000.0));
            }

            var oldTarget = dwell.Current;
            var fired = dwell.Update(targets, pt, dt);

            // yalnızca değişen yerleri yeniden çiz (zayıf bilgisayarda işlemciyi yormaz)
            if (dwell.Current != lastDrawnTarget || Math.Abs(dwell.Progress - lastDrawnProgress) > 0.004)
            {
                if (lastDrawnTarget != null) InvalidateRect(lastDrawnTarget.Rect);
                if (dwell.Current != null) InvalidateRect(dwell.Current.Rect);
                lastDrawnTarget = dwell.Current; lastDrawnProgress = dwell.Progress;
            }
            bool showDot = S.ShowGazeDot && gaze.IsEyeTracker;
            if (showDot && !Nullable.Equals(dot, pt))
            {
                if (dot.HasValue) InvalidateRect(DotRect(dot.Value));
                if (pt.HasValue) InvalidateRect(DotRect(pt.Value));
                dot = pt;
            }
            else if (!showDot && dot.HasValue) { InvalidateRect(DotRect(dot.Value)); dot = null; }

            UpdateCursor();

            if (alarm.Active)
            {
                if (Environment.TickCount - alarmStartTick > S.AlarmSeconds * 1000) StopAlarm();
                int phase = (Environment.TickCount / 500) % 2;
                if (phase != lastFlashPhase) { lastFlashPhase = phase; Invalidate(); }
            }
            if (flash.Length > 0 && Environment.TickCount > flashUntil) { flash = ""; InvalidateRect(headerRect); }
            if (Environment.TickCount % 1000 < 40) InvalidateRect(statusRect); // durum yazısı saniyede bir

            ReaderGazeScroll(pt, dt);
            PollWeb();

            if (fired != null) Execute(fired);
        }

        void InvalidateRect(RectangleF r)
        {
            var rr = Rectangle.Round(r);
            rr.Inflate(10, 10);
            Invalidate(rr);
        }

        static RectangleF DotRect(PointF p) => new RectangleF(p.X - 14, p.Y - 14, 28, 28);

        void UpdateCursor()
        {
            // Göz izleyici bağlıyken fare imlecini gizle; bakıcı fareyi oynatırsa 3 sn göster
            var mp = Cursor.Position;
            if (mp != lastMousePos) { lastMousePos = mp; lastMouseMove = Environment.TickCount; }
            bool wantHidden = gaze.IsEyeTracker && Environment.TickCount - lastMouseMove > 3000;
            if (wantHidden && !cursorHidden) { Cursor.Hide(); cursorHidden = true; }
            else if (!wantHidden && cursorHidden) { Cursor.Show(); cursorHidden = false; }
        }

        // ------------------------------------------------------------ eylemler
        void Execute(Btn b)
        {
            if (!string.IsNullOrEmpty(b.Sound)) Alarm.PlayFile(Path.Combine(dir, "sesler", b.Sound));
            if (!string.IsNullOrEmpty(b.SetVar)) vars[b.SetVar] = Resolve(b.Value ?? b.Speak ?? b.Label);

            switch (b.Action)
            {
                case "speak": Say(Resolve(b.Speak ?? b.Label.Replace("\n", " "))); break;
                case "goto": Go(b.Target); break;
                case "back": Back(); break;
                case "home": history.Clear(); SetScreen(L.Screens[L.Start]); break;
                case "alarm": StartAlarm(); break;
                case "alarmOk": StopAlarm(); break;
                case "pause": paused = true; voice.Stop(); break;
                case "resume": paused = false; break;
                case "key": text += string.IsNullOrEmpty(b.Target) ? b.Label.ToLower(Tr) : b.Target; kpGroup = -1; break;
                case "backspace": if (text.Length > 0) text = text.Substring(0, text.Length - 1); break;
                case "space": if (text.Length > 0 && !text.EndsWith(" ")) text += " "; break;
                case "clear": text = ""; break;
                case "speakText":
                    if (text.Trim().Length > 0) { pred.Learn(text); Say(text.Trim()); text = ""; }
                    break;
                case "predict": if (b.Enabled) text = Predictor.Apply(text, b.Label); break;
                case "save":
                    {
                        string t = text.Trim().Length > 0 ? Capitalize(text.Trim()) : lastSpoken;
                        if (t.Length > 0 && !saved.Contains(t))
                        {
                            saved.Insert(0, t);
                            try { File.WriteAllLines(P("kayitli_cumleler.txt"), saved, new UTF8Encoding(true)); } catch { }
                            Flash("Kaydedildi: " + t);
                        }
                        break;
                    }
                case "saved": if (b.Enabled) Say(b.Label); break;
                case "savedPage": savedPage += (int)b.Delta; break;
                case "adjust":
                    if (S.Adjust(b.Target ?? "", b.Delta))
                    {
                        S.Save(P("settings.json"));
                        ApplySettings();
                        if (string.Equals(b.Target, "gazeSource", StringComparison.OrdinalIgnoreCase)) CreateGazeSource();
                        if (string.Equals(b.Target, "speechRate", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(b.Target, "speechVolume", StringComparison.OrdinalIgnoreCase))
                            voice.Say("Ses böyle");
                        if (string.Equals(b.Target, "ttsProvider", StringComparison.OrdinalIgnoreCase))
                            voice.Say("Merhaba, sesim böyle duyuluyor.");
                    }
                    break;
                case "resetLearning": pred.ResetLearned(); Flash("Öğrenilen kelimeler sıfırlandı"); break;
                case "testVoice":
                    voice.Say("Merhaba, sesim böyle duyuluyor.");
                    if (S.TtsProvider != "openai" && ai != null && ai.HasKey) Flash("Konuşma sesi Windows seçili. OpenAI sesi için: Konuşma sesi düğmesi", 6000);
                    else if (S.TtsProvider == "openai" && (ai == null || !ai.HasKey)) Flash("OpenAI anahtarı girilmemiş, Windows sesi kullanılıyor", 6000);
                    break;
                case "repeat": voice.Say(lastSpoken); break;
                case "reload": Reload(); return;
                case "exit": Close(); return;
                case "region": break; // seçim değişkene yazıldı, "then" ile devam edilir
                default: ExecuteApp(b); break;
            }

            if (!string.IsNullOrEmpty(b.Then)) Go(b.Then, b.Action == "region" || b.Action == "goto");
            UpdateSuggestions();
            Arrange();
            Invalidate();
        }

        void Go(string id, bool remember = true)
        {
            if (id == null || !L.Screens.TryGetValue(id, out var s)) { Flash("Ekran bulunamadı: " + id); return; }
            if (id.Equals(L.Start, StringComparison.OrdinalIgnoreCase)) { history.Clear(); SetScreen(s); return; }
            if (remember && s != cur) history.Push(cur.Id);
            SetScreen(s);
            if (s.AllButtons().Any(x => x.Type == "saved")) savedPage = 0;
        }

        void Back()
        {
            SetScreen(history.Count > 0 && L.Screens.TryGetValue(history.Pop(), out var s) ? s : L.Screens[L.Start]);
        }

        void Say(string t)
        {
            t = Capitalize(Regex.Replace(t ?? "", @"\s+", " ").Trim());
            if (t.Length == 0) return;
            lastSpoken = t;
            voice.Say(t);
        }

        static string Capitalize(string t) => t.Length == 0 ? t : t.Substring(0, 1).ToUpper(Tr) + t.Substring(1);

        string Resolve(string t)
        {
            if (string.IsNullOrEmpty(t)) return t ?? "";
            return Regex.Replace(t, @"\{(\w+)\}", m =>
            {
                string k = m.Groups[1].Value;
                if (vars.TryGetValue(k, out var v)) return v;
                if (k.Equals("learnedCount", StringComparison.OrdinalIgnoreCase)) return pred.LearnedWordCount.ToString();
                var av = AppVar(k);
                if (av != null) return av;
                return S.Get(k) ?? "";
            });
        }

        void StartAlarm()
        {
            voice.SayLocal("Lütfen yanıma gelin.", 100);
            alarm.Start();
            alarmStartTick = Environment.TickCount;
            lastSpoken = "Bakıcı çağrıldı";
        }

        void StopAlarm()
        {
            alarm.Stop();
            RebuildTargets();
            Arrange();
            Invalidate();
        }

        void Flash(string msg, int ms = 3000)
        {
            flash = msg; flashUntil = Environment.TickCount + ms; InvalidateRect(headerRect);
            if (IsErrorText(msg)) LogError(msg);
        }

        static bool IsErrorText(string m)
        {
            if (string.IsNullOrEmpty(m) || m.StartsWith("Gönderildi:")) return false;
            string l = m.ToLowerInvariant();
            foreach (var k in new[] { "açılamadı", "gönderilemedi", "ulaşılamadı", "hata", "kullanıldı", "bulunamadı", "yüklenemedi", "okunamadı", "kaydedilemedi", "gelmedi", "emin değilim", "olmayan:" })
                if (l.Contains(k)) return true;
            return false;
        }

        void UpdateSuggestions()
        {
            int n = cur.AllButtons().Count(b => b.Type == "predict");
            suggestions = n > 0 ? pred.Suggest(text, n) : new List<string>();
        }

        void Reload()
        {
            try { LoadAll(); speaker.Init(S.VoiceName); voice.SetClient(ai); CreateGazeSource(); Flash("Ayarlar ve ekranlar yeniden yüklendi"); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Dosya hatası", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            Arrange(); Invalidate();
        }

        // ------------------------------------------------------------ bakıcı için fare/klavye
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var hit = targets.FirstOrDefault(b => b.IsTarget && b.Rect.Contains(e.Location));
            if (hit != null) { dwell.Reset(); Execute(hit); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    if (alarm.Active) { StopAlarm(); break; }
                    if (MessageBox.Show(this, "Programdan çıkılsın mı?", "Göz İletişim", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Close();
                    break;
                case Keys.F5: Reload(); break;
                case Keys.F2:
                    S.Adjust("gazeSource", 0); S.Save(P("settings.json")); CreateGazeSource();
                    Flash("Bakış kaynağı: " + S.GazeSource); break;
                case Keys.Space: if (alarm.Active) StopAlarm(); break;
                case Keys.Pause: paused = !paused; RebuildTargets(); Invalidate(); break;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            SetThreadExecutionState(ES_CONTINUOUS);
            if (cursorHidden) Cursor.Show();
            DisposeWeb();
            alarm.Dispose(); voice?.Dispose(); speaker.Dispose(); gaze?.Dispose();
            base.OnFormClosed(e);
        }

        // ------------------------------------------------------------ çizim
        readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
        readonly Dictionary<string, int> fitCache = new Dictionary<string, int>();
        static readonly StringFormat Center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
        static readonly StringFormat LeftMid = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        readonly Dictionary<string, Color> colorCache = new Dictionary<string, Color>();

        Font F(int px)
        {
            px = Math.Max(10, px);
            if (!fonts.TryGetValue(px, out var f)) fonts[px] = f = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            return f;
        }

        Color ParseColor(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.Gray;
            if (colorCache.TryGetValue(hex, out var c)) return c;
            try { c = ColorTranslator.FromHtml(hex); } catch { c = Color.Gray; }
            colorCache[hex] = c;
            return c;
        }

        int FitFont(Graphics g, string s, SizeF box, float maxPx)
        {
            string key = s + "|" + (int)box.Width + "|" + (int)box.Height + "|" + (int)maxPx;
            if (fitCache.TryGetValue(key, out int px)) return px;
            px = (int)maxPx;
            while (px > 12)
            {
                var f = F(px);
                var sz = g.MeasureString(s, f, (int)box.Width, Center);
                // en uzun kelime tek satıra sığmalı
                string longest = s.Split(' ', '\n').OrderByDescending(w => w.Length).FirstOrDefault() ?? "";
                var lw = g.MeasureString(longest, f).Width;
                if (sz.Height <= box.Height && lw <= box.Width) break;
                px = (int)(px * 0.9);
            }
            if (fitCache.Count > 2000) fitCache.Clear();
            fitCache[key] = px;
            return px;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(BackColor);
            if (cur == null) return;

            DrawHeader(g);
            foreach (var r in cur.Rows)
                foreach (var c in r.Cells)
                    if (e.ClipRectangle.IntersectsWith(Rectangle.Ceiling(Inflate(c.Rect, 12))))
                        DrawCell(g, c);

            if (paused)
            {
                using (var b = new SolidBrush(Color.FromArgb(225, 8, 10, 14))) g.FillRectangle(b, ClientRectangle);
                DrawCenteredText(g, "Dinlenme modu\nDevam etmek için aşağıdaki butona bakın", new RectangleF(0, ClientSize.Height * 0.08f, ClientSize.Width, ClientSize.Height * 0.25f), Color.Gainsboro, 48);
                DrawButton(g, resumeBtn);
            }
            if (alarm.Active)
            {
                bool on = (Environment.TickCount / 500) % 2 == 0;
                using (var b = new SolidBrush(on ? Color.FromArgb(200, 0, 32) : Color.FromArgb(90, 0, 10))) g.FillRectangle(b, ClientRectangle);
                DrawCenteredText(g, "BAKICI ÇAĞRILIYOR", new RectangleF(0, ClientSize.Height * 0.12f, ClientSize.Width, ClientSize.Height * 0.3f), Color.White, 110);
                DrawButton(g, alarmOkBtn);
            }
            if (dot.HasValue)
            {
                var p = dot.Value;
                using (var b = new SolidBrush(Color.FromArgb(110, 255, 210, 63))) g.FillEllipse(b, p.X - 10, p.Y - 10, 20, 20);
                using (var pen = new Pen(Color.FromArgb(160, 0, 0, 0), 2)) g.DrawEllipse(pen, p.X - 10, p.Y - 10, 20, 20);
            }
        }

        static RectangleF Inflate(RectangleF r, float d) { r.Inflate(d, d); return r; }

        void DrawHeader(Graphics g)
        {
            using (var path = Rounded(spokenRect, 14))
            using (var b = new SolidBrush(Color.FromArgb(28, 36, 46))) g.FillPath(b, path);

            string shown = flash.Length > 0 ? flash : lastSpoken.Length > 0 ? lastSpoken : cur.Title;
            Color col = flash.Length > 0 ? Color.LightGreen : lastSpoken.Length > 0 ? ParseColor(L.HighlightColor) : Color.Gray;
            var tr = new RectangleF(spokenRect.X + 20, spokenRect.Y + 4, spokenRect.Width - 40, spokenRect.Height - 26);
            int px = FitFont(g, shown, tr.Size, tr.Height * 0.62f);
            using (var b = new SolidBrush(col)) g.DrawString(shown, F(px), b, tr, Center);

            string st = Resolve(cur.Title ?? "") + "   ·   " + gaze.Status + (speaker.HasTurkish ? "" : "   ·   " + speaker.VoiceInfo)
                        + (voice.LastEngine.Length > 0 ? "   ·   Ses: " + voice.LastEngine : "");
            using (var b = new SolidBrush(Color.FromArgb(120, 140, 155))) g.DrawString(st, F(14), b, statusRect, LeftMid);

            DrawButton(g, repeatBtn);
        }

        void DrawCell(Graphics g, Btn c)
        {
            switch (c.Type)
            {
                case "spacer": return;
                case "label":
                    DrawCenteredText(g, Resolve(c.Label), c.Rect, ParseColor(c.TextColor ?? L.TextColor), c.Rect.Height * 0.4f);
                    return;
                case "message":
                    DrawCenteredText(g, lastSpoken, c.Rect, ParseColor(L.HighlightColor), c.Rect.Height * 0.4f);
                    return;
                case "textbar": DrawTextBar(g, c); return;
                case "canvas": DrawCanvas(g, c); return;
                case "col":
                case "keypad":
                    if (c.Children != null) foreach (var k in c.Children) DrawCell(g, k);
                    return;
                case "reader": DrawReader(g, c); return;
                case "web": DrawWebPlaceholder(g, c); return;
                default: DrawButton(g, c); return;
            }
        }

        void DrawTextBar(Graphics g, Btn c)
        {
            using (var path = Rounded(c.Rect, 14))
            {
                using (var b = new SolidBrush(Color.FromArgb(245, 245, 240))) g.FillPath(b, path);
            }
            string t = text.Length == 0 ? "Yazmaya başlayın..." : text.ToUpper(Tr) + "|";
            var col = text.Length == 0 ? Color.Gray : Color.Black;
            var font = F((int)(c.Rect.Height * 0.5 * S.FontScale));
            var inner = new RectangleF(c.Rect.X + 20, c.Rect.Y, c.Rect.Width - 40, c.Rect.Height);
            // uzun metinde sonu görünsün
            while (t.Length > 1 && g.MeasureString(t, font).Width > inner.Width) t = t.Substring(1);
            using (var b = new SolidBrush(col)) g.DrawString(t, font, b, inner, LeftMid);
        }

        void DrawCanvas(Graphics g, Btn c)
        {
            if (!string.IsNullOrEmpty(c.LeftLabel))
                DrawCenteredText(g, c.LeftLabel, new RectangleF(c.Rect.X, c.Rect.Y, c.Rect.Width * 0.15f, c.Rect.Height * 0.12f), Color.FromArgb(150, 170, 190), c.Rect.Height * 0.06f);
            if (!string.IsNullOrEmpty(c.RightLabel))
                DrawCenteredText(g, c.RightLabel, new RectangleF(c.Rect.Right - c.Rect.Width * 0.15f, c.Rect.Y, c.Rect.Width * 0.15f, c.Rect.Height * 0.12f), Color.FromArgb(150, 170, 190), c.Rect.Height * 0.06f);
            string sel = null;
            foreach (var r in c.Regions)
                if (r.SetVar != null && vars.TryGetValue(r.SetVar, out var v) && v == Resolve(r.Value ?? r.Speak ?? r.Label)) sel = r.Label;
            foreach (var r in c.Regions)
            {
                bool selected = r.Label == sel;
                bool hot = dwell.Current == r;
                Color fill = selected ? Color.FromArgb(214, 69, 65) : ParseColor(r.Color ?? "#8A9BB0");
                if (hot) fill = Lighten(fill, 0.18f);
                using (var b = new SolidBrush(fill))
                {
                    if (r.Shape == "ellipse") g.FillEllipse(b, r.Rect);
                    else using (var p = Rounded(r.Rect, Math.Min(r.Rect.Width, r.Rect.Height) * 0.3f)) g.FillPath(b, p);
                }
                if (hot) DrawHighlight(g, r);
                DrawCenteredText(g, r.Label, Inflate(r.Rect, -4), Color.FromArgb(20, 24, 30), Math.Min(r.Rect.Height * 0.32f, 30));
            }
        }

        void DrawButton(Graphics g, Btn b)
        {
            var r = b.Rect;
            Color fill = ParseColor(b.Color ?? L.ButtonColor);
            if (!b.Enabled) fill = Color.FromArgb(40, fill);
            bool hot = dwell.Current == b && b.Enabled;
            if (hot) fill = Lighten(fill, 0.12f);
            using (var path = Rounded(r, Math.Min(22, Math.Min(r.Width, r.Height) * 0.2f)))
            using (var br = new SolidBrush(fill)) g.FillPath(br, path);
            if (hot) DrawHighlight(g, b);
            string label = Resolve(b.Label);
            if (label.Length > 0)
            {
                var inner = Inflate(r, -Math.Min(14, r.Width * 0.06f));
                double maxPx = label.Length <= 2 ? r.Height * 0.5 : Math.Min(r.Height * 0.34, r.Width * 0.22);
                int px = FitFont(g, label, inner.Size, (float)(maxPx * S.FontScale));
                Color tc = b.Enabled ? ParseColor(b.TextColor ?? L.TextColor) : Color.FromArgb(90, 255, 255, 255);
                using (var br = new SolidBrush(tc)) g.DrawString(label, F(px), br, inner, Center);
            }
        }

        void DrawHighlight(Graphics g, Btn b)
        {
            var r = b.Rect;
            var hl = ParseColor(L.HighlightColor);
            using (var pen = new Pen(hl, 6))
            {
                if (b.Shape == "ellipse") g.DrawEllipse(pen, r);
                else using (var p = Rounded(r, Math.Min(22, Math.Min(r.Width, r.Height) * 0.2f))) g.DrawPath(pen, p);
            }
            // dolan halka: butonun ortasında, yazının arkasında kalmasın diye yarı saydam
            float rad = Math.Max(16, Math.Min(85, Math.Min(r.Width, r.Height) * 0.36f));
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            var ring = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
            float w = Math.Max(5, rad * 0.2f);
            using (var track = new Pen(Color.FromArgb(70, 255, 255, 255), w)) g.DrawEllipse(track, ring);
            if (dwell.Progress > 0)
                using (var pen = new Pen(Color.FromArgb(220, hl), w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, ring, -90, (float)(360 * dwell.Progress));
        }

        void DrawCenteredText(Graphics g, string s, RectangleF r, Color c, float maxPx)
        {
            if (string.IsNullOrEmpty(s) || r.Width < 4 || r.Height < 4) return;
            int px = FitFont(g, s, r.Size, maxPx);
            using (var b = new SolidBrush(c)) g.DrawString(s, F(px), b, r, Center);
        }

        static Color Lighten(Color c, float t) =>
            Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * t), (int)(c.G + (255 - c.G) * t), (int)(c.B + (255 - c.B) * t));

        static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
