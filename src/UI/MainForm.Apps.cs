using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GozIletisim.Ai;
using GozIletisim.Core;
using ScreenModel = GozIletisim.Core.Screen;

namespace GozIletisim.UI
{
    /// <summary>Gruplu klavye, listeler, okuyucu, haberler, WhatsApp, YouTube ve yapay zekâ.</summary>
    public sealed partial class MainForm
    {
        class ListItem { public string Label; public object Data; }

        KeypadLayouts keypads;
        OpenAiClient ai;
        List<NewsSource> newsSources = new List<NewsSource>();
        Dictionary<string, object> webCfg = new Dictionary<string, object>();
        readonly Dictionary<string, List<ListItem>> lists = new Dictionary<string, List<ListItem>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> listPage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int kpGroup = -1;

        // okuyucu (haber metni, WhatsApp mesajları)
        string readerTitle = "";
        List<string> readerParas = new List<string>();
        float readerScroll, readerContentH, readerViewH;
        bool readerToEnd;
        double readerZoneMs; int readerZone;

        // gömülü tarayıcı
        WebHost web;
        bool webBusy; int lastPoll;
        string waCurrent = "";
        bool waOpenedExact;
        string waState = "";
        string pendingUrl;      // tarayıcı açılınca gidilecek adres (YouTube girişi)
        int waStarted;          // WhatsApp sayfasının açıldığı an
        bool waShownOnce;       // takılınca sayfa bir kez kendiliğinden gösterildi mi

        // ------------------------------------------------------------ yükleme
        void LoadApps()
        {
            keypads = KeypadLayouts.Load(P("klavye.json"));
            if (!keypads.Layouts.ContainsKey(S.KeyboardLayout ?? "")) S.KeyboardLayout = keypads.Names[0];
            var cfg = AiConfig.Load(P("yapay_zeka.json"));
            if (ai == null) ai = new OpenAiClient(cfg, P("yapay_zeka_anahtar.dat"));
            else ai.Cfg = cfg;
            ImportBundledKey();
            try { newsSources = News.LoadSources(P("haberler.json")); } catch (Exception ex) { Flash("haberler.json okunamadı: " + ex.Message); }
            try { webCfg = File.Exists(P("webapps.json")) ? (Dictionary<string, object>)Json.Parse(File.ReadAllText(P("webapps.json"))) : new Dictionary<string, object>(); }
            catch (Exception ex) { webCfg = new Dictionary<string, object>(); Flash("webapps.json okunamadı: " + ex.Message); }
        }

        /// <summary>
        /// Kurulumla gelen openai_anahtar.txt varsa anahtarı bu bilgisayarda şifreli saklar, düz dosyayı siler
        /// ve OpenAI sesini ile yapay zekâyı açar. Böylece her kurulumda elle girmek gerekmez.
        /// </summary>
        void ImportBundledKey()
        {
            string f = P("openai_anahtar.txt");
            if (!File.Exists(f)) return;
            try
            {
                string k = File.ReadAllLines(f).Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("sk-"));
                if (k != null)
                {
                    ai.SetKey(k);
                    S.TtsProvider = "openai";
                    S.AiEnabled = true;
                    S.Save(P("settings.json"));
                    Flash("OpenAI anahtarı yüklendi; doğal ses ve yapay zekâ açık", 6000);
                }
                else Flash("openai_anahtar.txt içinde sk- ile başlayan anahtar bulunamadı", 8000);
            }
            catch (Exception ex) { Flash("Anahtar yüklenemedi: " + ex.Message, 8000); }
            finally { try { File.Delete(f); } catch { } }
        }

        string Cfg(string app, string key)
        {
            if (webCfg.TryGetValue(app, out var a) && a is Dictionary<string, object> d) return d.Str(key);
            return null;
        }

        string AppVar(string k)
        {
            switch (k.ToLowerInvariant())
            {
                case "aikeystate": return ai != null && ai.HasKey ? "kayıtlı" : "yok";
                case "openaivoice": return string.IsNullOrEmpty(S.OpenAiVoice) ? ai?.Cfg.Voice : S.OpenAiVoice;
                case "wadurum": return waState;
                case "wasohbet": return waCurrent;
                case "habersayfa":
                case "listpage": return null;
            }
            return null;
        }

        void RefreshUi()
        {
            UpdateSuggestions();
            Arrange();
            Invalidate();
        }

        // ------------------------------------------------------------ ekran geçişi
        void SetScreen(ScreenModel s)
        {
            var prev = cur;
            cur = s;
            if (!string.IsNullOrEmpty(s.TextBuffer)) activeBuf = s.TextBuffer;
            kpGroup = -1;
            readerZoneMs = 0;
            if (prev != null && prev.Id == "yt_watch" && s.Id != "yt_watch") _ = YtCommand("cmdPause");
            UpdateWebLifecycle(s);
            OnEnterScreen(s);
        }

        void OnEnterScreen(ScreenModel s)
        {
            switch (s.Id)
            {
                case "news_sources":
                    SetList("sources", newsSources.Select(n => new ListItem { Label = n.Name, Data = n }));
                    break;
                case "wa_home":
                    _ = WaRefreshChats();
                    break;
            }
        }

        // ------------------------------------------------------------ listeler
        void SetList(string name, IEnumerable<ListItem> items)
        {
            lists[name] = items.ToList();
            listPage[name] = 0;
        }

        void RefreshListCell(Btn b)
        {
            if (b.Type == "item" && b.List != null)
            {
                lists.TryGetValue(b.List, out var l);
                int size = cur.AllButtons().Count(x => x.Type == "item" && x.List == b.List);
                listPage.TryGetValue(b.List, out int pg);
                int i = pg * size + b.Index;
                b.Enabled = l != null && i < l.Count;
                b.Label = b.Enabled ? l[i].Label : "";
            }
            else if (b.Action == "page" && b.Target != null)
            {
                lists.TryGetValue(b.Target, out var l);
                int size = Math.Max(1, cur.AllButtons().Count(x => x.Type == "item" && x.List == b.Target));
                listPage.TryGetValue(b.Target, out int pg);
                int pages = l == null ? 1 : Math.Max(1, (l.Count + size - 1) / size);
                b.Enabled = b.Delta < 0 ? pg > 0 : pg < pages - 1;
            }
        }

        ListItem ItemOf(Btn b)
        {
            if (!lists.TryGetValue(b.List ?? "", out var l)) return null;
            int size = cur.AllButtons().Count(x => x.Type == "item" && x.List == b.List);
            listPage.TryGetValue(b.List, out int pg);
            int i = pg * size + b.Index;
            return i < l.Count ? l[i] : null;
        }

        // ------------------------------------------------------------ gruplu klavye
        void BuildKeypad(Btn kp)
        {
            var groups = keypads.Get(S.KeyboardLayout);
            kp.Children = new List<Btn>();
            int cols;
            if (kpGroup < 0 || kpGroup >= groups.Count)
            {
                kpGroup = -1;
                for (int i = 0; i < groups.Count; i++)
                    kp.Children.Add(new Btn { Label = groups[i].Label, Action = "kgroup", Index = i, Color = kp.Color ?? "#4527A0", Repeatable = false });
                cols = keypads.Columns;
            }
            else
            {
                foreach (var k in groups[kpGroup].Keys)
                    kp.Children.Add(new Btn { Label = k.ToUpper(Tr), Action = "key", Target = k.ToLower(Tr), Color = "#5E35B1", Repeatable = false });
                kp.Children.Add(new Btn { Label = "Geri", Action = "kback", Color = "#37474F", Repeatable = false });
                cols = kp.Children.Count <= 6 ? 3 : 4;
            }
            LayoutModelGrid(kp, cols);
        }

        void LayoutModelGrid(Btn kp, int cols) => GozIletisim.Core.Layout.Grid(kp.Children, kp.Rect, cols, (float)L.Gap);

        // ------------------------------------------------------------ eylemler
        void ExecuteApp(Btn b)
        {
            switch (b.Action)
            {
                case "kgroup": kpGroup = b.Index; break;
                case "kback": kpGroup = -1; break;
                case "page":
                    if (b.Target != null && b.Enabled)
                    {
                        listPage.TryGetValue(b.Target, out int pg);
                        listPage[b.Target] = Math.Max(0, pg + (int)b.Delta);
                    }
                    break;
                case "item": var it = ItemOf(b); if (it != null) OnItem(b.List, it); break;
                case "scroll": readerScroll += (float)(b.Delta * Math.Max(100, readerViewH)); ClampReader(); break;
                case "readAloud":
                    voice.SayMany(new List<string> { readerTitle }.Concat(readerParas).ToList());
                    break;
                case "stopSpeech": voice.Stop(); break;
                case "summarize": _ = Summarize(); break;
                case "aiSentence": _ = AiSentence(); break;
                case "cycle":
                    if (string.Equals(b.Target, "keyboardLayout", StringComparison.OrdinalIgnoreCase))
                        S.KeyboardLayout = keypads.Next(S.KeyboardLayout);
                    else if (string.Equals(b.Target, "openAiVoice", StringComparison.OrdinalIgnoreCase))
                    {
                        var vs = ai.Cfg.Voices;
                        string curV = string.IsNullOrEmpty(S.OpenAiVoice) ? ai.Cfg.Voice : S.OpenAiVoice;
                        S.OpenAiVoice = vs[(vs.IndexOf(curV) + 1) % vs.Count];
                        voice.Say("Merhaba, sesim böyle duyuluyor.");
                    }
                    S.Save(P("settings.json"));
                    break;
                case "aiKey": AskKey(); break;
                case "prepareVoices": PrepareVoices(); break;
                case "waRefresh": _ = WaRefreshChats(); break;
                case "waMessages": _ = WaLoadMessages(); break;
                case "waReadAloud": WaReadAloud(); break;
                case "waScroll": _ = WebWheel(Cfg("whatsapp", "listPoint"), b.Delta); break;
                case "waSend": _ = WaSend(); break;
                case "ytSearch": _ = YtSearch(); break;
                case "yt": _ = YtCommand(b.Target); break;
                case "ytLogin": YtLogin(); break;

                default: Flash("Bilinmeyen eylem: " + b.Action); break;
            }
        }

        void OnItem(string list, ListItem it)
        {
            switch (list)
            {
                case "sources": _ = LoadHeadlines((NewsSource)it.Data); break;
                case "headlines": _ = OpenArticle((NewsItem)it.Data); break;
                case "aiOptions": text = it.Label; Back(); break;
                case "waChats": _ = WaOpenChat(it.Label); break;
                case "ytResults": _ = YtWatch((string)it.Data); break;
            }
        }

        // ------------------------------------------------------------ okuyucu
        void SetReader(string title, IEnumerable<string> paras, bool toEnd = false)
        {
            readerTitle = title ?? "";
            readerParas = paras.ToList();
            readerScroll = 0;
            readerToEnd = toEnd;
        }

        void ClampReader() => readerScroll = Math.Max(0, Math.Min(readerScroll, Math.Max(0, readerContentH - readerViewH)));

        /// <summary>Okuyucunun alt kenarına bakınca aşağı, üst kenarına bakınca yukarı kayar.</summary>
        void ReaderGazeScroll(PointF? pt, double dt)
        {
            if (paused || alarm.Active) return;
            var rd = cur.AllButtons().FirstOrDefault(x => x.Type == "reader");
            if (rd == null || !pt.HasValue || !rd.Rect.Contains(pt.Value)) { readerZoneMs = 0; readerZone = 0; return; }
            var r = rd.Rect; float y = pt.Value.Y;
            int zone = y > r.Bottom - r.Height * 0.18f ? 1 : y < r.Top + r.Height * 0.12f ? -1 : 0;
            if (zone != readerZone) { readerZone = zone; readerZoneMs = 0; }
            if (zone == 0) return;
            readerZoneMs += dt;
            if (readerZoneMs < 500) return;
            float speed = readerZoneMs > 2500 ? 170f : 85f;  // px/sn, uzun bakınca hızlanır
            float old = readerScroll;
            readerScroll += zone * speed * (float)dt / 1000f;
            ClampReader();
            if (Math.Abs(old - readerScroll) > 0.1f) InvalidateRect(rd.Rect);
        }

        void DrawReader(Graphics g, Btn c)
        {
            var r = c.Rect;
            using (var path = Rounded(r, 14))
            using (var b = new SolidBrush(Color.FromArgb(246, 244, 236))) g.FillPath(b, path);
            var inner = new RectangleF(r.X + 28, r.Y + 18, r.Width - 64, r.Height - 36);
            readerViewH = inner.Height;
            int titlePx = (int)(38 * S.FontScale), bodyPx = (int)(32 * S.FontScale);
            string body = string.Join("\n\n", readerParas);
            var tf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near };
            float th = readerTitle.Length > 0 ? g.MeasureString(readerTitle, F(titlePx), (int)inner.Width, tf).Height + 16 : 0;
            float bh = body.Length > 0 ? g.MeasureString(body, Fr(bodyPx), (int)inner.Width, tf).Height : 0;
            readerContentH = th + bh + 20;
            if (readerToEnd) { readerScroll = float.MaxValue; readerToEnd = false; }
            ClampReader();

            var clip = g.Clip;
            g.SetClip(inner);
            float y = inner.Y - readerScroll;
            if (th > 0)
                using (var br = new SolidBrush(Color.FromArgb(20, 60, 110)))
                    g.DrawString(readerTitle, F(titlePx), br, new RectangleF(inner.X, y, inner.Width, th + 2000), tf);
            using (var br = new SolidBrush(Color.FromArgb(25, 25, 25)))
                g.DrawString(body, Fr(bodyPx), br, new RectangleF(inner.X, y + th, inner.Width, bh + 2000), tf);
            g.Clip = clip;

            // kaydırma çubuğu ve kenar ipuçları
            if (readerContentH > readerViewH)
            {
                float trackH = r.Height - 24, barH = Math.Max(40, trackH * readerViewH / readerContentH);
                float barY = r.Y + 12 + (trackH - barH) * (readerScroll / Math.Max(1, readerContentH - readerViewH));
                using (var b = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillRectangle(b, r.Right - 22, r.Y + 12, 10, trackH);
                using (var b = new SolidBrush(Color.FromArgb(160, 30, 90, 160))) g.FillRectangle(b, r.Right - 22, barY, 10, barH);
                using (var b = new SolidBrush(Color.FromArgb(readerZone == 1 ? 160 : 50, 30, 90, 160)))
                {
                    if (readerScroll < readerContentH - readerViewH - 1)
                        g.FillPolygon(b, new[] { new PointF(r.X + r.Width / 2 - 30, r.Bottom - 26), new PointF(r.X + r.Width / 2 + 30, r.Bottom - 26), new PointF(r.X + r.Width / 2, r.Bottom - 8) });
                }
                using (var b = new SolidBrush(Color.FromArgb(readerZone == -1 ? 160 : 50, 30, 90, 160)))
                {
                    if (readerScroll > 1)
                        g.FillPolygon(b, new[] { new PointF(r.X + r.Width / 2 - 30, r.Y + 26), new PointF(r.X + r.Width / 2 + 30, r.Y + 26), new PointF(r.X + r.Width / 2, r.Y + 8) });
                }
            }
        }

        readonly Dictionary<int, Font> readFonts = new Dictionary<int, Font>();
        Font Fr(int px)
        {
            px = Math.Max(10, px);
            if (!readFonts.TryGetValue(px, out var f)) readFonts[px] = f = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
            return f;
        }

        void DrawWebPlaceholder(Graphics g, Btn c)
        {
            using (var b = new SolidBrush(Color.FromArgb(20, 26, 32))) g.FillRectangle(b, c.Rect);
            string msg = web == null ? "Açılıyor..." : web.Ready ? "" : "Yükleniyor...";
            if (web == null && WebHost.RuntimeVersion() == null) msg = "Microsoft Edge WebView2 kurulu değil.\nBENIOKU.txt dosyasına bakın.";
            DrawCenteredText(g, msg, c.Rect, Color.Gray, 34);
        }

        // ------------------------------------------------------------ haberler
        async Task LoadHeadlines(NewsSource src)
        {
            Flash("Haberler yükleniyor: " + src.Name, 20000);
            try
            {
                var items = await Task.Run(() => News.FetchFeed(src.Url));
                if (items.Count == 0) { Flash("Bu kaynakta haber bulunamadı"); return; }
                SetList("headlines", items.Select(n => new ListItem { Label = n.Title, Data = n }));
                vars["kaynak"] = src.Name;
                Flash("");
                if (cur.Id == "news_sources") Go("news_list");
            }
            catch { Flash("Haberler alınamadı. İnternet bağlantısını kontrol edin.", 5000); }
            RefreshUi();
        }

        async Task OpenArticle(NewsItem n)
        {
            SetReader(n.Title, new[] { "Haber yükleniyor..." });
            Go("news_read");
            RefreshUi();
            List<string> paras = null;
            try { if (!string.IsNullOrEmpty(n.Link)) paras = await Task.Run(() => News.FetchArticle(n.Link)); }
            catch { }
            if (paras == null || paras.Count < 2)
                paras = new List<string> { n.Summary.Length > 0 ? n.Summary : "Haberin metni alınamadı." };
            if (readerTitle == n.Title) SetReader(n.Title, paras);
            RefreshUi();
        }

        // ------------------------------------------------------------ yapay zekâ
        bool AiReady()
        {
            if (!S.AiEnabled) { Flash("Yapay zekâ kapalı. Ayarlar > Ses, yapay zekâ ve hesaplar", 4000); return false; }
            if (!ai.HasKey) { Flash("Yapay zekâ anahtarı girilmemiş (Ayarlar)", 4000); return false; }
            return true;
        }

        async Task AiSentence()
        {
            if (!AiReady()) return;
            string words = text.Trim();
            if (words.Length == 0) { Flash("Önce birkaç kelime yazın"); return; }
            string ctx = null;
            if (ai.Cfg.UseChatContext && activeBuf == "wa") ctx = string.Join("\n", readerParas.Skip(Math.Max(0, readerParas.Count - 6)));
            Flash("Düşünüyorum...", 45000);
            try
            {
                List<string> opts;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
                    opts = await Task.Run(() => ai.Sentences(words, ctx, cts.Token));
                Flash("");
                if (opts.Count == 0) { Flash("Öneri gelmedi, tekrar deneyin"); return; }
                SetList("aiOptions", opts.Select(o => new ListItem { Label = o, Data = o }));
                Go("ai_options");
            }
            catch (Exception ex) { Flash("Yapay zekâya ulaşılamadı: " + Short(ex), 6000); }
            RefreshUi();
        }

        async Task Summarize()
        {
            if (!AiReady()) return;
            if (readerParas.Count == 0) return;
            string title = readerTitle;
            Flash("Özetleniyor...", 60000);
            try
            {
                string sum;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
                    sum = await Task.Run(() => ai.Summarize(title + "\n\n" + string.Join("\n", readerParas), cts.Token));
                Flash("");
                if (readerTitle == title && sum.Length > 0)
                {
                    var p = new List<string> { "ÖZET: " + sum, "— Haberin tamamı —" };
                    p.AddRange(readerParas.Where(x => !x.StartsWith("ÖZET: ") && x != "— Haberin tamamı —"));
                    SetReader(title, p);
                }
            }
            catch (Exception ex) { Flash("Özet alınamadı: " + Short(ex), 6000); }
            RefreshUi();
        }

        static string Short(Exception ex)
        {
            while (ex is AggregateException && ex.InnerException != null) ex = ex.InnerException;
            if (ex is OperationCanceledException) return "yanıt çok gecikti (internet yavaş olabilir)";
            if (ex is System.Net.Http.HttpRequestException || ex is System.Net.WebSockets.WebSocketException) return "internete ulaşılamadı (" + Cut(ex.Message) + ")";
            return Friendly(ex.Message);
        }

        static string Cut(string m) => m == null ? "" : m.Length > 90 ? m.Substring(0, 90) + "..." : m;

        /// <summary>OpenAI hata metnini bakıcının anlayacağı söze çevirir, aslını da kısaca ekler.</summary>
        public static string Friendly(string m)
        {
            m = m ?? "";
            string l = m.ToLowerInvariant();
            string why = null;
            if (l.StartsWith("401") || l.Contains("incorrect api key") || l.Contains("invalid_api_key")) why = "anahtar geçersiz ya da silinmiş";
            else if (l.Contains("quota") || l.Contains("billing")) why = "OpenAI hesabında kredi yok ya da harcama sınırı doldu";
            else if (l.StartsWith("429")) why = "çok sık istek, biraz bekleyin";
            else if (l.StartsWith("404") || l.Contains("does not exist") || l.Contains("model_not_found")) why = "model bulunamadı (yapay_zeka.json)";
            else if (l.Contains("gecikti") || l.Contains("gelmedi")) return m;
            return why == null ? Cut(m) : why + " [" + Cut(m) + "]";
        }

        /// <summary>Hata uyarılarını kayit.txt'ye yazar (bakıcı bunu gönderip sorunu anlatabilsin). Mesaj içerikleri yazılmaz.</summary>
        void LogError(string msg)
        {
            try
            {
                string f = P("kayit.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (cur?.Id ?? "") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        void AskKey()
        {
            bool wasTop = TopMost;
            if (cursorHidden) { Cursor.Show(); cursorHidden = false; }
            lastMouseMove = Environment.TickCount;
            using (var dlg = new KeyDialog(ai.HasKey))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        ai.SetKey(dlg.Key);
                        if (ai.HasKey)
                        {
                            S.TtsProvider = "openai"; S.AiEnabled = true;   // anahtar girildiyse doğal ses ve yapay zekâ açılsın
                            S.Save(P("settings.json"));
                            Flash("Anahtar kaydedildi; doğal ses ve yapay zekâ açık");
                        }
                        else Flash("Anahtar silindi");
                        RefreshUi();
                    }
                    catch (Exception ex) { Flash("Anahtar kaydedilemedi: " + Short(ex), 5000); }
                }
            }
            TopMost = wasTop;
        }

        void PrepareVoices()
        {
            if (S.TtsProvider != "openai" || !ai.HasKey) { Flash("Önce OpenAI sesini seçin ve anahtarı girin", 4000); return; }
            var texts = new List<string>();
            foreach (var s in L.Screens.Values)
                foreach (var b in s.AllButtons())
                    if (b.Action == "speak")
                    {
                        string t = b.Speak ?? b.Label.Replace("\n", " ");
                        if (!t.Contains("{")) texts.Add(Capitalize(t.Trim()));
                    }
            texts.AddRange(saved);
            texts.Add("Merhaba, sesim böyle duyuluyor.");
            texts = texts.Distinct().ToList();
            Flash("Sesler hazırlanıyor: 0 / " + texts.Count, 60000);
            voice.Prepare(texts, (i, n) => BeginInvoke(new Action(() => Flash("Sesler hazırlanıyor: " + i + " / " + n, 60000))))
                 .ContinueWith(t => BeginInvoke(new Action(() =>
                     Flash(t.Result.failed == 0 ? "Sesler hazır (" + t.Result.done + ")" : "Hazır: " + t.Result.done + ", olmayan: " + t.Result.failed + " (" + voice.LastError + ")", 8000))));
        }

        // ------------------------------------------------------------ gömülü tarayıcı
        void UpdateWebLifecycle(ScreenModel s)
        {
            string want = s.WebApp;
            if (want == "keep") want = web?.App;
            if (string.IsNullOrEmpty(want)) { DisposeWeb(); return; }
            if (web != null && web.App == want) return;
            DisposeWeb();
            _ = StartWeb(want);
        }

        async Task StartWeb(string app)
        {
            if (WebHost.RuntimeVersion() == null)
            {
                Flash("Bu bilgisayarda Microsoft Edge WebView2 yok. BENIOKU.txt'ye bakın.", 8000);
                Invalidate();
                return;
            }
            if (app == "whatsapp") { waState = "Açılıyor..."; waStarted = Environment.TickCount; waShownOnce = false; }
            var h = new WebHost(this, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GozIletisim", "WebView2"));
            web = h;
            Invalidate();
            bool ok = await h.Start(app, Cfg(app, "url") ?? "about:blank");
            if (web != h) { h.Dispose(); return; }   // bu arada ekrandan çıkıldı
            if (!ok) { web = null; Flash("Sayfa açılamadı: " + h.LastError, 6000); Invalidate(); return; }
            if (pendingUrl != null) { var u = pendingUrl; pendingUrl = null; await h.Navigate(u, 30000); }
            if (app == "whatsapp")
            {
                waStarted = Environment.TickCount;
                string css = Cfg("whatsapp", "css");
                if (!string.IsNullOrEmpty(css)) await h.AddCss(css);
                await WaRefreshChats();
            }
            PlaceWeb();
            Invalidate();
        }

        void DisposeWeb()
        {
            if (web == null) return;
            var w = web; web = null;
            w.Dispose();
            waState = "";
        }

        void PlaceWeb()
        {
            if (web == null || !web.Ready || cur == null) return;
            var cell = cur.AllButtons().FirstOrDefault(b => b.Type == "web");
            bool visible = cell != null && !paused && !alarm.Active;
            web.Place(cell?.Rect ?? RectangleF.Empty, visible);
        }

        /// <summary>İki saniyede bir sayfanın durumuna bakar (WhatsApp girişi, YouTube reklam atlama).</summary>
        void PollWeb()
        {
            if (web == null || !web.Ready || webBusy || Environment.TickCount - lastPoll < 2000) return;
            lastPoll = Environment.TickCount;
            _ = PollWebAsync();
        }

        async Task PollWebAsync()
        {
            webBusy = true;
            try
            {
                if (web.App == "whatsapp")
                {
                    var st = await web.Eval(Cfg("whatsapp", "state")) as string ?? "";
                    string label = st == "ok" ? "Bağlı"
                                 : st == "qr" ? "Telefonda WhatsApp > Bağlı cihazlar > Cihaz bağla ile ekrandaki kodu okutun"
                                 : st == "browser" ? "WhatsApp bu tarayıcıyı desteklemiyor diyor (sayfaya bakın)"
                                 : "Yükleniyor...";
                    // 25 saniyede bağlanmadıysa sayfanın kendisini göster: ne beklediği görülsün
                    if (st != "ok" && st != "qr" && !waShownOnce && cur.Id == "wa_home" && Environment.TickCount - waStarted > 25000)
                    {
                        waShownOnce = true;
                        Go("wa_page");
                        Flash("WhatsApp yüklenmedi, sayfanın kendisi gösteriliyor", 6000);
                    }
                    if (label != waState)
                    {
                        bool becameOk = st == "ok" && waState != "Bağlı";
                        waState = label;
                        if (becameOk && cur.Id == "wa_home") await WaRefreshChats();
                        if (becameOk && cur.Id == "wa_page" && history.Count > 0) Back();   // QR okutuldu: sohbetlere dön
                        if (st == "qr" && cur.Id == "wa_home") Go("wa_page");              // QR gerekiyor: sayfayı göster
                        RefreshUi();
                    }
                }
                else if (web.App == "youtube" && cur.Id == "yt_watch")
                {
                    var auto = webCfg.TryGetValue("youtube", out var y) && y is Dictionary<string, object> yd && yd.Bool("autoSkipAds", true);
                    if (auto)
                    {
                        var p = await web.Eval(Cfg("youtube", "skipPoint"));
                        double x = WebHost.Num(p, "x"), yy = WebHost.Num(p, "y");
                        if (!double.IsNaN(x)) await web.Click(x, yy);
                    }
                }
            }
            catch { }
            finally { webBusy = false; }
        }

        async Task WebWheel(string pointJs, double delta)
        {
            if (web == null || !web.Ready || string.IsNullOrEmpty(pointJs)) return;
            try
            {
                var p = await web.Eval(pointJs);
                double x = WebHost.Num(p, "x"), y = WebHost.Num(p, "y");
                if (double.IsNaN(x)) return;
                await web.Wheel(x, y, delta);
                await Task.Delay(400);
                if (web != null && web.App == "whatsapp") await WaRefreshChats();
            }
            catch { }
        }

        /// <summary>YouTube (Google) giriş sayfasını açar; bakıcı fare ve klavyeyle giriş yapar. Oturum kalıcıdır.</summary>
        void YtLogin()
        {
            string url = Cfg("youtube", "loginUrl") ?? "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F";
            if (web != null && web.Ready && web.App == "youtube") { Go("yt_page"); _ = web.Navigate(url, 30000); }
            else { pendingUrl = url; Go("yt_page"); }
            Flash("Bakıcı fare ve klavyeyle giriş yapsın, bitince Geri", 10000);
        }

        // ------------------------------------------------------------ WhatsApp
        async Task WaRefreshChats()
        {
            if (web == null || !web.Ready || web.App != "whatsapp") return;
            try
            {
                var res = await web.Eval(Cfg("whatsapp", "chats")) as List<object>;
                if (res == null) return;
                var items = new List<ListItem>();
                foreach (var o in res)
                    if (o is Dictionary<string, object> d)
                    {
                        string name = d.Str("name", ""), unread = d.Str("unread", "");
                        items.Add(new ListItem { Label = unread.Length > 0 ? name + "  (" + unread + ")" : name, Data = name });
                    }
                int keepPage = listPage.TryGetValue("waChats", out var pg) ? pg : 0;
                SetList("waChats", items);
                listPage["waChats"] = keepPage;
                RefreshUi();
            }
            catch { }
        }

        async Task WaOpenChat(string label)
        {
            var it = lists.TryGetValue("waChats", out var l) ? l.FirstOrDefault(x => x.Label == label) : null;
            string name = it?.Data as string ?? label;
            if (web == null || !web.Ready) return;
            try
            {
                var p = await web.Eval(Cfg("whatsapp", "chatPoint").Replace("%AD%", WebHost.JsString(name)));
                double x = WebHost.Num(p, "x"), y = WebHost.Num(p, "y");
                if (double.IsNaN(x)) { Flash("Sohbet listede görünmüyor, Yenile'ye bakın"); return; }
                await Task.Delay(250);
                p = await web.Eval(Cfg("whatsapp", "chatPoint").Replace("%AD%", WebHost.JsString(name))); // kaydırmadan sonra yeniden
                x = WebHost.Num(p, "x"); y = WebHost.Num(p, "y");
                await web.Click(x, y);
                bool opened = await WaWaitOpen(name, 3500);
                if (!opened)
                {
                    // yedek: sayfa içinden tıklama
                    await web.Eval(Cfg("whatsapp", "chatClick").Replace("%AD%", WebHost.JsString(name)));
                    opened = await WaWaitOpen(name, 3500);
                }
                if (!opened)
                {
                    string got = await web.Eval(Cfg("whatsapp", "openChat")) as string ?? "";
                    Flash(got.Length == 0 ? "Sohbet açılamadı (sayfada sohbet açılmadı). Sayfayı göster'e bakın." : "Sohbet açılamadı: açık olan \"" + got + "\"", 8000);
                    return;
                }
                waCurrent = name;
                string hdr = await web.Eval(Cfg("whatsapp", "openChat")) as string ?? "";
                waOpenedExact = NameMatch(hdr, name, strict: true);   // açılışta tam eşleştiyse gönderirken de tam eşleşme ara
                SetReader(name, new[] { "Mesajlar okunuyor..." });
                Go("wa_chat");
                RefreshUi();
                await WaLoadMessages();
            }
            catch (Exception ex) { Flash("WhatsApp: " + Short(ex)); }
        }

        static string Norm(string x) => System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace((x ?? "").Replace('\u00A0', ' '), @"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]", ""),
            @"\s+", " ").Trim().ToLower(new System.Globalization.CultureInfo("tr-TR"));

        /// <summary>Sohbetin son 3 mesajının imzası (gönderim öncesi/sonrası karşılaştırmak için).</summary>
        async Task<List<string>> WaTail()
        {
            var tail = new List<string>();
            try
            {
                var res = await web.Eval(Cfg("whatsapp", "messages")) as List<object>;
                if (res != null)
                    foreach (var o in res.Skip(Math.Max(0, res.Count - 3)))
                        if (o is Dictionary<string, object> d) tail.Add(Norm(d.Str("meta", "") + "|" + d.Str("text", "")));
            }
            catch { }
            return tail;
        }

        async Task<bool> WaLastOutgoingIs(string msg, List<string> before)
        {
            var now = await WaTail();
            if (now.SequenceEqual(before)) return false;          // sohbette değişiklik yok
            string want = Norm(msg);
            return now.Any(t => t.EndsWith("|" + want) && !before.Contains(t));
        }

        /// <summary>Başlıkta adı verilen sohbet görünene kadar bekler.</summary>
        async Task<bool> WaWaitOpen(string name, int ms)
        {
            int t0 = Environment.TickCount;
            while (Environment.TickCount - t0 < ms)
            {
                await Task.Delay(300);
                if (web == null || !web.Ready) return false;
                string open = await web.Eval(Cfg("whatsapp", "openChat")) as string ?? "";
                if (NameMatch(open, name)) return true;
            }
            return false;
        }

        /// <summary>Sohbet adları: görünmez yön işaretleri, boşluk ve büyük/küçük harf farkı yok sayılır.</summary>
        static bool NameMatch(string a, string b, bool strict = false)
        {
            string N(string x) => System.Text.RegularExpressions.Regex.Replace(
                (x ?? "").Replace('\u00A0', ' '), @"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]", "")
                .Trim().ToLower(new System.Globalization.CultureInfo("tr-TR"));
            a = N(a); b = N(b);
            if (a.Length == 0 || b.Length == 0 || a == "?") return false;
            return a == b || (!strict && ((b.Length >= 3 && a.Contains(b)) || (a.Length >= 3 && b.Contains(a))));
        }

        async Task WaLoadMessages()
        {
            if (web == null || !web.Ready) return;
            try
            {
                var res = await web.Eval(Cfg("whatsapp", "messages")) as List<object>;
                var paras = new List<string>();
                if (res != null)
                    foreach (var o in res)
                        if (o is Dictionary<string, object> d)
                        {
                            string meta = d.Str("meta", ""), body = d.Str("text", "");
                            bool outgoing = d.Bool("out", false);
                            var m = System.Text.RegularExpressions.Regex.Match(meta, @"^\[(.*?),.*?\]\s*(.*?):\s*$");
                            string when = m.Success ? m.Groups[1].Value : "";
                            string who = outgoing ? "Ben" : (m.Success ? m.Groups[2].Value : waCurrent);
                            paras.Add(who + (when.Length > 0 ? " (" + when + ")" : "") + ": " + body);
                        }
                if (paras.Count == 0) paras.Add("Bu sohbette okunacak yazılı mesaj bulunamadı.");
                SetReader(waCurrent, paras, toEnd: true);
            }
            catch (Exception ex) { Flash("Mesajlar okunamadı: " + Short(ex)); }
            RefreshUi();
        }

        void WaReadAloud()
        {
            // Kişilerin mesajları yerel Windows sesiyle okunur (OpenAI'ye gönderilmez).
            var last = readerParas.Skip(Math.Max(0, readerParas.Count - 5)).ToList();
            if (last.Count == 0) return;
            voice.SayLocal(string.Join("\n", last));
        }

        async Task WaSend()
        {
            string msg = text.Trim();
            if (msg.Length == 0) { Flash("Önce mesajı yazın"); return; }
            if (web == null || !web.Ready) { Flash("WhatsApp açık değil"); return; }
            try
            {
                string open = await web.Eval(Cfg("whatsapp", "openChat")) as string ?? "";
                if (!NameMatch(open, waCurrent, strict: waOpenedExact)) { Flash("Açık sohbet değişmiş. Sohbeti yeniden seçin.", 5000); return; }
                var p = await web.Eval(Cfg("whatsapp", "composePoint"));
                double x = WebHost.Num(p, "x"), y = WebHost.Num(p, "y");
                if (double.IsNaN(x)) { Flash("Mesaj kutusu bulunamadı"); return; }
                await web.Click(x, y);
                await Task.Delay(150);
                await web.InsertText(Capitalize(msg));
                await Task.Delay(200);
                var before = await WaTail();
                await web.PressEnter();
                // Gönderildi mi? Sohbetin sonunda bu mesaj görünüyorsa evet. Mesaj kutusu boşaldıysa da büyük olasılıkla evet.
                string sent = Capitalize(msg);
                int state = 0;   // 1 gönderildi, -1 kutuda duruyor (gitmedi), 0 belirsiz
                for (int i = 0; i < 12 && state == 0; i++)
                {
                    await Task.Delay(300);
                    if (await WaLastOutgoingIs(sent, before)) { state = 1; break; }
                    string left = await web.Eval(Cfg("whatsapp", "composeText")) as string;
                    string l = Norm(left);
                    if (i >= 4 && left != null && l.Length == 0) state = 1;
                    else if (i >= 9 && l.Length > 0 && Norm(sent).StartsWith(l.Length > 20 ? l.Substring(0, 20) : l)) state = -1;
                }
                if (state == -1) { Flash("Mesaj gönderilemedi, tekrar deneyin", 5000); return; }
                pred.Learn(msg);
                text = "";
                Flash(state == 1 ? "Gönderildi: " + sent : "Gönderildi mi emin değilim, mesajlara bakın", 5000);
                if (cur.Id == "wa_compose") Back();
                await WaLoadMessages();
            }
            catch (Exception ex) { Flash("Gönderilemedi: " + Short(ex), 5000); }
            RefreshUi();
        }

        // ------------------------------------------------------------ YouTube
        async Task YtSearch()
        {
            string q = text.Trim();
            if (q.Length == 0) { Flash("Önce ne aramak istediğinizi yazın"); return; }
            if (web == null || !web.Ready) { Flash("YouTube açılıyor, birazdan tekrar deneyin"); return; }
            pred.Learn(q);
            Flash("Aranıyor: " + q, 20000);
            try
            {
                await web.Navigate(Cfg("youtube", "searchUrl").Replace("%Q%", Uri.EscapeDataString(q)), 20000);
                List<object> res = null;
                for (int i = 0; i < 20 && (res == null || res.Count == 0); i++)
                {
                    await Task.Delay(500);
                    res = await web.Eval(Cfg("youtube", "results")) as List<object>;
                }
                Flash("");
                if (res == null || res.Count == 0)
                {
                    if (web.Url.Contains("consent")) { Flash("YouTube onay sayfası açık: bakıcı fareyle seçim yapsın", 8000); Go("yt_page"); }
                    else Flash("Sonuç bulunamadı");
                    RefreshUi();
                    return;
                }
                SetList("ytResults", res.OfType<Dictionary<string, object>>().Select(d => new ListItem { Label = d.Str("title", ""), Data = d.Str("id", "") }));
                if (cur.Id == "yt_search") Go("yt_results");
            }
            catch (Exception ex) { Flash("YouTube: " + Short(ex)); }
            RefreshUi();
        }

        async Task YtWatch(string id)
        {
            if (web == null || !web.Ready || string.IsNullOrEmpty(id)) return;
            Go("yt_watch");
            RefreshUi();
            try
            {
                await web.Navigate(Cfg("youtube", "watchUrl").Replace("%ID%", Uri.EscapeDataString(id)), 20000);
                await web.AddCss(Cfg("youtube", "watchCss") ?? "");
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(500);
                    if (await YtCommand("cmdQuality") != "yok") break;
                }
                await YtCommand("cmdPlay");
            }
            catch (Exception ex) { Flash("Video açılamadı: " + Short(ex)); }
        }

        async Task<string> YtCommand(string cmdKey)
        {
            if (web == null || !web.Ready || web.App != "youtube") return "yok";
            string cmd = Cfg("youtube", cmdKey ?? "");
            if (string.IsNullOrEmpty(cmd)) return "yok";
            try { return await web.Eval(Cfg("youtube", "player").Replace("%CMD%", cmd)) as string ?? "yok"; }
            catch { return "yok"; }
        }
    }
}
