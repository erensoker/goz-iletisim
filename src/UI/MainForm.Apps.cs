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
        class ListItem { public string Label; public object Data; public string Thumb; }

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

        // gömülü tarayıcı. web: bu ekranın kullandığı sayfa. WhatsApp sayfası (waHost) ekrandan çıkınca kapatılmaz,
        // arkada açık bekler: her girişte WhatsApp Web'in baştan yüklenmesi (10-20 sn) mesajları çok geç getiriyordu.
        WebHost web;
        Task<WebHost> waTask;
        string webPending;      // yüklenmekte olan sayfa (aynı sayfa iki kez açılmasın)
        bool webBusy; long lastPoll;
        string waCurrent = "";
        bool waOpenedExact;
        string waState = "";
        string pendingUrl;      // tarayıcı açılınca gidilecek adres (YouTube girişi)
        long waStarted;         // WhatsApp sayfasının açıldığı an
        bool waShownOnce;       // takılınca sayfa bir kez kendiliğinden gösterildi mi

        // ------------------------------------------------------------ yükleme
        void LoadApps()
        {
            // bu dosyalardan biri bozuksa program yine açılsın: varsayılanla devam, bakıcıya haber ver
            try { keypads = KeypadLayouts.Load(P("klavye.json")); }
            catch (Exception ex) { keypads = KeypadLayouts.Load(P("__yok__.json")); Flash("klavye.json okunamadı, hazır klavye kullanılıyor: " + Cut(ex.Message), 8000); }
            if (!keypads.Layouts.ContainsKey(S.KeyboardLayout ?? "")) S.KeyboardLayout = keypads.Names[0];
            AiConfig cfg;
            try { cfg = AiConfig.Load(P("yapay_zeka.json")); }
            catch (Exception ex) { cfg = new AiConfig(); Flash("yapay_zeka.json okunamadı, varsayılan ayarlar kullanılıyor: " + Cut(ex.Message), 8000); }
            if (ai == null) ai = new OpenAiClient(cfg, P("yapay_zeka_anahtar.dat"));
            else ai.Cfg = cfg;
            ImportBundledKey();
            try { newsSources = News.LoadSources(P("haberler.json")); } catch (Exception ex) { Flash("haberler.json okunamadı: " + ex.Message); }
            try { webCfg = File.Exists(P("webapps.json")) ? (Dictionary<string, object>)Json.Parse(File.ReadAllText(P("webapps.json"))) : new Dictionary<string, object>(); }
            catch (Exception ex) { webCfg = new Dictionary<string, object>(); Flash("webapps.json okunamadı: " + ex.Message); }
            LoadActivities();
            LoadNotes();
            LoadPlaylists();
        }

        /// <summary>
        /// Kurulumla gelen openai_anahtar.txt varsa anahtarı bu bilgisayarda şifreli saklar, düz dosyayı siler
        /// ve OpenAI sesini ile yapay zekâyı açar. Böylece her kurulumda elle girmek gerekmez.
        /// </summary>
        void ImportBundledKey()
        {
            string f = P("openai_anahtar.txt");
            if (!File.Exists(f)) f = P("openai_anahtar.txt.txt");   // Not Defteri çift uzantı ekler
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
                case "kari": return Reciter()?.Name ?? "";
                case "medya": return mediaTitle;
                case "ytliste": return ytOpenList?.Name ?? "";
                case "ytvideo": return ytPending == null ? "" : "\"" + Cut(ytPending.Title) + "\" hangi listeye eklensin?";
                case "nottarih": return noteOpen == null ? "" : noteOpen.Date.ToString("d MMMM yyyy dddd, HH:mm", Tr);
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
            // listeye ekledikten sonra videoya dönülünce kaldığı yerden devam etsin
            if (prev != null && (prev.Id == "yt_addto" || prev.Id == "yt_newlist") && s.Id == "yt_watch") _ = YtCommand("cmdPlay");
            // not yazarken ekrandan çıkılırsa yazılan kaybolmasın
            if (prev != null && prev.Id == "note_edit" && s.Id != "note_edit") AutoSaveNote();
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
                case "activities":
                    if (!lists.ContainsKey("channels")) SetList("channels", channels.Select(c => new ListItem { Label = c.Name, Data = c }));
                    break;
                case "quran":
                    if (!lists.ContainsKey("surahs"))
                        SetList("surahs", surahs.Select((n, i) => new ListItem { Label = (i + 1) + ". " + n, Data = i + 1 }));
                    break;
                case "notes_home":
                    ShowNotesList();
                    break;
                case "note_view":
                    ShowNoteReader();
                    break;
                case "yt_home":
                    if (web != null && web.Ready && web.App == "youtube" && YtHomeStale()) _ = YtLoadHome(false);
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
                b.Thumb = b.Enabled ? l[i].Thumb : null;
            }
            else if (b.Action == "page" && b.Target != null)
            {
                lists.TryGetValue(b.Target, out var l);
                int size = Math.Max(1, cur.AllButtons().Count(x => x.Type == "item" && x.List == b.Target));
                listPage.TryGetValue(b.Target, out int pg);
                int pages = l == null ? 1 : Math.Max(1, (l.Count + size - 1) / size);
                b.Enabled = b.Delta < 0 ? pg > 0 : pg < pages - 1;
            }
            else RefreshAppCell(b);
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
                        if (b.Delta > 0) YtMaybeLoadMore(b.Target);
                    }
                    break;
                case "item": var it = ItemOf(b); if (it != null) OnItem(b.List, it); break;
                case "scroll": readerScroll += (float)(b.Delta * Math.Max(100, readerViewH)); ClampReader(); break;
                case "readAloud":
                    // notun başlığı tarih: okunmasın
                    voice.SayMany((cur.Id == "note_view" ? new List<string>() : new List<string> { readerTitle }).Concat(readerParas
                        .Where(p => p != FullMark && p != "Haber yükleniyor...")
                        .Select(p => p.StartsWith(SummaryMark) ? "Özet. " + p.Substring(SummaryMark.Length) : p)).ToList());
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
                case "waOlder": _ = WaOlder(); break;
                case "waScroll": _ = WebWheel(Cfg("whatsapp", "listPoint"), b.Delta); break;
                case "waSend": _ = WaSend(); break;
                case "ytSearch": _ = YtSearch(); break;
                case "yt": _ = YtCommand(b.Target); break;
                case "ytLogin": YtLogin(); break;
                case "ytHome": _ = YtLoadHome(true); break;
                case "ytNext": _ = YtNext(); break;
                case "ytAddTo": _ = YtAddTo(); break;
                case "ytLists": YtShowLists(); break;
                case "ytListCreate": YtListCreate(); break;
                case "ytPlayAll": YtPlayFrom(0); break;
                case "ytListDelete": YtListDelete(); break;
                case "noteNew": NoteNew(); break;
                case "noteSave": NoteSave(); break;
                case "noteEdit": NoteEdit(); break;
                case "noteDelete": NoteDelete(); break;
                case "quranReciter": QuranNextReciter(); break;
                case "quranPlay": if (int.TryParse(b.Target, out int sn)) QuranPlay(sn); break;
                case "media": _ = MediaCmd(b.Target); break;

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
                case "ytResults":
                case "ytHome": ytQueue = null; _ = YtWatch((YtVideo)it.Data); break;
                case "ytListVideos": YtPlayFrom(lists[list].IndexOf(it)); break;
                case "ytLists": _ = YtOpenList((YtList)it.Data); break;
                case "ytAddTo": YtAddToList((YtList)it.Data); break;
                case "notes": NoteOpen((Note)it.Data); break;
                case "channels": ChannelPlay((Channel)it.Data); break;
                case "surahs": QuranPlay((int)it.Data); break;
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
            if (paused || alarm.Active || locked) { readerZoneMs = 0; return; }
            var rd = cur.AllButtons().FirstOrDefault(x => x.Type == "reader");
            if (rd == null || !pt.HasValue || !rd.Rect.Contains(pt.Value)) { readerZoneMs = 0; readerZone = 0; return; }
            var r = rd.Rect; float y = pt.Value.Y;
            // WhatsApp sohbetinde üstteki kişi şeridine bakmak kaydırmasın: bölge şeridin altından başlar
            if (cur.Id == "wa_chat" && chatHeaderH > 0) { r.Y += chatHeaderH; r.Height -= chatHeaderH; }
            int zone = y < r.Top ? 0 : y > r.Bottom - r.Height * 0.18f ? 1 : y < r.Top + r.Height * 0.12f ? -1 : 0;
            if (zone != readerZone) { readerZone = zone; readerZoneMs = 0; }
            if (zone == 0) return;
            readerZoneMs += dt;
            if (readerZoneMs < 500) return;
            // WhatsApp sohbetinde en üstteyken yukarı bakmaya devam edince daha eski mesajlar yüklensin
            if (cur.Id == "wa_chat" && zone == -1 && readerScroll <= 1 && readerZoneMs > 1500 && !waLoadingOlder
                && Uptime.Ms - waOlderTick > 4000) _ = WaOlder();
            float speed = readerZoneMs > 2500 ? 170f : 85f;  // px/sn, uzun bakınca hızlanır
            float old = readerScroll;
            readerScroll += zone * speed * (float)dt / 1000f;
            ClampReader();
            if (Math.Abs(old - readerScroll) > 0.1f) InvalidateRect(rd.Rect);
        }

        static readonly StringFormat Typo = (StringFormat)StringFormat.GenericTypographic.Clone();
        static readonly StringFormat ReaderFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near };
        // okuyucu ölçüleri: uzun haberi her karede yeniden ölçmek zayıf bilgisayarda bakış halkasını takıltıyordu
        string readerMeasureKey; float readerTh, readerBh, readerSh;

        void DrawReader(Graphics g, Btn c)
        {
            if (cur != null && cur.Id == "wa_chat" && (waMsgs.Count > 0 || readerParas.Count > 0)) { DrawChat(g, c); return; }
            var r = c.Rect;
            using (var path = Rounded(r, 14))
            using (var b = new SolidBrush(Color.FromArgb(246, 244, 236))) g.FillPath(b, path);
            var inner = new RectangleF(r.X + 28, r.Y + 18, r.Width - 64, r.Height - 36);
            readerViewH = inner.Height;
            int titlePx = (int)(38 * S.FontScale), bodyPx = (int)(32 * S.FontScale), labelPx = Math.Max(14, (int)(22 * S.FontScale));
            // yapay zekâ özeti varsa metnin üstünde ayrı, renkli bir kutuda gösterilir
            string sum = readerParas.Count > 0 && readerParas[0].StartsWith(SummaryMark) ? readerParas[0].Substring(SummaryMark.Length) : null;
            string body = string.Join("\n\n", sum == null ? readerParas : readerParas.Skip(1).Where(p => p != FullMark));
            var tf = ReaderFmt;
            const float sumPad = 20;
            string mk = readerTitle + "\u0001" + body.Length + "\u0001" + body.GetHashCode() + "\u0001" + (sum ?? "").GetHashCode()
                        + "\u0001" + (int)inner.Width + "\u0001" + bodyPx;
            if (mk != readerMeasureKey)
            {
                readerMeasureKey = mk;
                readerTh = readerTitle.Length > 0 ? g.MeasureString(readerTitle, F(titlePx), (int)inner.Width, tf).Height + 16 : 0;
                readerBh = body.Length > 0 ? g.MeasureString(body, Fr(bodyPx), (int)inner.Width, tf).Height : 0;
                readerSh = sum != null ? g.MeasureString(sum, Fr(bodyPx), (int)(inner.Width - 2 * sumPad), tf).Height + labelPx + 3 * sumPad : 0;
            }
            float th = readerTh, bh = readerBh, sh = readerSh;
            readerContentH = th + sh + (sh > 0 ? 24 : 0) + bh + 20;
            if (readerToEnd) { readerScroll = float.MaxValue; readerToEnd = false; }
            ClampReader();

            var clip = g.Clip;
            g.SetClip(inner);
            float y = inner.Y - readerScroll;
            if (th > 0)
                using (var br = new SolidBrush(Color.FromArgb(20, 60, 110)))
                    g.DrawString(readerTitle, F(titlePx), br, new RectangleF(inner.X, y, inner.Width, th + 2000), tf);
            y += th;
            if (sh > 0)
            {
                var box = new RectangleF(inner.X, y, inner.Width, sh);
                using (var p = Rounded(box, 14))
                {
                    using (var b = new SolidBrush(Color.FromArgb(255, 241, 196))) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(230, 180, 60), 2)) g.DrawPath(pen, p);
                }
                using (var b = new SolidBrush(Color.FromArgb(150, 95, 0)))
                    g.DrawString("ÖZET", F(labelPx), b, box.X + sumPad, box.Y + sumPad * 0.7f);
                using (var b = new SolidBrush(Color.FromArgb(40, 30, 10)))
                    g.DrawString(sum, Fr(bodyPx), b, new RectangleF(box.X + sumPad, box.Y + sumPad * 1.4f + labelPx, box.Width - 2 * sumPad, sh), tf);
                y += sh + 24;
            }
            using (var br = new SolidBrush(Color.FromArgb(25, 25, 25)))
                g.DrawString(body, Fr(bodyPx), br, new RectangleF(inner.X, y, inner.Width, bh + 2000), tf);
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

        NewsItem readerNews;        // okuyucudaki haber (özet için RSS açıklaması da kullanılır)
        Task articleTask;           // haber metni hâlâ iniyorsa özet onu bekler
        const string SummaryMark = "ÖZET: ", FullMark = "— Haberin tamamı —";

        Task OpenArticle(NewsItem n)
        {
            var t = OpenArticleCore(n);
            articleTask = t;
            return t;
        }

        async Task OpenArticleCore(NewsItem n)
        {
            readerNews = n;
            SetReader(n.Title, new[] { "Haber yükleniyor..." });
            Go("news_read");
            RefreshUi();
            List<string> paras = null;
            try { if (!string.IsNullOrEmpty(n.Link)) paras = await Task.Run(() => News.FetchArticle(n.Link)); }
            catch (Exception ex) { LogError("Haber metni alınamadı: " + Short(ex)); }
            int got = paras?.Sum(p => p.Length) ?? 0;
            if (paras == null || paras.Count == 0 || got < (n.Summary ?? "").Length)
                paras = new List<string> { (n.Summary ?? "").Length > 0 ? n.Summary : "Haberin metni alınamadı." };
            if (readerNews == n) SetReader(n.Title, paras);
            RefreshUi();
        }

        // ------------------------------------------------------------ yapay zekâ
        bool AiReady()
        {
            if (!S.AiEnabled) { Flash("Yapay zekâ kapalı. Ayarlar > Ses, yapay zekâ ve hesaplar", 4000); return false; }
            if (!ai.HasKey) { Flash("Yapay zekâ anahtarı girilmemiş (Ayarlar)", 4000); return false; }
            return true;
        }

        bool aiThinking;

        async Task AiSentence()
        {
            if (!AiReady()) return;
            // bakış düğmede kalınca tekrar tekrar tetiklenip aynı anda birkaç istek gitmesin
            if (aiThinking) { Flash("Düşünüyorum, bekleyin...", 4000); return; }
            string words = text.Trim();
            if (words.Length == 0) { Flash("Önce birkaç kelime yazın"); return; }
            string ctx = null;
            if (ai.Cfg.UseChatContext && activeBuf == "wa") ctx = string.Join("\n", readerParas.Skip(Math.Max(0, readerParas.Count - 6)));
            string from = cur.Id, buf = activeBuf;
            aiThinking = true;
            Flash("Düşünüyorum...", 45000);
            try
            {
                List<string> opts;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
                    opts = await Task.Run(() => ai.Sentences(words, ctx, cts.Token));
                Flash("");
                if (opts.Count == 0) { Flash("Öneri gelmedi, tekrar deneyin"); return; }
                // beklerken başka ekrana geçtiyse (ya da alarm/dinlenme açıldıysa) onu oradan koparıp götürme
                if (cur.Id != from || activeBuf != buf || paused || alarm.Active) { Flash("Yapay zekâ önerileri geldi; yazı ekranına dönüp tekrar isteyin", 5000); return; }
                SetList("aiOptions", opts.Select(o => new ListItem { Label = o, Data = o }));
                Go("ai_options");
            }
            catch (Exception ex) { Flash("Yapay zekâya ulaşılamadı: " + Short(ex), 6000); }
            finally { aiThinking = false; }
            RefreshUi();
        }

        bool summarizing;

        async Task Summarize()
        {
            if (!AiReady()) return;
            if (summarizing) { Flash("Özet hazırlanıyor, bekleyin...", 4000); return; }
            summarizing = true;
            try
            {
                var news = readerNews;
                Flash("Özetleniyor...", 60000);
                // haber metni daha inmediyse önce onu bekle (yoksa "Haber yükleniyor..." yazısı özetlenirdi)
                var at = articleTask;
                if (at != null && !at.IsCompleted) await Task.WhenAny(at, Task.Delay(20000));
                if (readerNews != news) { Flash(""); return; }

                string title = readerTitle;
                var body = readerParas.Where(x => !x.StartsWith(SummaryMark) && x != FullMark && x != "Haber yükleniyor...").ToList();
                string text = string.Join("\n", body);
                // metin kısa ya da alınamadıysa RSS açıklamasını da ekle
                string rss = news?.Summary ?? "";
                if (rss.Length > 0 && !text.Contains(rss) && text.Length < 1500) text = rss + "\n" + text;
                text = text.Replace("Haberin metni alınamadı.", "").Trim();
                if (text.Length < 60) { Flash("Bu haberin metni alınamadı, özetlenecek yazı yok. Başlık okunabilir.", 6000); return; }

                string sum;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
                    sum = await Task.Run(() => ai.Summarize(title + "\n\n" + text, cts.Token));
                Flash("");
                if (readerNews == news && readerTitle == title)
                {
                    var p = new List<string> { SummaryMark + sum, FullMark };
                    p.AddRange(body);
                    SetReader(title, p);
                    Flash("Özet hazır (en üstte)", 3000);
                }
            }
            catch (Exception ex) { Flash("Özet alınamadı: " + Short(ex), 8000); }
            finally { summarizing = false; RefreshUi(); }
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
                // tırnak içinde sohbet / liste / kişi adı olabilir: dosya destek için başkasına gönderiliyor, adlar yazılmasın
                msg = System.Text.RegularExpressions.Regex.Replace(msg ?? "", "\"[^\"]*\"", "\"...\"");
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
            lastMouseMove = Uptime.Ms;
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
        static string WebProfileDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GozIletisim", "WebView2");

        void UpdateWebLifecycle(ScreenModel s)
        {
            string want = s.WebApp;
            if (want == "keep") want = web?.App ?? webPending;
            if (string.IsNullOrEmpty(want)) { webPending = null; ReleaseWeb(); return; }
            if (web != null && web.App == want) return;
            if (webPending == want) return;
            ReleaseWeb();
            webPending = want;
            _ = StartWeb(want);
        }

        WebHost WaHostNow => waTask != null && waTask.IsCompleted && waTask.Status == TaskStatus.RanToCompletion && waTask.Result != null && waTask.Result.Ready ? waTask.Result : null;

        /// <summary>WhatsApp sayfası: bir kez açılır, sonra hep arkada hazır bekler.</summary>
        Task<WebHost> WaHost()
        {
            if (waTask == null || (waTask.IsCompleted && WaHostNow == null)) waTask = CreateHost("whatsapp");
            return waTask;
        }

        /// <summary>Program açıldıktan biraz sonra WhatsApp'ı arkada hazırla (daha önce bağlandıysa): ilk girişte de beklemesin.</summary>
        public async void PreloadWhatsApp()
        {
            try
            {
                await Task.Delay(8000);
                if (IsDisposed || waTask != null || WebHost.RuntimeVersion() == null || !Directory.Exists(WebProfileDir)) return;
                await WaHost();
            }
            catch { }
        }

        async Task<WebHost> CreateHost(string app)
        {
            if (WebHost.RuntimeVersion() == null)
            {
                Flash("Bu bilgisayarda Microsoft Edge WebView2 yok. BENIOKU.txt'ye bakın.", 8000);
                Invalidate();
                return null;
            }
            if (app == "whatsapp") { waState = "Açılıyor..."; waStarted = Uptime.Ms; waShownOnce = false; }
            var h = new WebHost(this, WebProfileDir);
            h.Failed += OnWebFailed;
            string url = app == "media" ? "https://goz.local/oynatici.html" : Cfg(app, "url") ?? "about:blank";
            bool ok = await h.Start(app, url);
            if (!ok) { Flash("Sayfa açılamadı: " + h.LastError, 6000); Invalidate(); return null; }
            if (app == "youtube" && pendingUrl != null) { var u = pendingUrl; pendingUrl = null; await h.Navigate(u, 30000); }
            if (app == "whatsapp")
            {
                waStarted = Uptime.Ms;
                string css = Cfg("whatsapp", "css");
                if (!string.IsNullOrEmpty(css)) await h.AddCss(css);
            }
            return h;
        }

        long lastWebRestart = -60000;

        /// <summary>Tarayıcı süreci çöktü (bellek doldu, WebView2 güncellendi...). Eskiden program yeniden başlatılana kadar
        /// WhatsApp / YouTube ölü kalıyordu: çöken sayfayı bırak, bu ekranda gerekiyorsa yeniden aç.</summary>
        async void OnWebFailed(WebHost h, string why)
        {
            try
            {
                LogError("Gömülü tarayıcı çöktü, yeniden açılıyor: " + h.App + " " + why);
                bool shown = web == h;
                if (shown) web = null;
                if (waTask != null && waTask.IsCompleted && waTask.Status == TaskStatus.RanToCompletion && waTask.Result == h) { waTask = null; waState = ""; }
                h.Dispose();
                Invalidate();
                // durmadan çöküyorsa art arda açıp bilgisayarı yorma
                await Task.Delay(Uptime.Ms - lastWebRestart < 60000 ? 30000 : 1500);
                lastWebRestart = Uptime.Ms;
                if (IsDisposed || web != null || cur == null) return;
                if (cur.Id == "media_watch" && mediaReq == null) mediaReq = mediaLast;
                UpdateWebLifecycle(cur);
            }
            catch (Exception ex) { LogError("Tarayıcı yeniden açılamadı: " + Short(ex)); }
        }

        async Task StartWeb(string app)
        {
            Invalidate();
            var h = app == "whatsapp" ? await WaHost() : await CreateHost(app);
            if (h == null) { if (webPending == app) webPending = null; Invalidate(); return; }
            if (webPending != app || IsDisposed)
            {
                // bu arada ekrandan çıkıldı: WhatsApp arkada kalır, diğerleri kapanır
                if (h != WaHostNow) h.Dispose(); else h.Place(RectangleF.Empty, false);
                return;
            }
            webPending = null;
            web = h;
            PlaceWeb();
            Invalidate();
            if (app == "whatsapp") await WaRefreshChats();
            else if (app == "media") await MediaStartPending();
            else if (app == "youtube") await YtOnReady();
            Invalidate();
        }

        /// <summary>Bu ekranın sayfasını bırakır: WhatsApp gizlenip arkada açık kalır, diğerleri kapatılır.</summary>
        void ReleaseWeb()
        {
            if (web == null) return;
            var w = web; web = null;
            if (w == WaHostNow) { w.Place(RectangleF.Empty, false); return; }
            w.Dispose();   // TV / radyo / video da susar
        }

        void DisposeWeb()
        {
            var w = web; web = null;
            if (w != null && w != WaHostNow) w.Dispose();
            var wa = WaHostNow; waTask = null;
            wa?.Dispose();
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
            // açık sohbette yeni mesajlar çabuk görünsün: saniyede bir bak; diğer sayfalarda iki saniyede bir
            int every = cur != null && cur.Id == "wa_chat" ? 1000 : 2000;
            if (web == null || !web.Ready || webBusy || Uptime.Ms - lastPoll < every) return;
            lastPoll = Uptime.Ms;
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
                    if (st != "ok" && st != "qr" && !waShownOnce && cur.Id == "wa_home" && Uptime.Ms - waStarted > 25000)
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
                    // açık sohbette yeni mesajlar ve sohbet listesindeki okunmamış sayıları kendiliğinden güncellensin
                    if (st == "ok" && web != null && cur.Id == "wa_chat" && waCurrent.Length > 0) await WaAutoRefresh();
                    else if (st == "ok" && web != null && cur.Id == "wa_home" && Uptime.Ms - waLastAuto > 8000)
                    {
                        waLastAuto = Uptime.Ms;
                        await WaRefreshChats();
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
                    string still = Cfg("youtube", "stillWatching");
                    if (!string.IsNullOrEmpty(still) && web != null && await web.Eval(still) as string == "ok")
                        LogError("YouTube 'izlemeye devam' sorusu kendiliğinden yanıtlandı");
                    await YtQueuePoll();
                }
                else if (web.App == "media") await MediaPoll();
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
                if (lists.TryGetValue("waChats", out var old) && old.Select(x => x.Label).SequenceEqual(items.Select(x => x.Label))) return;   // değişmedi
                int keepPage = listPage.TryGetValue("waChats", out var pg) ? pg : 0;
                SetList("waChats", items);
                // liste kısaldıysa (sohbet arşivlendi vb.) boş bir sayfada kalmasın
                int size = Math.Max(1, L.Screens.TryGetValue("wa_home", out var wh) ? wh.AllButtons().Count(x => x.Type == "item" && x.List == "waChats") : 1);
                listPage["waChats"] = Math.Min(keepPage, Math.Max(0, (items.Count - 1) / size));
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
                await Task.Delay(120);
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
                waMsgs = new List<ChatMsg>(); waSig = ""; chatLayoutKey = null;   // önceki sohbetin balonları görünmesin
                waLimit = WaLimitStart;
                SetReader(name, new[] { "Mesajlar okunuyor..." });
                Go("wa_chat");
                RefreshUi();
                // Sohbet yeni açılınca mesajlar sayfaya birkaç yüz milisaniyede gelir: boş bulup 5 sn beklemek yerine sık bak
                for (int i = 0; i < 15 && web != null && cur.Id == "wa_chat"; i++)
                {
                    var first = await WaFetchMessages();
                    if (first.Count > 0)
                    {
                        await Task.Delay(150);   // kalanı da gelsin
                        break;
                    }
                    await Task.Delay(200);
                }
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
                var res = await web.Eval(WaMessagesJs()) as List<object>;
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
            long t0 = Uptime.Ms;
            while (Uptime.Ms - t0 < ms)
            {
                await Task.Delay(150);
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

        /// <summary>Açık sohbetteki bir mesaj (balon olarak çizilir).</summary>
        class ChatMsg { public string Who, Time, Day, Text; public bool Out; }
        List<ChatMsg> waMsgs = new List<ChatMsg>();
        string waSig = "";          // son okunan mesajların imzası (değişti mi?)
        long waLastAuto;            // açık sohbetin kendiliğinden yenilendiği an

        const int WaLimitStart = 30;
        int waLimit = WaLimitStart;   // ekranda gösterilen en çok mesaj sayısı (Eski mesajlar ile artar)
        string WaMessagesJs() => (Cfg("whatsapp", "messages") ?? "").Replace("%N%", waLimit.ToString());

        async Task<List<ChatMsg>> WaFetchMessages()
        {
            var list = new List<ChatMsg>();
            if (web == null) return list;
            var res = await web.Eval(WaMessagesJs()) as List<object>;
            if (res == null) return list;
            foreach (var o in res)
                if (o is Dictionary<string, object> d)
                {
                    string meta = d.Str("meta", ""), body = d.Str("text", "");
                    bool outgoing = d.Bool("out", false);
                    // biçim: "[14:32, 15.12.2026] Ali Veli: "
                    var m = System.Text.RegularExpressions.Regex.Match(meta, @"^\[(.*?),\s*(.*?)\]\s*(.*?):\s*$");
                    list.Add(new ChatMsg
                    {
                        Time = m.Success ? m.Groups[1].Value.Trim() : "",
                        Day = m.Success ? m.Groups[2].Value.Trim() : "",
                        Who = outgoing ? "Ben" : (m.Success && m.Groups[3].Value.Trim().Length > 0 ? m.Groups[3].Value.Trim() : waCurrent),
                        Text = EmojiText(body),
                        Out = outgoing
                    });
                }
            return list;
        }

        // Ekran yazı motoru (GDI+) renkli emojiyi çizemez, kutu çıkar; Windows sesi de okumaz. Sık olanları söze çevir.
        static readonly Dictionary<string, string> Emojis = new Dictionary<string, string>
        {
            {"👍","(beğendi)"},{"❤","(kalp)"},{"♥","(kalp)"},{"😍","(kalp gözlü)"},{"🥰","(sevgiyle)"},{"😘","(öpücük)"},{"😂","(gülüyor)"},
            {"🤣","(gülüyor)"},{"😊","(gülümsüyor)"},{"🙂","(gülümsüyor)"},{"😀","(gülümsüyor)"},{"😁","(gülümsüyor)"},{"🙏","(rica / dua)"},
            {"😢","(üzgün)"},{"😭","(ağlıyor)"},{"😔","(üzgün)"},{"🌹","(gül)"},{"💐","(çiçek)"},{"👏","(alkış)"},{"🤗","(sarılıyor)"},
            {"😮","(şaşırdı)"},{"😱","(şaşırdı)"},{"👋","(selam)"},{"🎂","(pasta)"},{"🎉","(kutlama)"},{"💪","(güçlü ol)"},{"😡","(kızgın)"},{"👌","(tamam)"},
        };

        static string EmojiText(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            var sb = new System.Text.StringBuilder();
            int i = 0;
            while (i < s.Length)
            {
                char ch = s[i];
                bool sur = char.IsHighSurrogate(ch) && i + 1 < s.Length;
                string e = sur ? s.Substring(i, 2) : ch.ToString();
                if (Emojis.TryGetValue(e, out var w)) { sb.Append(' ').Append(w).Append(' '); }
                else if (sur || (ch >= '☀' && ch <= '➿')) { /* çizilemeyen sembol: at */ }
                else if (ch == '️' || ch == '‍' || (ch >= '​' && ch <= '‏')) { /* görünmez birleştirici */ }
                else sb.Append(ch);
                i += sur ? 2 : 1;
            }
            string r = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"[ \t]+", " ").Trim();
            r = System.Text.RegularExpressions.Regex.Replace(r, @"(\((?:[^()]*)\))(\s*\1)+", "$1");   // "(gülüyor) (gülüyor) (gülüyor)" → bir kez
            return r.Length > 0 ? r : "(emoji)";
        }

        void ApplyMessages(List<ChatMsg> msgs, bool toEnd)
        {
            waMsgs = msgs;
            waSig = string.Join("\u0001", msgs.Select(x => x.Time + "|" + x.Who + "|" + x.Text));
            chatLayoutKey = null;
            // okuyucu metni de dursun: "Cümle yap" bağlamı ve eski çizim için
            var paras = msgs.Select(x => x.Who + (x.Time.Length > 0 ? " (" + x.Time + ")" : "") + ": " + x.Text).ToList();
            if (paras.Count == 0) paras.Add("Bu sohbette okunacak yazılı mesaj bulunamadı.");
            float keep = readerScroll;
            SetReader(waCurrent, paras, toEnd);
            if (!toEnd) readerScroll = keep;
        }

        async Task WaLoadMessages()
        {
            if (web == null || !web.Ready) return;
            try
            {
                ApplyMessages(await WaFetchMessages(), toEnd: true);
                waLastAuto = Uptime.Ms;
            }
            catch (Exception ex) { Flash("Mesajlar okunamadı: " + Short(ex)); }
            RefreshUi();
        }

        /// <summary>Açık sohbette yeni mesaj geldiyse ekranı günceller (2 sn'de bir, PollWeb'den).</summary>
        async Task WaAutoRefresh()
        {
            if (Uptime.Ms - waLastAuto < 2000 || waLoadingOlder) return;
            waLastAuto = Uptime.Ms;
            string open = await web.Eval(Cfg("whatsapp", "openChat")) as string ?? "";
            if (!NameMatch(open, waCurrent)) return;            // başka sohbet açılmış: dokunma
            var msgs = await WaFetchMessages();
            if (msgs.Count == 0) return;
            string sig = string.Join("\u0001", msgs.Select(x => x.Time + "|" + x.Who + "|" + x.Text));
            if (sig == waSig || web == null || cur.Id != "wa_chat") return;
            bool atEnd = readerScroll >= readerContentH - readerViewH - 4;
            // ekranda son 30 mesaj durur, sayı sabit kalabilir: son gelen mesaj değişti mi diye bak
            string Key(ChatMsg x) => x == null ? "" : x.Time + "|" + x.Who + "|" + x.Text;
            var lastIn = msgs.LastOrDefault(x => !x.Out);
            bool newIn = lastIn != null && Key(lastIn) != Key(waMsgs.LastOrDefault(x => !x.Out));
            ApplyMessages(msgs, atEnd);
            if (newIn) Flash("Yeni mesaj: " + lastIn.Who, 4000);
            RefreshUi();
        }

        void WaReadAloud()
        {
            // Programın seçili sesiyle okunur (OpenAI sesi seçiliyse o; internet yoksa Windows sesi).
            // Her mesaj ayrı parça: ilki hemen başlar, sonrakiler bu arada iner.
            var last = waMsgs.Count > 0
                ? waMsgs.Skip(Math.Max(0, waMsgs.Count - 5)).Select(x => (x.Out ? "Ben" : x.Who) + ": " + x.Text).ToList()
                : readerParas.Skip(Math.Max(0, readerParas.Count - 5)).ToList();
            if (last.Count == 0) return;
            voice.SayMany(last);
        }

        bool waLoadingOlder; long waOlderTick;

        /// <summary>Daha eski mesajlar: sayfada zaten yüklü olanlar varsa onları da gösterir, yoksa WhatsApp'ı
        /// en üste kaydırıp eskileri yükletir. Okuyucu, yeni gelenlerin hemen altında (kaldığı yerde) durur.</summary>
        async Task WaOlder()
        {
            if (web == null || !web.Ready || web.App != "whatsapp" || waLoadingOlder) return;
            waLoadingOlder = true; waOlderTick = Uptime.Ms;
            try
            {
                Flash("Eski mesajlar yükleniyor...", 8000);
                int have = (int)(await web.Eval(Cfg("whatsapp", "messageCount") ?? "JSON.stringify(0)") as double? ?? 0);
                if (have <= waLimit)
                {
                    await web.Eval(Cfg("whatsapp", "olderMessages") ?? "JSON.stringify(-1)");
                    for (int i = 0; i < 20; i++)
                    {
                        await Task.Delay(250);
                        if (web == null) return;
                        int now = (int)(await web.Eval(Cfg("whatsapp", "messageCount") ?? "JSON.stringify(0)") as double? ?? 0);
                        if (now > have) { await Task.Delay(300); have = (int)(await web.Eval(Cfg("whatsapp", "messageCount")) as double? ?? now); break; }
                    }
                }
                if (have <= waLimit) { Flash("Daha eski mesaj bulunamadı", 3000); return; }
                int oldLimit = waLimit, shown = waMsgs.Count;
                waLimit = Math.Min(600, Math.Min(have, waLimit + 40));
                var msgs = await WaFetchMessages();
                if (msgs.Count <= shown) { waLimit = Math.Max(oldLimit, waLimit); Flash("Daha eski yazılı mesaj bulunamadı", 3000); return; }
                float oldTotal = chatTotalH;
                ApplyMessages(msgs, toEnd: false);
                waKeepFromBottom = oldTotal;   // DrawChat yerleşimden sonra kaydırmayı ayarlar
                Flash("");
                RefreshUi();
            }
            catch (Exception ex) { Flash("Eski mesajlar alınamadı: " + Short(ex)); }
            finally { waLoadingOlder = false; waOlderTick = Uptime.Ms; }
        }
        float waKeepFromBottom = -1;

        // ------------------------------------------------------------ WhatsApp sohbet görünümü (balonlar)
        // WhatsApp koyu tema renkleri: göz yormaz, programın koyu arka planıyla uyumlu
        static readonly Color ChatBg = Color.FromArgb(11, 20, 26), ChatHeader = Color.FromArgb(32, 44, 51),
            BubbleIn = Color.FromArgb(32, 44, 51), BubbleOut = Color.FromArgb(0, 92, 75),
            ChatText = Color.FromArgb(233, 237, 239), ChatMeta = Color.FromArgb(160, 175, 185), DayChip = Color.FromArgb(24, 34, 40);
        static readonly Color[] NameColors = {
            Color.FromArgb(83, 189, 235), Color.FromArgb(252, 151, 117), Color.FromArgb(165, 214, 167), Color.FromArgb(255, 213, 79),
            Color.FromArgb(206, 147, 216), Color.FromArgb(128, 203, 196), Color.FromArgb(244, 143, 177), Color.FromArgb(144, 202, 249) };

        class ChatBox { public ChatMsg M; public float Y, H, W; public bool DayLine, ShowName, Tail; public string DayText; public float TextH, NameH; }
        List<ChatBox> chatBoxes = new List<ChatBox>();
        string chatLayoutKey;
        float chatTotalH, chatHeaderH;

        static Color NameColor(string n)
        {
            int h = 0;
            foreach (char ch in n ?? "") h = h * 31 + ch;
            return NameColors[(h & 0x7fffffff) % NameColors.Length];
        }

        static string DayLabel(string day)
        {
            if (DateTime.TryParseExact(day, new[] { "d.M.yyyy", "dd.MM.yyyy", "M/d/yyyy", "d/M/yyyy" }, Tr, System.Globalization.DateTimeStyles.None, out var d))
            {
                if (d.Date == DateTime.Today) return "Bugün";
                if (d.Date == DateTime.Today.AddDays(-1)) return "Dün";
                if ((DateTime.Today - d.Date).TotalDays < 7) return d.ToString("dddd", Tr);
                return d.ToString("d MMMM yyyy", Tr);
            }
            return day;
        }

        static string Initials(string name)
        {
            var w = (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(x => char.IsLetterOrDigit(x[0])).ToList();
            if (w.Count == 0) return "?";
            return (w.Count == 1 ? w[0].Substring(0, 1) : w[0].Substring(0, 1) + w[w.Count - 1].Substring(0, 1)).ToUpper(Tr);
        }

        /// <summary>Balonların yerini bir kez hesaplar (genişlik, yazı boyutu ya da mesajlar değişince yeniden).</summary>
        void LayoutChat(Graphics g, float width, int bodyPx, int metaPx)
        {
            string key = waSig + "|" + (int)width + "|" + bodyPx;
            if (key == chatLayoutKey) return;
            chatLayoutKey = key;
            chatBoxes = new List<ChatBox>();
            float maxW = width * 0.74f, padX = 18, padY = 10, y = 6;
            bool group = waMsgs.Any(x => !x.Out && x.Who != waCurrent);   // grup sohbeti: gönderen adını göster
            string lastDay = null, lastWho = null;
            var tf = Typo;
            foreach (var m in waMsgs)
            {
                if (m.Day.Length > 0 && m.Day != lastDay)
                {
                    lastDay = m.Day; lastWho = null;
                    float dh = metaPx + 22;
                    chatBoxes.Add(new ChatBox { DayLine = true, DayText = DayLabel(m.Day), Y = y + 8, H = dh });
                    y += dh + 18;
                }
                bool first = m.Who != lastWho;
                if (first && lastWho != null) y += 10;          // farklı kişi: biraz boşluk
                lastWho = m.Who;
                bool showName = group && !m.Out && first;
                float timeW = g.MeasureString(m.Time, Fr(metaPx)).Width + 8;
                var sz = g.MeasureString(m.Text, Fr(bodyPx), (int)(maxW - 2 * padX), tf);
                float nameH = showName ? metaPx + 8 : 0;
                float nameW = showName ? g.MeasureString(m.Who, F(metaPx)).Width : 0;
                // saat yazının sağına sığmıyorsa alt satıra iner
                float textW = Math.Max(sz.Width, nameW);
                bool timeBelow = sz.Width + timeW > maxW - 2 * padX || sz.Height > bodyPx * 1.6f;
                float w = Math.Min(maxW, Math.Max(timeBelow ? Math.Max(textW, timeW) : textW + timeW, 120) + 2 * padX);
                float h = padY + nameH + sz.Height + (timeBelow ? metaPx + 6 : 0) + padY + 4;
                chatBoxes.Add(new ChatBox { M = m, Y = y, H = h, W = w, ShowName = showName, Tail = first, TextH = sz.Height, NameH = nameH });
                y += h + 6;
            }
            chatTotalH = y + 10;
        }

        void DrawChat(Graphics g, Btn c)
        {
            var r = c.Rect;
            using (var path = Rounded(r, 14))
            using (var b = new SolidBrush(ChatBg)) g.FillPath(b, path);

            // başlık: kişi baş harfleri, ad, mesaj sayısı
            float hh = Math.Max(64, Math.Min(96, r.Height * 0.11f));
            chatHeaderH = hh;
            var hr = new RectangleF(r.X, r.Y, r.Width, hh);
            using (var path = RoundedTop(hr, 14))
            using (var b = new SolidBrush(ChatHeader)) g.FillPath(b, path);
            float av = hh - 18;
            var avr = new RectangleF(r.X + 16, r.Y + 9, av, av);
            using (var b = new SolidBrush(NameColor(waCurrent))) g.FillEllipse(b, avr);
            DrawCenteredText(g, Initials(waCurrent), avr, Color.FromArgb(20, 24, 30), av * 0.42f);
            int nameP = (int)Math.Min(hh * 0.42f, 40 * S.FontScale);
            using (var b = new SolidBrush(ChatText))
                g.DrawString(waCurrent, F(nameP), b, new RectangleF(avr.Right + 16, r.Y, r.Width - av - 60, hh), LeftMid);

            int bodyPx = (int)(30 * S.FontScale), metaPx = Math.Max(14, (int)(18 * S.FontScale));
            var inner = new RectangleF(r.X + 20, hr.Bottom + 8, r.Width - 56, r.Height - hh - 16);
            readerViewH = inner.Height;
            LayoutChat(g, inner.Width, bodyPx, metaPx);
            readerContentH = chatTotalH;
            if (waKeepFromBottom >= 0)
            {
                // eski mesajlar üste eklendi: okunan yer kaymasın, yeni gelenlerin bir kısmı görünsün
                readerScroll = Math.Max(0, readerScroll + (chatTotalH - waKeepFromBottom) - readerViewH * 0.4f);
                waKeepFromBottom = -1;
            }
            if (readerToEnd) { readerScroll = float.MaxValue; readerToEnd = false; }
            ClampReader();

            var clip = g.Clip;
            g.SetClip(inner);
            float top = inner.Y - readerScroll;
            var tf = Typo;
            if (waMsgs.Count == 0)
                DrawCenteredText(g, readerParas.FirstOrDefault() ?? "", inner, ChatMeta, 34);
            foreach (var bx in chatBoxes)
            {
                float y = top + bx.Y;
                if (y > inner.Bottom || y + bx.H < inner.Top) continue;   // görünmeyeni çizme
                if (bx.DayLine)
                {
                    float w = g.MeasureString(bx.DayText, F(metaPx)).Width + 36;
                    var dr = new RectangleF(inner.X + (inner.Width - w) / 2, y, w, bx.H);
                    using (var p = Rounded(dr, bx.H / 2)) using (var b = new SolidBrush(DayChip)) g.FillPath(b, p);
                    using (var b = new SolidBrush(ChatMeta)) g.DrawString(bx.DayText, F(metaPx), b, dr, Center);
                    continue;
                }
                var m = bx.M;
                float x = m.Out ? inner.Right - bx.W - 12 : inner.X + 12;
                var br = new RectangleF(x, y, bx.W, bx.H);
                var fill = m.Out ? BubbleOut : BubbleIn;
                using (var b = new SolidBrush(fill))
                {
                    using (var p = Rounded(br, 16)) g.FillPath(b, p);
                    if (bx.Tail)   // ilk balonda küçük kuyruk
                    {
                        var tri = m.Out
                            ? new[] { new PointF(br.Right - 14, br.Y), new PointF(br.Right + 12, br.Y), new PointF(br.Right, br.Y + 18) }
                            : new[] { new PointF(br.X + 14, br.Y), new PointF(br.X - 12, br.Y), new PointF(br.X, br.Y + 18) };
                        g.FillPolygon(b, tri);
                    }
                }
                float ty = br.Y + 10;
                if (bx.ShowName)
                {
                    using (var b = new SolidBrush(NameColor(m.Who))) g.DrawString(m.Who, F(metaPx), b, br.X + 18, ty, tf);
                    ty += bx.NameH;
                }
                using (var b = new SolidBrush(ChatText))
                    g.DrawString(m.Text, Fr(bodyPx), b, new RectangleF(br.X + 18, ty, br.Width - 36, bx.TextH + 4), tf);
                string meta = m.Time;
                if (meta.Trim().Length > 0)
                {
                    var ms = g.MeasureString(meta, Fr(metaPx));
                    using (var b = new SolidBrush(m.Out ? Color.FromArgb(170, 220, 205) : ChatMeta))
                        g.DrawString(meta, Fr(metaPx), b, br.Right - ms.Width - 12, br.Bottom - ms.Height - 6);
                }
            }
            g.Clip = clip;

            // kaydırma çubuğu ve kenar ipuçları (okuyucu ile aynı davranış)
            if (readerContentH > readerViewH)
            {
                float trackH = inner.Height, barH = Math.Max(40, trackH * readerViewH / readerContentH);
                float barY = inner.Y + (trackH - barH) * (readerScroll / Math.Max(1, readerContentH - readerViewH));
                using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(b, r.Right - 22, inner.Y, 10, trackH);
                using (var b = new SolidBrush(Color.FromArgb(150, 0, 168, 132))) g.FillRectangle(b, r.Right - 22, barY, 10, barH);
                float cx = inner.X + inner.Width / 2;
                if (readerScroll < readerContentH - readerViewH - 1)
                    using (var b = new SolidBrush(Color.FromArgb(readerZone == 1 ? 200 : 70, 0, 168, 132)))
                        g.FillPolygon(b, new[] { new PointF(cx - 30, r.Bottom - 26), new PointF(cx + 30, r.Bottom - 26), new PointF(cx, r.Bottom - 8) });
                if (readerScroll > 1)
                    using (var b = new SolidBrush(Color.FromArgb(readerZone == -1 ? 200 : 70, 0, 168, 132)))
                        g.FillPolygon(b, new[] { new PointF(cx - 30, inner.Y + 18), new PointF(cx + 30, inner.Y + 18), new PointF(cx, inner.Y) });
            }
        }

        static GraphicsPath RoundedTop(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            p.CloseFigure();
            return p;
        }

        bool waSending;

        /// <summary>Gönderim 1-4 saniye sürer: bu arada GÖNDER'e yeniden bakılırsa aynı mesaj ikinci kez gitmesin.</summary>
        async Task WaSend()
        {
            if (waSending) { Flash("Gönderiliyor, bekleyin...", 4000); return; }
            waSending = true;
            try { await WaSendCore(); }
            finally { waSending = false; }
        }

        async Task WaSendCore()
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
                // önceki denemeden kutuda kalmış yazı varsa üstüne yaz: yoksa mesaj iki kez yan yana gidiyordu
                if (Norm(await web.Eval(Cfg("whatsapp", "composeText")) as string).Length > 0) { await web.SelectAll(); await Task.Delay(80); }
                await web.InsertText(Capitalize(msg));
                await Task.Delay(200);
                // Enter'dan hemen önce son kez bak: mesaj başka kişiye gitmesin, kutuda yalnız bu yazı olsun
                open = await web.Eval(Cfg("whatsapp", "openChat")) as string ?? "";
                if (!NameMatch(open, waCurrent, strict: waOpenedExact)) { Flash("Açık sohbet değişmiş, mesaj gönderilmedi. Sohbeti yeniden seçin.", 6000); return; }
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
