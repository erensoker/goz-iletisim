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
        readonly Dictionary<string, string> undo = new Dictionary<string, string>();   // Temizle / KONUŞ ile giden son yazı
        string lastSpoken = "";
        string flash = ""; long flashUntil;
        bool paused;
        long alarmStartTick;
        List<string> suggestions = new List<string>();

        // her ekranda duran parçalar
        readonly Btn repeatBtn = new Btn { Label = "Tekrar\nsöyle", Action = "repeat", Color = "#3D5A80", Repeatable = false };
        readonly Btn resumeBtn = new Btn { Label = "DEVAM ET", Action = "resume", Color = "#2E7D32", DwellScale = 1.5 };
        // dinlenme modunda da bakıcı tek adımda çağrılabilsin (yanlışlıkla seçilmesin diye uzun bakış)
        readonly Btn pauseAlarmBtn = new Btn { Label = "Bakıcıyı\nçağır", Action = "alarm", Color = "#C62828", DwellScale = 2.0, Repeatable = false };
        readonly Btn alarmOkBtn = new Btn { Label = "TAMAM\n(alarmı sustur)", Action = "alarmOk", Color = "#FFFFFF", TextColor = "#B00020" };
        // sol üstteki dinlenme noktası: uzun bakınca bakış kilitlenir (yalnız bu nokta seçilebilir), yine uzun bakınca açılır.
        // Video/TV oynamaya devam eder: izlerken göz serbestçe gezinsin, hiçbir şey seçilmesin.
        readonly Btn restBtn = new Btn { Label = "Dinlen", Action = "rest", Color = "#263238", DwellScale = 2.0, Repeatable = false };
        bool locked;
        // Noktaya bakarak dinlenirken (göz kırparak) kilit kendiliğinden açılıp kapanmasın: her geçişten sonra
        // bakış noktadan bir kez ayrılmadan nokta yeniden seçilemez.
        bool restNeedLeave; double restAwayMs;
        RectangleF headerRect, spokenRect, statusRect, pauseClockRect;
        readonly List<Btn> targets = new List<Btn>();

        readonly Timer timer = new Timer { Interval = 33 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastMs;
        long lastGazeTick, lastSecond;
        PointF? dot;               // ekranda çizilen (yumuşatılmış) bakış noktası
        Btn lastDrawnTarget; double lastDrawnProgress;
        bool cursorHidden; long lastMouseMove; Point lastMousePos;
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
            long lastFallbackFlash = -20000;
            voice.Fallback += err =>
            {
                if (Uptime.Ms - lastFallbackFlash < 20000) return;   // her cümlede değil
                lastFallbackFlash = Uptime.Ms;
                try { BeginInvoke(new Action(() => Flash("Windows sesi kullanıldı: " + Friendly(err), 9000))); } catch { }
            };
            CreateGazeSource();

            timer.Tick += (s, e) => Tick();
            Shown += (s, e) => { screenBounds = System.Windows.Forms.Screen.FromHandle(Handle).Bounds; Arrange(); timer.Start(); PreloadWhatsApp(); };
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
                bool chrome = b == repeatBtn || b == resumeBtn || b == alarmOkBtn || b == pauseAlarmBtn || b == restBtn;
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
            restBtn.Rect = new RectangleF(headerRect.X, headerRect.Y, hh, hh);
            spokenRect = new RectangleF(restBtn.Rect.Right + g, headerRect.Y, headerRect.Width - rw - hh - 2 * g, hh);
            statusRect = new RectangleF(spokenRect.X + 12, spokenRect.Bottom - 20, spokenRect.Width - 24, 18);
            var content = new RectangleF(g, headerRect.Bottom + g, c.Width - 2 * g, c.Height - headerRect.Bottom - 2 * g);
            L.Arrange(cur, content);
            foreach (var kp in cur.AllButtons().Where(b => b.Type == "keypad").ToList()) BuildKeypad(kp);
            float bw = c.Width * 0.5f, bh = c.Height * 0.4f;
            resumeBtn.Rect = new RectangleF((c.Width - bw) / 2, (c.Height - bh) / 2 + c.Height * 0.08f, bw, bh);
            float aw = c.Width * 0.2f, ah = c.Height * 0.16f;
            pauseAlarmBtn.Rect = new RectangleF(g, c.Height - ah - g, aw, ah);
            pauseClockRect = new RectangleF(c.Width - aw * 1.4f - g, c.Height - ah - g, aw * 1.4f, ah);
            alarmOkBtn.Rect = new RectangleF((c.Width - bw) / 2, c.Height * 0.5f, bw, c.Height * 0.35f);
            RefreshDynamic();
            RebuildTargets();
        }

        void RebuildTargets()
        {
            // Arka planda yenileme (sohbet listesi, yeni mesaj, haber) hastanın dolmakta olan halkasını sıfırlamasın:
            // baktığı buton yerinde ve yazısı aynıysa seçim sürer. Yazısı değiştiyse (liste kaydı) sıfırlanır,
            // yoksa başta baktığından başka bir sohbet seçilebilirdi.
            var keep = dwell.Current;
            string keepLabel = keep == null ? null : Resolve(keep.Label);
            RectangleF keepRect = keep?.Rect ?? RectangleF.Empty;
            RebuildTargetList();
            bool same = keep != null && targets.Contains(keep) && keep.Enabled && keep.IsTarget
                        && Resolve(keep.Label) == keepLabel && keep.Rect == keepRect;
            if (!same) dwell.SoftReset();
            PlaceWeb();
        }

        void RebuildTargetList()
        {
            targets.Clear();
            if (alarm.Active) { targets.Add(alarmOkBtn); }
            else if (paused) { targets.Add(resumeBtn); targets.Add(pauseAlarmBtn); }
            else if (locked) { if (!restNeedLeave) targets.Add(restBtn); }
            else
            {
                targets.AddRange(cur.AllButtons().Where(b => b.IsTarget));
                repeatBtn.Enabled = lastSpoken.Length > 0;
                targets.Add(repeatBtn);
                if (!restNeedLeave) targets.Add(restBtn);
            }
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
                else if (b.Action == "clear")
                {
                    b.Value = b.Value ?? b.Label;   // dosyadaki asıl yazı
                    b.Label = text.Length == 0 && undo.ContainsKey(activeBuf) ? "Geri al" : b.Value;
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
                if (Uptime.Ms - lastGazeTick > 300) { fx.Reset(); fy.Reset(); } // yeni bakış: eski noktadan sürüklenmesin
                lastGazeTick = Uptime.Ms;
                pt = new PointF((float)fx.Filter(cp.X, dt / 1000.0), (float)fy.Filter(cp.Y, dt / 1000.0));
            }

            if (restNeedLeave && pt.HasValue)
            {
                var away = restBtn.Rect; away.Inflate(80, 80);
                restAwayMs = away.Contains(pt.Value) ? 0 : restAwayMs + dt;
                if (restAwayMs > 500) { restNeedLeave = false; RebuildTargets(); InvalidateRect(restBtn.Rect); }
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
                if (Uptime.Ms - alarmStartTick > S.AlarmSeconds * 1000) StopAlarm();
                int phase = (int)(Uptime.Ms / 500 % 2);
                if (phase != lastFlashPhase) { lastFlashPhase = phase; Invalidate(); }
            }
            if (flash.Length > 0 && Uptime.Ms > flashUntil) { flash = ""; InvalidateRect(headerRect); }
            if (Uptime.Ms / 1000 != lastSecond)   // durum yazısı ve saat saniyede bir
            {
                lastSecond = Uptime.Ms / 1000;
                InvalidateRect(statusRect);
                if (paused) InvalidateRect(pauseClockRect);
            }

            ReaderGazeScroll(pt, dt);
            PollWeb();

            // seçim onayı parlamasını söndür
            if (firedBtn != null)
            {
                InvalidateRect(firedRect);
                var fm = new PointF(firedRect.X + firedRect.Width / 2, firedRect.Y + firedRect.Height / 2);
                var fu = targets.FirstOrDefault(t => t.Rect.Contains(fm));
                if (fu != null && fu.Rect != firedRect) InvalidateRect(fu.Rect);
                if (Uptime.Ms - firedTick > FiredMs) firedBtn = null;
            }

            if (fired != null) { MarkFired(fired); Execute(fired); }
        }

        Btn firedBtn; long firedTick; RectangleF firedRect; string firedScreen;
        const int FiredMs = 350;
        // Klavye tuşları her seçimden sonra yeniden üretilir (nesne değişir): parlama konuma ve ekrana bağlı
        void MarkFired(Btn b) { firedBtn = b; firedTick = Uptime.Ms; firedRect = b.Rect; firedScreen = cur?.Id; }

        /// <summary>Seçim onayı: seçimin yapıldığı yer kısa bir an parlar. Klavyede düzen seçimden sonra değiştiği için
        /// butona değil konuma çizilir, hücrelerin üstüne. Ekran değiştiyse yeni ekranın kendisi zaten geri bildirimdir.</summary>
        void DrawFired(Graphics g)
        {
            if (firedBtn == null || cur?.Id != firedScreen) return;
            int age = (int)(Uptime.Ms - firedTick);
            if (age < 0 || age >= FiredMs) return;
            var r = firedRect;
            // düzen değiştiyse, seçilen yerin ortasındaki yeni hücreye tam otursun
            var mid = new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
            var under = targets.FirstOrDefault(t => t.Rect.Contains(mid));
            if (under != null) r = under.Rect;
            int a = (int)(150 * (1 - age / (double)FiredMs));
            using (var path = Rounded(r, Math.Min(22, Math.Min(r.Width, r.Height) * 0.2f)))
            {
                using (var br = new SolidBrush(Color.FromArgb(a, 255, 255, 255))) g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(Math.Min(255, a + 80), ParseColor(L.HighlightColor)), 6)) g.DrawPath(pen, path);
            }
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
            if (mp != lastMousePos) { lastMousePos = mp; lastMouseMove = Uptime.Ms; }
            bool wantHidden = gaze.IsEyeTracker && Uptime.Ms - lastMouseMove > 3000;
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
                case "pause": paused = true; voice.Stop(); _ = YtCommand("cmdPause"); _ = MediaCmd("pause"); break;
                case "resume": paused = false; break;
                case "rest":
                    // seçimden sonra bakış noktadan ayrılmadan yeni seçim başlamaz (DwellEngine): hemen geri açılmaz
                    locked = !locked;
                    restNeedLeave = true; restAwayMs = 0;
                    Flash(locked ? "Bakış kilitlendi. Açmak için sol üstteki noktaya uzun bakın." : "Kilit açıldı", locked ? 5000 : 2500);
                    break;
                case "key":
                    if (b.Target == "\n") { if (text.Length > 0 && !text.EndsWith("\n")) text = text.TrimEnd(' ') + "\n"; }
                    else text += string.IsNullOrEmpty(b.Target) ? b.Label.ToLower(Tr) : b.Target;
                    kpGroup = -1; break;
                case "backspace": if (text.Length > 0) text = text.Substring(0, text.Length - 1); break;
                case "space": if (text.Length > 0 && !text.EndsWith(" ") && !text.EndsWith("\n")) text += " "; break;
                case "clear":
                    // boşken aynı düğme "Geri al" olur: yanlışlıkla silinen uzun yazı gözle baştan yazılmasın
                    if (text.Length > 0) { undo[activeBuf] = text; text = ""; }
                    else if (undo.TryGetValue(activeBuf, out var gone)) { text = gone; undo.Remove(activeBuf); }
                    break;
                case "speakText":
                    if (text.Trim().Length > 0) { pred.Learn(text); Say(text.Trim()); undo[activeBuf] = text; text = ""; }
                    break;
                case "predict":
                    if (!b.Enabled) break;
                    // YouTube aramasında öneri seçilince YouTube'daki gibi hemen aranır
                    if (activeBuf == "yt" && ytSugSet.Contains(b.Label)) { text = b.Label; _ = YtSearch(); }
                    else text = Predictor.Apply(text, b.Label);
                    break;
                case "save":
                    {
                        string t = text.Trim().Length > 0 ? Capitalize(text.Trim()) : lastSpoken;
                        if (t.Length == 0) { Flash("Kaydedilecek cümle yok"); break; }
                        if (saved.Contains(t)) { Flash("Bu cümle zaten kayıtlı"); break; }
                        saved.Insert(0, t);
                        try
                        {
                            Files.WriteAtomic(P("kayitli_cumleler.txt"), string.Join(Environment.NewLine, saved) + Environment.NewLine, new UTF8Encoding(true));
                            Flash("Kaydedildi: " + t);
                        }
                        // hata mesajı "Kaydedildi" ile ezilmesin; listede kalır ama kalıcı olmadığı söylensin
                        catch (Exception ex) { Flash("Kaydedilemedi (program kapanınca kaybolur): " + ex.Message, 6000); }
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
            // bilgisayarın sesi kısık/kapalıysa çağrı duyulmazdı: sesi aç, en az %80 yap (alarm bitince eski hâline döner)
            if (!alarm.Active) GozIletisim.Audio.SystemVolume.EnsureAudible(0.8f);
            voice.SayLocal("Lütfen yanıma gelin.", 100);
            _ = YtCommand("cmdPause");   // video sesi alarmı bastırmasın
            _ = MediaCmd("pause");
            alarm.Start();
            alarmStartTick = Uptime.Ms;
            lastSpoken = "Bakıcı çağrıldı";
        }

        void StopAlarm()
        {
            alarm.Stop();
            GozIletisim.Audio.SystemVolume.Restore();
            RebuildTargets();
            Arrange();
            Invalidate();
        }

        void Flash(string msg, int ms = 3000)
        {
            flash = msg; flashUntil = Uptime.Ms + ms; InvalidateRect(headerRect);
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
            if (n > 0 && activeBuf == "yt") { suggestions = YtSuggestions(text, n); return; }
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
            if (hit != null) { dwell.Reset(); MarkFired(hit); Execute(hit); }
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
            if (alarm.Active) GozIletisim.Audio.SystemVolume.Restore();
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
                var words = s.Split(' ', '\n');
                // klavye grupları ("M N O Ö P") bölünmesin: tek harf alta düşünce ayrı tuş gibi görünüyordu
                string longest = !s.Contains("\n") && words.Length > 1 && words.All(w => w.Length <= 2) ? s
                               : words.OrderByDescending(w => w.Length).FirstOrDefault() ?? "";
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
            if (!paused && !alarm.Active) DrawFired(g);
            if (locked && !paused && !alarm.Active)
            {
                // kilitliyken ekran soluk: hiçbir şeyin seçilmeyeceği belli olsun (gömülü video bunun üstünde, parlak kalır)
                using (var b = new SolidBrush(Color.FromArgb(170, 8, 10, 14))) g.FillRectangle(b, ClientRectangle);
                using (var path = Rounded(spokenRect, 14))
                using (var b = new SolidBrush(Color.FromArgb(28, 36, 46))) g.FillPath(b, path);
                DrawCenteredText(g, "Bakış kilitli · açmak için soldaki noktaya uzun bakın", spokenRect, ParseColor(L.HighlightColor), spokenRect.Height * 0.36f);
            }
            if (!paused && !alarm.Active) DrawRest(g);

            if (paused)
            {
                using (var b = new SolidBrush(Color.FromArgb(225, 8, 10, 14))) g.FillRectangle(b, ClientRectangle);
                DrawCenteredText(g, "Dinlenme modu\nDevam etmek için aşağıdaki butona bakın", new RectangleF(0, ClientSize.Height * 0.08f, ClientSize.Width, ClientSize.Height * 0.25f), Color.Gainsboro, 48);
                DrawButton(g, resumeBtn);
                DrawButton(g, pauseAlarmBtn);
                // büyük saat: dinlenirken zamanı görebilsin
                var now = DateTime.Now;
                var top = new RectangleF(pauseClockRect.X, pauseClockRect.Y, pauseClockRect.Width, pauseClockRect.Height * 0.62f);
                var bot = new RectangleF(pauseClockRect.X, top.Bottom, pauseClockRect.Width, pauseClockRect.Height - top.Height);
                DrawCenteredText(g, now.ToString("HH:mm", Tr), top, Color.Gainsboro, top.Height * 0.9f);
                DrawCenteredText(g, now.ToString("d MMMM dddd", Tr), bot, Color.FromArgb(160, 175, 185), bot.Height * 0.6f);
            }
            if (alarm.Active)
            {
                bool on = (Uptime.Ms / 500) % 2 == 0;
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

            string shown = flash.Length > 0 ? flash : lastSpoken.Length > 0 ? lastSpoken : Resolve(cur.Title ?? "");
            Color col = flash.Length > 0 ? Color.LightGreen : lastSpoken.Length > 0 ? ParseColor(L.HighlightColor) : Color.Gray;
            var tr = new RectangleF(spokenRect.X + 20, spokenRect.Y + 4, spokenRect.Width - 40, spokenRect.Height - 26);
            int px = FitFont(g, shown, tr.Size, tr.Height * 0.62f);
            using (var b = new SolidBrush(col)) g.DrawString(shown, F(px), b, tr, Center);

            // saat ve tarih: yatağa bağlı hastada zaman algısı kaybolabilir, hep görünsün
            var now = DateTime.Now;
            string clockText = now.ToString("HH:mm", Tr) + "   " + now.ToString("d MMMM dddd", Tr);
            var cf = F(Math.Max(14, (int)(statusRect.Height * 1.0f)));
            float cw = g.MeasureString(clockText, cf).Width + 6;
            using (var b = new SolidBrush(Color.FromArgb(200, 215, 225)))
                g.DrawString(clockText, cf, b, new RectangleF(statusRect.Right - cw, statusRect.Y - 2, cw, statusRect.Height + 4), LeftMid);

            string st = Resolve(cur.Title ?? "") + "   ·   " + gaze.Status + (speaker.HasTurkish ? "" : "   ·   " + speaker.VoiceInfo)
                        + (voice.LastEngine.Length > 0 ? "   ·   Ses: " + voice.LastEngine : "");
            var sr = new RectangleF(statusRect.X, statusRect.Y, Math.Max(10, statusRect.Width - cw - 16), statusRect.Height);
            using (var b = new SolidBrush(Color.FromArgb(120, 140, 155))) g.DrawString(st, F(14), b, sr, LeftMid);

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
                case "textarea": DrawTextArea(g, c); return;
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
            // uzun metinde sonu görünsün. Her karede harf harf ölçmek zayıf bilgisayarda bakış halkasını takıltıyordu:
            // sonuç önbellekte, ölçüm ikili aramayla.
            string key = t + "\u0001" + (int)inner.Width + "\u0001" + font.Size;
            if (key != textBarKey)
            {
                textBarKey = key;
                if (g.MeasureString(t, font).Width > inner.Width)
                {
                    int lo = 1, hi = t.Length - 1;   // atılacak baştaki karakter sayısı
                    while (lo < hi)
                    {
                        int mid = (lo + hi) / 2;
                        if (g.MeasureString(t.Substring(mid), font).Width > inner.Width) lo = mid + 1; else hi = mid;
                    }
                    textBarShown = t.Substring(lo);
                }
                else textBarShown = t;
            }
            using (var b = new SolidBrush(col)) g.DrawString(textBarShown, font, b, inner, LeftMid);
        }
        string textBarKey, textBarShown;

        /// <summary>Not yazma alanı: çok satırlı, yazı uzayınca son satırlar görünür.</summary>
        void DrawTextArea(Graphics g, Btn c)
        {
            using (var path = Rounded(c.Rect, 14))
            using (var b = new SolidBrush(Color.FromArgb(250, 248, 240))) g.FillPath(b, path);
            var inner = new RectangleF(c.Rect.X + 24, c.Rect.Y + 14, c.Rect.Width - 48, c.Rect.Height - 28);
            var font = Fr(Math.Max(18, (int)(Math.Min(44, c.Rect.Height * 0.16) * S.FontScale)));
            if (text.Length == 0)
            {
                using (var b = new SolidBrush(Color.Gray)) g.DrawString("Notunuzu yazmaya başlayın...", font, b, inner, ReaderFmtNear);
                return;
            }
            string t = SentenceCase(text) + "|";
            string key = t + "\u0001" + (int)inner.Width + "\u0001" + (int)inner.Height + "\u0001" + font.Size;
            if (key != textAreaKey)
            {
                textAreaKey = key;
                // sığmıyorsa baştan kırp (ikili arama): yazılan son kısım hep görünsün
                if (g.MeasureString(t, font, (int)inner.Width, ReaderFmtNear).Height > inner.Height)
                {
                    int lo = 1, hi = t.Length - 1;
                    while (lo < hi)
                    {
                        int mid = (lo + hi) / 2;
                        if (g.MeasureString(t.Substring(mid), font, (int)inner.Width, ReaderFmtNear).Height > inner.Height) lo = mid + 1; else hi = mid;
                    }
                    // kelime ortasından başlamasın
                    int sp = t.IndexOfAny(new[] { ' ', '\n' }, lo);
                    textAreaShown = "…" + (sp > 0 && sp - lo < 30 ? t.Substring(sp + 1) : t.Substring(lo));
                }
                else textAreaShown = t;
            }
            var clip = g.Clip;
            g.SetClip(inner);
            using (var b = new SolidBrush(Color.FromArgb(20, 20, 20))) g.DrawString(textAreaShown, font, b, inner, ReaderFmtNear);
            g.Clip = clip;
        }
        string textAreaKey, textAreaShown;
        static readonly StringFormat ReaderFmtNear = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near };

        /// <summary>Cümle başlarını büyük harf yapar (klavye küçük harf yazar).</summary>
        static string SentenceCase(string t)
        {
            if (string.IsNullOrEmpty(t)) return t ?? "";
            var sb = new StringBuilder(t);
            bool start = true;
            for (int i = 0; i < sb.Length; i++)
            {
                char ch = sb[i];
                if (start && char.IsLetter(ch)) { sb[i] = char.ToUpper(ch, Tr); start = false; }
                else if (ch == '.' || ch == '!' || ch == '?' || ch == '\n') start = true;
                else if (!char.IsWhiteSpace(ch)) start = false;
            }
            return sb.ToString();
        }

        /// <summary>Sol üstteki dinlenme noktası.</summary>
        void DrawRest(Graphics g)
        {
            var r = restBtn.Rect;
            float d = Math.Min(r.Width, r.Height) * 0.86f;
            var c = new RectangleF(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
            bool hot = dwell.Current == restBtn;
            Color fill = locked ? Color.FromArgb(255, 193, 7) : Color.FromArgb(38, 50, 56);
            if (hot) fill = Lighten(fill, 0.15f);
            using (var b = new SolidBrush(fill)) g.FillEllipse(b, c);
            using (var pen = new Pen(locked ? Color.FromArgb(255, 236, 179) : Color.FromArgb(96, 125, 139), 3)) g.DrawEllipse(pen, c);
            // ortada küçük nokta: bakılacak yer belli olsun
            float dd = d * 0.16f;
            using (var b = new SolidBrush(locked ? Color.FromArgb(60, 40, 0) : Color.FromArgb(255, 210, 63)))
                g.FillEllipse(b, c.X + (d - dd) / 2, c.Y + d * 0.24f - dd / 2, dd, dd);
            var tr = new RectangleF(c.X + 4, c.Y + d * 0.38f, d - 8, d * 0.5f);
            DrawCenteredText(g, locked ? "Kilidi\naç" : (restNeedLeave ? "" : "Dinlen"), tr, locked ? Color.FromArgb(40, 30, 0) : Color.Gainsboro, d * 0.2f);
            if (hot && dwell.Progress > 0)
                using (var pen = new Pen(ParseColor(L.HighlightColor), 7) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, Inflate(c, 3), -90, (float)(360 * dwell.Progress));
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
            if (b.Thumb != null && b.Enabled && b.Type == "item") { DrawVideoItem(g, b); return; }
            var r = b.Rect;
            // boş liste kutusu: dolu koyu blok yerine ince kesik çerçeve (bozuk/eksik gibi görünmesin)
            if (!b.Enabled && string.IsNullOrEmpty(b.Label) && (b.Type == "item" || b.Type == "saved" || b.Type == "predict"))
            {
                using (var path = Rounded(Inflate(r, -2), Math.Min(22, Math.Min(r.Width, r.Height) * 0.2f)))
                using (var pen = new Pen(Color.FromArgb(45, 255, 255, 255), 2) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, path);
                return;
            }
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
                int px = LabelPx(g, label, r);
                // klavye harf grupları aynı boyutta yazılsın (biri iri biri ufak olunca dağınık görünüyordu)
                if (b.Action == "kgroup")
                    foreach (var o in cur.AllButtons())
                        if (o.Action == "kgroup" && o != b && o.Rect.Width > 1) px = Math.Min(px, LabelPx(g, Resolve(o.Label), o.Rect));
                Color tc = b.Enabled ? ParseColor(b.TextColor ?? L.TextColor) : Color.FromArgb(90, 255, 255, 255);
                using (var br = new SolidBrush(tc)) g.DrawString(label, F(px), br, inner, Center);
            }
        }

        int LabelPx(Graphics g, string label, RectangleF r)
        {
            var inner = Inflate(r, -Math.Min(14, r.Width * 0.06f));
            double maxPx = label.Length <= 2 ? r.Height * 0.5 : Math.Min(r.Height * 0.34, r.Width * 0.22);
            return FitFont(g, label, inner.Size, (float)(maxPx * S.FontScale));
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
