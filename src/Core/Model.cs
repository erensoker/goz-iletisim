using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace GozIletisim.Core
{
    /// <summary>Kullanıcı ayarları (settings.json). Değişince dosyaya yazılır.</summary>
    public class Settings
    {
        public int DwellMs = 1000;            // normal butonlar için bakma süresi
        public int KeyboardDwellMs = 900;     // klavye tuşları için bakma süresi
        public int CooldownMs = 700;          // seçimden sonra kısa bekleme
        public int GraceMs = 350;             // göz kırpma / anlık kayma toleransı
        public int SnapMarginPx = 45;         // bakış en yakın butona bu mesafeden "yapışır"
        public double SmoothMinCutoff = 0.8;  // titreme yumuşatma (küçük = daha yumuşak)
        public double SmoothBeta = 0.01;      // hızlı harekette gecikmeyi azaltır
        public bool ShowGazeDot = true;
        public string GazeSource = "auto";    // auto | tobii | mouse
        public int SpeechRate = 0;            // -10..10
        public int SpeechVolume = 100;        // 0..100
        public string VoiceName = "";         // boşsa Türkçe ses otomatik seçilir
        public int AlarmSeconds = 60;
        public double FontScale = 1.0;
        public bool TopMost = true;
        public string TtsProvider = "windows"; // windows | openai
        public string OpenAiVoice = "";       // boşsa yapay_zeka.json'daki varsayılan
        public bool AiEnabled = false;        // yapay zekâ (ChatGPT) özellikleri
        public string KeyboardLayout = "alfabetik";
        public string QuranReciter = "";      // boşsa aktiviteler.json'daki ilk okuyan

        public static Settings Load(string path)
        {
            var s = new Settings();
            if (!File.Exists(path) && !File.Exists(path + ".bak")) { s.Save(path); return s; }
            // bozuksa (yarım yazılmış, elle hatalı düzenlenmiş) yedeğe, o da yoksa varsayılanlara dön: program her durumda açılsın
            var d = Files.ReadWithBackup(path, t => Json.Parse(t) as Dictionary<string, object>);
            if (d == null)
            {
                try { if (File.Exists(path)) File.Copy(path, path + ".bozuk", true); } catch { }
                s.Save(path);
                return s;
            }
            s.DwellMs = (int)d.Num("dwellMs", s.DwellMs);
            s.KeyboardDwellMs = (int)d.Num("keyboardDwellMs", s.KeyboardDwellMs);
            s.CooldownMs = (int)d.Num("cooldownMs", s.CooldownMs);
            s.GraceMs = (int)d.Num("graceMs", s.GraceMs);
            s.SnapMarginPx = (int)d.Num("snapMarginPx", s.SnapMarginPx);
            s.SmoothMinCutoff = d.Num("smoothMinCutoff", s.SmoothMinCutoff);
            s.SmoothBeta = d.Num("smoothBeta", s.SmoothBeta);
            s.ShowGazeDot = d.Bool("showGazeDot", s.ShowGazeDot);
            s.GazeSource = d.Str("gazeSource", s.GazeSource);
            s.SpeechRate = (int)d.Num("speechRate", s.SpeechRate);
            s.SpeechVolume = (int)d.Num("speechVolume", s.SpeechVolume);
            s.VoiceName = d.Str("voiceName", s.VoiceName);
            s.AlarmSeconds = (int)d.Num("alarmSeconds", s.AlarmSeconds);
            s.FontScale = d.Num("fontScale", s.FontScale);
            s.TopMost = d.Bool("topMost", s.TopMost);
            s.TtsProvider = d.Str("ttsProvider", s.TtsProvider);
            s.OpenAiVoice = d.Str("openAiVoice", s.OpenAiVoice);
            s.AiEnabled = d.Bool("aiEnabled", s.AiEnabled);
            s.KeyboardLayout = d.Str("keyboardLayout", s.KeyboardLayout);
            s.QuranReciter = d.Str("quranReciter", s.QuranReciter);
            s.Clamp();
            return s;
        }

        public void Clamp()
        {
            DwellMs = Math.Max(300, Math.Min(4000, DwellMs));
            KeyboardDwellMs = Math.Max(300, Math.Min(4000, KeyboardDwellMs));
            SpeechRate = Math.Max(-10, Math.Min(10, SpeechRate));
            SpeechVolume = Math.Max(10, Math.Min(100, SpeechVolume));
            SnapMarginPx = Math.Max(0, Math.Min(200, SnapMarginPx));
            FontScale = Math.Max(0.5, Math.Min(2.0, FontScale));
            CooldownMs = Math.Max(0, Math.Min(5000, CooldownMs));
            GraceMs = Math.Max(0, Math.Min(2000, GraceMs));
            AlarmSeconds = Math.Max(10, Math.Min(3600, AlarmSeconds));   // 0 olursa alarm hemen susardı
            if (SmoothMinCutoff <= 0 || double.IsNaN(SmoothMinCutoff)) SmoothMinCutoff = 0.8;
            if (SmoothBeta < 0 || double.IsNaN(SmoothBeta)) SmoothBeta = 0.01;
            if (GazeSource != "auto" && GazeSource != "tobii" && GazeSource != "mouse") GazeSource = "auto";
            if (TtsProvider != "windows" && TtsProvider != "openai") TtsProvider = "windows";
        }

        public Dictionary<string, object> ToDict() => new Dictionary<string, object> {
            {"dwellMs", (double)DwellMs}, {"keyboardDwellMs", (double)KeyboardDwellMs}, {"cooldownMs", (double)CooldownMs},
            {"graceMs", (double)GraceMs}, {"snapMarginPx", (double)SnapMarginPx}, {"smoothMinCutoff", SmoothMinCutoff},
            {"smoothBeta", SmoothBeta}, {"showGazeDot", ShowGazeDot}, {"gazeSource", GazeSource},
            {"speechRate", (double)SpeechRate}, {"speechVolume", (double)SpeechVolume}, {"voiceName", VoiceName},
            {"alarmSeconds", (double)AlarmSeconds}, {"fontScale", FontScale}, {"topMost", TopMost},
            {"ttsProvider", TtsProvider}, {"openAiVoice", OpenAiVoice}, {"aiEnabled", AiEnabled}, {"keyboardLayout", KeyboardLayout},
            {"quranReciter", QuranReciter} };

        public void Save(string path)
        {
            try { Files.WriteAtomic(path, Json.Write(ToDict()) + "\n"); } catch { /* yazılamazsa sessizce devam */ }
        }

        /// <summary>Etiketlerdeki {dwellMs} gibi yer tutucular için değer.</summary>
        public string Get(string key)
        {
            switch (key.ToLowerInvariant())
            {
                case "dwellms": return DwellMs.ToString(CultureInfo.InvariantCulture);
                case "dwells": return (DwellMs / 1000.0).ToString("0.0", CultureInfo.GetCultureInfo("tr-TR"));
                case "keyboarddwellms": return KeyboardDwellMs.ToString(CultureInfo.InvariantCulture);
                case "keyboarddwells": return (KeyboardDwellMs / 1000.0).ToString("0.0", CultureInfo.GetCultureInfo("tr-TR"));
                case "speechrate": return SpeechRate.ToString(CultureInfo.InvariantCulture);
                case "speechvolume": return SpeechVolume.ToString(CultureInfo.InvariantCulture);
                case "showgazedot": return ShowGazeDot ? "Açık" : "Kapalı";
                case "gazesource": return GazeSource;
                case "snapmarginpx": return SnapMarginPx.ToString(CultureInfo.InvariantCulture);
                case "fontscale": return FontScale.ToString("0.0", CultureInfo.GetCultureInfo("tr-TR"));
                case "ttsprovider": return TtsProvider == "openai" ? "OpenAI (doğal)" : "Windows";
                case "aienabled": return AiEnabled ? "Açık" : "Kapalı";
                case "keyboardlayout": return KeyboardLayout;
                case "openaivoice": return OpenAiVoice;
            }
            return null;
        }

        /// <summary>Ayarlar ekranındaki +/- butonları için.</summary>
        public bool Adjust(string key, double delta)
        {
            switch (key.ToLowerInvariant())
            {
                case "dwellms": DwellMs += (int)delta; break;
                case "keyboarddwellms": KeyboardDwellMs += (int)delta; break;
                case "speechrate": SpeechRate += (int)delta; break;
                case "speechvolume": SpeechVolume += (int)delta; break;
                case "snapmarginpx": SnapMarginPx += (int)delta; break;
                case "fontscale": FontScale = Math.Round(FontScale + delta, 2); break;
                case "showgazedot": ShowGazeDot = !ShowGazeDot; break;
                case "aienabled": AiEnabled = !AiEnabled; break;
                case "ttsprovider": TtsProvider = TtsProvider == "openai" ? "windows" : "openai"; break;
                case "gazesource":
                    GazeSource = GazeSource == "auto" ? "tobii" : GazeSource == "tobii" ? "mouse" : "auto"; break;
                default: return false;
            }
            Clamp();
            return true;
        }
    }

    /// <summary>Ekrandaki seçilebilir her şey: buton, klavye tuşu, vücut haritası bölgesi.</summary>
    public class Btn
    {
        public string Type = "button";   // button | textbar | predict | canvas | label | message | spacer
        public string Label = "";
        public string Action;            // speak | goto | back | home | alarm | pause | key | backspace | space | clear | speakText | predict | adjust | exit | region
        public string Speak;             // söylenecek metin (boşsa etiket)
        public string Target;            // goto için ekran id; key için karakter; adjust için ayar adı
        public string Then;              // seçimden sonra açılacak ekran (takip ekranları için kanca)
        public string SetVar;            // seçilince {değişken} olarak saklanacak isim
        public string Value;             // SetVar için değer (boşsa Speak, o da boşsa etiket)
        public string Sound;             // isteğe bağlı .wav (sesler klasörü)
        public double Delta;
        public double W = 1;
        public double DwellScale = 1;
        public bool? Repeatable;
        public string Color;
        public string TextColor;
        public int Index;                // predict için kaçıncı öneri
        // tuval (vücut haritası) alanları
        public string Shape = "rect";    // rect | ellipse
        public RectangleF Box;           // tuval içinde 0..1 arası konum
        public double Aspect = 1.6;      // canvas genişlik/yükseklik
        public string LeftLabel, RightLabel;
        public List<Btn> Regions;
        public List<Btn> Children;      // col (alt alta butonlar) ve keypad (çalışma anında üretilir)
        public double H = 1;            // col içindeki yükseklik payı
        public string List;             // item: hangi listeden

        // çalışma anında hesaplanır
        public RectangleF Rect;
        public bool Enabled = true;
        public string Thumb;            // liste öğesinin kapak resmi (YouTube video kimliği)

        public bool IsTarget => Enabled && Type != "textbar" && Type != "label" && Type != "message" && Type != "spacer" && Type != "canvas"
                                && Type != "col" && Type != "keypad" && Type != "reader" && Type != "web" && Type != "textarea";

        public static Btn FromDict(Dictionary<string, object> d)
        {
            var b = new Btn
            {
                Type = d.Str("type", "button"),
                Label = d.Str("label", ""),
                Action = d.Str("action"),
                Speak = d.Str("speak"),
                Target = d.Str("target") ?? d.Str("goto") ?? d.Str("key"),
                Then = d.Str("then"),
                SetVar = d.Str("setVar"),
                Value = d.Str("value"),
                Sound = d.Str("sound"),
                Delta = d.Num("delta", 0),
                W = d.Num("w", 1),
                DwellScale = d.Num("dwell", 1),
                Color = d.Str("color"),
                TextColor = d.Str("textColor"),
                Index = (int)d.Num("index", 0),
                Shape = d.Str("shape", "rect"),
                Aspect = d.Num("aspect", 1.6),
                LeftLabel = d.Str("leftLabel"),
                RightLabel = d.Str("rightLabel"),
                H = d.Num("h", 1),
                List = d.Str("list"),
            };
            var kids = d.Arr("buttons");
            if (kids != null)
            {
                b.Children = new List<Btn>();
                foreach (var o in kids) b.Children.Add(FromDict((Dictionary<string, object>)o));
            }
            if (d.TryGetValue("repeat", out var r) && r is bool rb) b.Repeatable = rb;
            var box = d.Arr("box");
            if (box != null && box.Count == 4)
                b.Box = new RectangleF((float)(double)box[0], (float)(double)box[1], (float)(double)box[2], (float)(double)box[3]);
            var regs = d.Arr("regions");
            if (regs != null)
            {
                b.Regions = new List<Btn>();
                foreach (var o in regs)
                {
                    var rb2 = FromDict((Dictionary<string, object>)o);
                    if (rb2.Action == null) rb2.Action = "region";
                    b.Regions.Add(rb2);
                }
            }
            if (b.Action == null)
            {
                if (b.Type == "predict") b.Action = "predict";
                else if (b.Type == "item") b.Action = "item";
                else if (b.Type == "saved") b.Action = "saved";   // eksikti: kayıtlı cümleler seçilince hiç söylenmiyordu
                else if (d.ContainsKey("goto")) b.Action = "goto";
                else if (d.ContainsKey("key")) b.Action = "key";
                else if (b.Speak != null) b.Action = "speak";
            }
            return b;
        }

        public bool IsRepeatable => Repeatable ?? (Action == "key" || Action == "backspace" || Action == "adjust");
    }

    public class Row
    {
        public double H = 1;
        public List<Btn> Cells = new List<Btn>();
    }

    public class Screen
    {
        public string Id;
        public string Title;
        public bool Keyboard;   // klavye bakma süresi kullanılır
        public string TextBuffer; // bu ekranın yazı alanı (main | wa | yt); boşsa önceki kullanılır
        public string WebApp;     // whatsapp | youtube | keep ; boşsa gömülü tarayıcı kapatılır
        public List<Row> Rows = new List<Row>();

        public IEnumerable<Btn> AllButtons()
        {
            foreach (var r in Rows)
                foreach (var c in r.Cells)
                    foreach (var x in Walk(c)) yield return x;
        }

        static IEnumerable<Btn> Walk(Btn c)
        {
            yield return c;
            if (c.Regions != null) foreach (var g in c.Regions) yield return g;
            if (c.Children != null) foreach (var k in c.Children) foreach (var x in Walk(k)) yield return x;
        }
    }

    public class Layout
    {
        public Dictionary<string, Screen> Screens = new Dictionary<string, Screen>(StringComparer.OrdinalIgnoreCase);
        public string Start = "home";
        public string Background = "#11161C";
        public string ButtonColor = "#2B3A4A";
        public string TextColor = "#FFFFFF";
        public string HighlightColor = "#FFD23F";
        public double Gap = 10;

        public static Layout Load(string path)
        {
            var root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path));
            var L = new Layout
            {
                Start = root.Str("start", "home"),
                Background = root.Str("background", "#11161C"),
                ButtonColor = root.Str("buttonColor", "#2B3A4A"),
                TextColor = root.Str("textColor", "#FFFFFF"),
                HighlightColor = root.Str("highlightColor", "#FFD23F"),
                Gap = root.Num("gap", 10),
            };
            var screens = root.Arr("screens") ?? throw new FormatException("'screens' listesi yok");
            foreach (var so in screens)
            {
                var sd = (Dictionary<string, object>)so;
                var s = new Screen { Id = sd.Str("id"), Title = sd.Str("title", ""), Keyboard = sd.Bool("keyboard", false),
                                     TextBuffer = sd.Str("textBuffer"), WebApp = sd.Str("webApp") };
                foreach (var ro in sd.Arr("rows") ?? new List<object>())
                {
                    var rd = (Dictionary<string, object>)ro;
                    var row = new Row { H = rd.Num("h", 1) };
                    foreach (var co in rd.Arr("buttons") ?? new List<object>())
                        row.Cells.Add(Btn.FromDict((Dictionary<string, object>)co));
                    s.Rows.Add(row);
                }
                if (string.IsNullOrEmpty(s.Id)) throw new FormatException("Ekranın 'id' alanı boş");
                L.Screens[s.Id] = s;
            }
            if (!L.Screens.ContainsKey(L.Start)) throw new FormatException("Başlangıç ekranı bulunamadı: " + L.Start);
            return L;
        }

        /// <summary>Ekran alanına göre buton dikdörtgenlerini hesaplar.</summary>
        public void Arrange(Screen s, RectangleF area)
        {
            float gap = (float)Gap;
            double totalH = 0;
            foreach (var r in s.Rows) totalH += r.H;
            float y = area.Y;
            float usableH = area.Height - gap * (s.Rows.Count - 1);
            foreach (var r in s.Rows)
            {
                float rh = (float)(usableH * r.H / totalH);
                double totalW = 0;
                foreach (var c in r.Cells) totalW += c.W;
                float usableW = area.Width - gap * (r.Cells.Count - 1);
                float x = area.X;
                foreach (var c in r.Cells)
                {
                    float cw = (float)(usableW * c.W / totalW);
                    c.Rect = new RectangleF(x, y, cw, rh);
                    if (c.Type == "canvas" && c.Regions != null) ArrangeCanvas(c);
                    if (c.Type == "col" && c.Children != null) ArrangeCol(c, gap);
                    x += cw + gap;
                }
                y += rh + gap;
            }
        }

        /// <summary>col: alt hücreleri dikey olarak h paylarına göre dizer.</summary>
        public static void ArrangeCol(Btn c, float gap)
        {
            double total = 0;
            foreach (var k in c.Children) total += k.H;
            float usable = c.Rect.Height - gap * (c.Children.Count - 1);
            float y = c.Rect.Y;
            foreach (var k in c.Children)
            {
                float h = (float)(usable * k.H / Math.Max(0.001, total));
                k.Rect = new RectangleF(c.Rect.X, y, c.Rect.Width, h);
                if (k.Type == "col" && k.Children != null) ArrangeCol(k, gap);
                y += h + gap;
            }
        }

        /// <summary>Hücreyi ızgara halinde eşit parçalara böler (keypad, listeler için).</summary>
        public static void Grid(List<Btn> items, RectangleF area, int cols, float gap)
        {
            if (items.Count == 0) return;
            cols = Math.Max(1, Math.Min(cols, items.Count));
            int rows = (items.Count + cols - 1) / cols;
            float w = (area.Width - gap * (cols - 1)) / cols, h = (area.Height - gap * (rows - 1)) / rows;
            for (int i = 0; i < items.Count; i++)
                items[i].Rect = new RectangleF(area.X + (i % cols) * (w + gap), area.Y + (i / cols) * (h + gap), w, h);
        }

        static void ArrangeCanvas(Btn c)
        {
            // en-boy oranını koruyarak ortala
            var r = c.Rect;
            float w = r.Width, h = r.Width / (float)c.Aspect;
            if (h > r.Height) { h = r.Height; w = h * (float)c.Aspect; }
            var cv = new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            c.Rect = cv;
            foreach (var g in c.Regions)
                g.Rect = new RectangleF(cv.X + g.Box.X * w, cv.Y + g.Box.Y * h, g.Box.Width * w, g.Box.Height * h);
        }
    }
}
