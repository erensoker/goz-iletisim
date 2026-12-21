using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GozIletisim.Core;

namespace GozIletisim.UI
{
    /// <summary>Notlar, aktiviteler (canlı TV / radyo, Kur'an-ı Kerim), YouTube önerileri, kapak resimleri ve listeler.</summary>
    public sealed partial class MainForm
    {
        class YtVideo { public string Id, Title, ListId; }
        class YtList { public string Name, YtId; public List<YtVideo> Videos = new List<YtVideo>(); public bool Local => YtId == null; }
        class Note { public long Id; public DateTime Date; public string Text; }
        class Channel { public string Name, Url; public bool Audio; }
        class ReciterInfo { public string Name, Url; }

        static string Esc(string s) => Uri.EscapeDataString(s ?? "");

        /// <summary>Durumu değişebilen düğmeler (önceki/sonraki, listeyi sil...).</summary>
        void RefreshAppCell(Btn b)
        {
            switch (b.Action)
            {
                case "media":
                    if (b.Target == "prev" || b.Target == "next") b.Enabled = mediaCount > 1;
                    break;
                case "ytNext": b.Enabled = ytQueue != null || !string.IsNullOrEmpty(ytCurrent?.ListId); break;
                case "ytListDelete": b.Enabled = ytOpenList != null && ytOpenList.Local; break;
                case "ytPlayAll": b.Enabled = lists.TryGetValue("ytListVideos", out var l) && l.Count > 0; break;
            }
        }

        // ============================================================ aktiviteler: TV, radyo, Kur'an-ı Kerim
        List<Channel> channels = new List<Channel>();
        List<ReciterInfo> reciters = new List<ReciterInfo>();
        List<string> surahs = new List<string>();
        string mediaTitle = "";
        Dictionary<string, object> mediaLast;  // tarayıcı çökerse aynı yayın yeniden açılsın
        Dictionary<string, object> mediaReq;   // oynatıcı açılınca gönderilecek istek
        int mediaCount;

        void LoadActivities()
        {
            channels = new List<Channel>(); reciters = new List<ReciterInfo>(); surahs = new List<string>();
            lists.Remove("channels"); lists.Remove("surahs");
            try
            {
                string f = P("aktiviteler.json");
                if (!File.Exists(f)) return;
                var root = Json.Parse(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
                if (root == null) return;
                foreach (var o in root.Arr("channels") ?? new List<object>())
                    if (o is Dictionary<string, object> d && !string.IsNullOrEmpty(d.Str("url")) && d.Bool("enabled", true))
                        channels.Add(new Channel { Name = d.Str("name", "Kanal"), Url = d.Str("url"), Audio = d.Bool("audio", false) });
                foreach (var o in root.Arr("reciters") ?? new List<object>())
                    if (o is Dictionary<string, object> d && !string.IsNullOrEmpty(d.Str("url")))
                        reciters.Add(new ReciterInfo { Name = d.Str("name", "Okuyan"), Url = d.Str("url") });
                foreach (var o in root.Arr("surahs") ?? new List<object>())
                    if (o is string s) surahs.Add(s);
            }
            catch (Exception ex) { Flash("aktiviteler.json okunamadı: " + Cut(ex.Message), 8000); }
        }

        ReciterInfo Reciter() => reciters.FirstOrDefault(r => r.Name == S.QuranReciter) ?? reciters.FirstOrDefault();

        void QuranNextReciter()
        {
            if (reciters.Count == 0) return;
            int i = reciters.IndexOf(Reciter());
            S.QuranReciter = reciters[(i + 1) % reciters.Count].Name;
            S.Save(P("settings.json"));
            Flash("Okuyan: " + S.QuranReciter, 3000);
        }

        void ChannelPlay(Channel c)
        {
            var items = new List<object> { new Dictionary<string, object> { { "url", c.Url }, { "title", c.Name }, { "sub", c.Audio ? "Canlı yayın" : "" } } };
            MediaOpen(c.Name, items, 0, c.Audio);
        }

        /// <summary>Seçilen sûreden başlar, bitince sıradakine geçer (oynatıcı sayfası kendisi geçer).</summary>
        void QuranPlay(int n)
        {
            var r = Reciter();
            if (r == null || surahs.Count == 0) { Flash("aktiviteler.json dosyasında Kur'an-ı Kerim ayarı bulunamadı", 6000); return; }
            n = Math.Max(1, Math.Min(n, surahs.Count));
            var items = surahs.Select((s, i) => (object)new Dictionary<string, object> {
                { "url", r.Url.Replace("%N%", (i + 1).ToString("000")) },
                { "title", (i + 1) + ". " + s + " Sûresi" },
                { "sub", "Okuyan: " + r.Name } }).ToList();
            MediaOpen("Kur'an-ı Kerim · " + n + ". " + surahs[n - 1], items, n - 1, true);
        }

        void MediaOpen(string title, List<object> items, int index, bool audio)
        {
            mediaTitle = title;
            mediaCount = items.Count;
            mediaReq = new Dictionary<string, object> { { "items", items }, { "index", (double)index }, { "audio", audio }, { "volume", 1.0 } };
            mediaLast = mediaReq;
            if (cur.Id != "media_watch") Go("media_watch");
            if (web != null && web.Ready && web.App == "media") _ = MediaStartPending();
            RefreshUi();
        }

        async Task MediaStartPending()
        {
            if (mediaReq == null || web == null || web.App != "media") return;
            var req = mediaReq; mediaReq = null;
            string js = "JSON.stringify(window.goz ? goz.play(" + Json.Write(req) + ") : 'yok')";
            for (int i = 0; i < 20; i++)
            {
                if (web == null || web.App != "media") return;
                if (await web.Eval(js) as string == "ok") return;
                await Task.Delay(250);
            }
            Flash("Oynatıcı açılamadı", 5000);
        }

        async Task<object> MediaCmd(string cmd)
        {
            if (web == null || !web.Ready || web.App != "media") return null;
            string call;
            switch (cmd)
            {
                case "toggle": call = "goz.toggle()"; break;
                case "pause": call = "goz.pause()"; break;
                case "volUp": call = "goz.vol(0.1)"; break;
                case "volDown": call = "goz.vol(-0.1)"; break;
                case "next": call = "goz.next()"; break;
                case "prev": call = "goz.prev()"; break;
                default: return null;
            }
            try
            {
                var r = await web.Eval("JSON.stringify(window.goz ? " + call + " : 'yok')");
                if (cmd == "next" || cmd == "prev") await MediaPoll();
                return r;
            }
            catch { return null; }
        }

        /// <summary>Kur'an'da sûre bitip sıradakine geçince başlıktaki ad da değişsin.</summary>
        async Task MediaPoll()
        {
            if (web == null || web.App != "media" || mediaCount <= 1) return;
            var st = await web.Eval("JSON.stringify(window.goz ? goz.state() : null)") as Dictionary<string, object>;
            string t = st?.Str("title", "") ?? "";
            if (t.Length == 0) return;
            string nt = "Kur'an-ı Kerim · " + t.Replace(" Sûresi", "");
            if (nt != mediaTitle) { mediaTitle = nt; InvalidateRect(headerRect); }
        }

        // ============================================================ notlar
        List<Note> notes = new List<Note>();
        Note noteOpen;
        long noteEditingId;        // 0: yeni not
        string noteOriginal = "";  // düzenlemeye başlarkenki metin (değişti mi?)

        void LoadNotes()
        {
            notes = new List<Note>();
            var d = Files.ReadWithBackup(P("notlar.json"), t => Json.Parse(t) as Dictionary<string, object>);
            if (d == null) return;
            foreach (var o in d.Arr("notes") ?? new List<object>())
                if (o is Dictionary<string, object> nd && nd.Str("text", "").Length > 0)
                {
                    DateTime.TryParse(nd.Str("date", ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt);
                    notes.Add(new Note { Id = (long)nd.Num("id", 0), Date = dt == default ? DateTime.Now : dt, Text = nd.Str("text", "") });
                }
            notes = notes.OrderByDescending(n => n.Date).ToList();
        }

        void SaveNotes()
        {
            var root = new Dictionary<string, object> { { "notes", notes.Select(n => (object)new Dictionary<string, object> {
                { "id", (double)n.Id }, { "date", n.Date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) }, { "text", n.Text } }).ToList() } };
            try { Files.WriteAtomic(P("notlar.json"), Json.Write(root) + "\n"); }
            catch (Exception ex) { Flash("Not kaydedilemedi: " + ex.Message, 8000); }
        }

        void ShowNotesList()
        {
            int keep = listPage.TryGetValue("notes", out var p) ? p : 0;
            SetList("notes", notes.Select(n => new ListItem { Label = NoteLabel(n), Data = n }));
            listPage["notes"] = Math.Min(keep, Math.Max(0, (notes.Count - 1) / 4));
            if (notes.Count == 0) Flash("Henüz not yok. \"Yeni not\" ile yazmaya başlayın.", 5000);
        }

        static string NoteLabel(Note n)
        {
            string t = Regex.Replace(n.Text, @"\s+", " ").Trim();
            if (t.Length > 90) t = t.Substring(0, 90).TrimEnd() + "…";
            return n.Date.ToString("d MMMM, HH:mm", Tr) + "  ·  " + t;
        }

        static List<string> NoteParas(Note n) =>
            n.Text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        void ShowNoteReader()
        {
            if (noteOpen == null) return;
            SetReader(noteOpen.Date.ToString("d MMMM yyyy dddd, HH:mm", Tr), NoteParas(noteOpen));
        }

        void NoteOpen(Note n) { noteOpen = n; ShowNoteReader(); Go("note_view"); }

        void NoteNew()
        {
            noteEditingId = 0; noteOriginal = "";
            buffers["note"] = ""; undo.Remove("note");
            Go("note_edit");
        }

        void NoteEdit()
        {
            if (noteOpen == null) return;
            noteEditingId = noteOpen.Id;
            buffers["note"] = noteOpen.Text; undo.Remove("note");
            noteOriginal = noteOpen.Text;
            Go("note_edit");
        }

        Note SaveCurrentNote()
        {
            string raw = buffers.TryGetValue("note", out var x) ? x : "";
            string t = SentenceCase(raw.Trim());
            if (t.Length == 0) return null;
            var n = noteEditingId != 0 ? notes.FirstOrDefault(z => z.Id == noteEditingId) : null;
            if (n == null)
            {
                n = new Note { Id = DateTimeOffset.Now.ToUnixTimeMilliseconds(), Date = DateTime.Now };
                notes.Insert(0, n);
                noteEditingId = n.Id;
            }
            n.Text = t;
            SaveNotes();
            pred.Learn(t);   // notlarda kullanılan kelimeler tahminde öne çıksın
            noteOriginal = raw;
            return n;
        }

        void NoteSave()
        {
            var n = SaveCurrentNote();
            if (n == null) { Flash("Not boş, kaydedilecek bir şey yok"); return; }
            noteOpen = n;
            buffers["note"] = ""; noteOriginal = ""; noteEditingId = 0;
            Back();   // düzenleme nottan açıldıysa nota, yeni notsa listeye
            if (cur.Id == "note_view") ShowNoteReader();
            Flash("Not kaydedildi", 3000);
        }

        /// <summary>Not yazarken ekrandan çıkılınca (Notlar, Ana ekran...) yazılan kaydedilir.</summary>
        void AutoSaveNote()
        {
            string raw = buffers.TryGetValue("note", out var x) ? x : "";
            if (raw.Trim().Length == 0 || raw == noteOriginal) return;
            var n = SaveCurrentNote();
            if (n != null) { noteOpen = n; Flash("Not kaydedildi", 3000); }
            if (cur.Id == "note_view") ShowNoteReader();
        }

        void NoteDelete()
        {
            if (noteOpen == null) return;
            notes.Remove(noteOpen);
            SaveNotes();
            noteOpen = null;
            Back();
            Flash("Not silindi", 3000);
        }

        // ============================================================ YouTube
        List<YtList> ytLists = new List<YtList>();          // programda oluşturulan listeler (oynatma_listeleri.json)
        List<YtList> ytAccountLists = new List<YtList>();   // YouTube hesabındaki listeler
        YtList ytOpenList;
        YtVideo ytCurrent, ytPending;
        List<YtVideo> ytQueue; int ytQueueIdx; string ytLastEnded;
        long ytHomeTick; int ytNavGen;
        string ytPageList;      // tarayıcıda şu an hangi listenin sayfası açık (daha fazla yüklemek için)

        bool YtHomeStale() => !lists.TryGetValue("ytHome", out var l) || l.Count == 0 || Uptime.Ms - ytHomeTick > 30 * 60 * 1000;

        async Task YtOnReady()
        {
            if (cur.Id == "yt_home" && YtHomeStale()) await YtLoadHome(false);
            else if (cur.Id == "yt_watch" && ytCurrent != null) await YtWatch(ytCurrent);   // sayfa çöküp yeniden açıldı
        }

        List<ListItem> YtItems(List<object> res, string listId) =>
            res.OfType<Dictionary<string, object>>().Where(d => d.Str("id", "").Length == 11)
               .Select(d =>
               {
                   var v = new YtVideo { Id = d.Str("id"), Title = d.Str("title", ""), ListId = listId };
                   return new ListItem { Label = v.Title, Data = v, Thumb = v.Id };
               }).ToList();

        void YtMerge(string list, List<ListItem> items, bool reset)
        {
            if (reset || !lists.TryGetValue(list, out var old)) { SetList(list, items); return; }
            var ids = new HashSet<string>(old.Select(x => ((YtVideo)x.Data).Id));
            old.AddRange(items.Where(x => ids.Add(((YtVideo)x.Data).Id)));
        }

        async Task<bool> YtScrape(string list, int gen, bool reset, int tries, string listId)
        {
            List<object> res = null;
            for (int i = 0; i < tries; i++)
            {
                if (gen != ytNavGen || web == null || web.App != "youtube") return false;
                res = await web.Eval(Cfg("youtube", "results")) as List<object>;
                if (res != null && res.Count > 0) break;
                await Task.Delay(400);
            }
            if (gen != ytNavGen || res == null || res.Count == 0) return false;
            // sayfa parça parça çizilir: ilk görünen bir iki videoda kalmasın, sayı artmayı bırakana kadar bekle
            for (int k = 0; k < 4; k++)
            {
                await Task.Delay(500);
                if (gen != ytNavGen || web == null || web.App != "youtube") return false;
                var more = await web.Eval(Cfg("youtube", "results")) as List<object>;
                if (more == null || more.Count <= res.Count) break;
                res = more;
            }
            YtMerge(list, YtItems(res, listId), reset);
            return true;
        }

        bool YtNotFound()
        {
            if (web != null && web.Url.Contains("consent")) { Flash("YouTube onay sayfası açık: bakıcı fareyle seçim yapsın", 8000); Go("yt_page"); return true; }
            return false;
        }

        /// <summary>Hesaba önerilen videolar (YouTube ana sayfası).</summary>
        async Task YtLoadHome(bool refresh)
        {
            if (web == null || !web.Ready || web.App != "youtube") { Flash("YouTube açılıyor, birazdan tekrar deneyin"); return; }
            int gen = ++ytNavGen; ytPageList = null;
            Flash(refresh ? "Öneriler yenileniyor..." : "Öneriler yükleniyor...", 15000);
            try
            {
                bool atHome = false;
                try { atHome = new Uri(web.Url).AbsolutePath == "/"; } catch { }
                if (refresh || !atHome) await web.Navigate(Cfg("youtube", "url") ?? "https://www.youtube.com/", 20000);
                bool ok = await YtScrape("ytHome", gen, true, 25, null);
                if (gen != ytNavGen) return;
                Flash("");
                if (!ok)
                {
                    if (!YtNotFound())
                        Flash("Önerilen video gelmedi. YouTube'a giriş yapılmamış olabilir (Ayarlar > Ses, yapay zekâ ve hesaplar). \"Ara\" ile arayabilirsiniz.", 9000);
                    RefreshUi();
                    return;
                }
                ytHomeTick = Uptime.Ms;
                ytPageList = "ytHome";
                RefreshUi();
                await YtLoadMore("ytHome", gen, 2);
            }
            catch (Exception ex) { Flash("YouTube: " + Short(ex)); }
            RefreshUi();
        }

        /// <summary>Sayfanın sonuna kaydırıp daha fazla video yükler (arkada; ekrandaki videolar yerinde kalır).</summary>
        async Task YtLoadMore(string list, int gen, int times)
        {
            string listId = list == "ytListVideos" ? ytOpenList?.YtId : null;
            for (int k = 0; k < times; k++)
            {
                if (gen != ytNavGen || web == null || web.App != "youtube" || ytPageList != list) return;
                int before = lists.TryGetValue(list, out var l) ? l.Count : 0;
                await web.Eval(Cfg("youtube", "scrollMore") ?? "JSON.stringify(0)");
                await Task.Delay(1500);
                await YtScrape(list, gen, false, 3, listId);
                int after = lists.TryGetValue(list, out l) ? l.Count : 0;
                if (after <= before) break;
                RefreshUi();
            }
        }

        /// <summary>Son sayfaya gelince arkada biraz daha video yükle.</summary>
        void YtMaybeLoadMore(string list)
        {
            if (list != ytPageList || !lists.TryGetValue(list, out var l)) return;
            int size = Math.Max(1, cur.AllButtons().Count(x => x.Type == "item" && x.List == list));
            listPage.TryGetValue(list, out int pg);
            if ((pg + 2) * size >= l.Count) _ = YtLoadMore(list, ytNavGen, 1);
        }

        async Task YtSearch()
        {
            string q = Regex.Replace(text, @"\s+", " ").Trim();
            if (q.Length == 0) { Flash("Önce ne aramak istediğinizi yazın"); return; }
            if (web == null || !web.Ready || web.App != "youtube") { Flash("YouTube açılıyor, birazdan tekrar deneyin"); return; }
            pred.Learn(q);
            int gen = ++ytNavGen; ytPageList = null;
            Flash("Aranıyor: " + q, 20000);
            try
            {
                await web.Navigate(Cfg("youtube", "searchUrl").Replace("%Q%", Esc(q)), 20000);
                bool ok = await YtScrape("ytResults", gen, true, 25, null);
                if (gen != ytNavGen) return;
                Flash("");
                if (!ok)
                {
                    if (!YtNotFound()) Flash("Sonuç bulunamadı");
                    RefreshUi();
                    return;
                }
                ytPageList = "ytResults";
                if (cur.Id == "yt_search") Go("yt_results");
                RefreshUi();
                await YtLoadMore("ytResults", gen, 1);
            }
            catch (Exception ex) { Flash("YouTube: " + Short(ex)); }
            RefreshUi();
        }

        async Task YtWatch(YtVideo v)
        {
            if (web == null || !web.Ready || web.App != "youtube" || v == null || string.IsNullOrEmpty(v.Id)) return;
            ytCurrent = v; ytLastEnded = null;
            int gen = ++ytNavGen; ytPageList = null;
            if (cur.Id != "yt_watch") Go("yt_watch");
            RefreshUi();
            try
            {
                string url = string.IsNullOrEmpty(v.ListId)
                    ? Cfg("youtube", "watchUrl").Replace("%ID%", Esc(v.Id))
                    : (Cfg("youtube", "watchListUrl") ?? "https://www.youtube.com/watch?v=%ID%&list=%L%").Replace("%ID%", Esc(v.Id)).Replace("%L%", Esc(v.ListId));
                await web.Navigate(url, 20000);
                if (gen != ytNavGen || web == null) return;
                await web.AddCss(Cfg("youtube", "watchCss") ?? "");
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(500);
                    if (gen != ytNavGen) return;
                    if (await YtCommand("cmdQuality") != "yok") break;
                }
                if (gen == ytNavGen) await YtCommand("cmdPlay");
            }
            catch (Exception ex) { Flash("Video açılamadı: " + Short(ex)); }
        }

        void YtPlayFrom(int idx)
        {
            if (!lists.TryGetValue("ytListVideos", out var items) || items.Count == 0) return;
            idx = Math.Max(0, Math.Min(idx, items.Count - 1));
            var v = (YtVideo)items[idx].Data;
            if (ytOpenList != null && ytOpenList.Local)
            {
                // programdaki liste: bitince sıradaki video (YtQueuePoll)
                ytQueue = items.Select(x => (YtVideo)x.Data).ToList();
                ytQueueIdx = idx;
                _ = YtWatch(v);
            }
            else
            {
                // YouTube listesi: YouTube kendisi sıradakine geçer
                ytQueue = null;
                _ = YtWatch(new YtVideo { Id = v.Id, Title = v.Title, ListId = ytOpenList?.YtId ?? v.ListId });
            }
        }

        async Task YtNext()
        {
            if (ytQueue != null)
            {
                if (ytQueueIdx < ytQueue.Count - 1) { ytQueueIdx++; await YtWatch(ytQueue[ytQueueIdx]); }
                else Flash("Listenin sonuna gelindi", 3000);
                return;
            }
            if (!string.IsNullOrEmpty(ytCurrent?.ListId)) await YtCommand("cmdNext");
        }

        /// <summary>Programdaki liste oynarken video bitince sıradakini aç.</summary>
        async Task YtQueuePoll()
        {
            if (ytQueue == null || ytCurrent == null || cur.Id != "yt_watch") return;
            if (await YtCommand("cmdState") != "0" || ytLastEnded == ytCurrent.Id) return;
            ytLastEnded = ytCurrent.Id;
            if (ytQueueIdx < ytQueue.Count - 1)
            {
                ytQueueIdx++;
                Flash("Sıradaki: " + Cut(ytQueue[ytQueueIdx].Title), 4000);
                await YtWatch(ytQueue[ytQueueIdx]);
            }
        }

        async Task YtAddTo()
        {
            YtVideo v = ytCurrent;
            try
            {
                if (web != null && web.App == "youtube")
                {
                    var d = await web.Eval(Cfg("youtube", "videoData") ?? "JSON.stringify(null)") as Dictionary<string, object>;
                    if (d != null && d.Str("id", "").Length == 11) v = new YtVideo { Id = d.Str("id"), Title = d.Str("title", "").Length > 0 ? d.Str("title") : v?.Title ?? "" };
                }
            }
            catch { }
            if (v == null) { Flash("Oynayan video yok"); return; }
            ytPending = new YtVideo { Id = v.Id, Title = v.Title };
            SetList("ytAddTo", ytLists.Select(l => new ListItem { Label = l.Name + "\n" + l.Videos.Count + " video", Data = l }));
            Go(ytLists.Count == 0 ? "yt_newlist" : "yt_addto");
            if (ytLists.Count == 0) Flash("Henüz liste yok: yeni listenin adını yazın", 5000);
            RefreshUi();
        }

        void YtAddToList(YtList l)
        {
            var v = ytPending;
            if (v == null) { Back(); return; }
            if (l.Videos.Any(x => x.Id == v.Id)) Flash("Bu video zaten \"" + l.Name + "\" listesinde", 4000);
            else { l.Videos.Add(v); SavePlaylists(); Flash("Eklendi: " + l.Name, 4000); }
            ytPending = null;
            Back();   // videoya dön
        }

        void YtListCreate()
        {
            string name = Capitalize(Regex.Replace(text, @"\s+", " ").Trim());
            if (name.Length == 0) { Flash("Önce listenin adını yazın"); return; }
            var l = ytLists.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            bool created = l == null;
            if (created) { l = new YtList { Name = name }; ytLists.Insert(0, l); }
            text = "";
            if (ytPending != null)
            {
                var v = ytPending; ytPending = null;
                if (!l.Videos.Any(x => x.Id == v.Id)) l.Videos.Add(v);
                SavePlaylists();
                Flash((created ? "Liste oluşturuldu, video eklendi: " : "Video eklendi: ") + name, 4000);
                Back();                              // yt_newlist → yt_addto ya da yt_watch
                if (cur.Id == "yt_addto") Back();    // → yt_watch
                return;
            }
            SavePlaylists();
            Flash(created ? "Liste oluşturuldu: " + name : "Bu adda bir liste zaten var", 4000);
            Back();
            if (cur.Id == "yt_playlists") YtFillLists();
        }

        void YtShowLists()
        {
            ytOpenList = null;
            YtFillLists();
            Go("yt_playlists");
            _ = YtLoadAccountLists();
        }

        void YtFillLists()
        {
            int keep = listPage.TryGetValue("ytLists", out var p) ? p : 0;
            var items = ytLists.Select(l => new ListItem { Label = l.Name + "\n" + l.Videos.Count + " video", Data = l })
                .Concat(ytAccountLists.Select(l => new ListItem { Label = l.Name + "\n(YouTube hesabı)", Data = l })).ToList();
            SetList("ytLists", items);
            listPage["ytLists"] = Math.Min(keep, Math.Max(0, (items.Count - 1) / 6));
            if (items.Count == 0) Flash("Henüz liste yok. \"Yeni liste\" ile oluşturabilir ya da video izlerken \"Listeye ekle\"yi kullanabilirsiniz.", 7000);
        }

        /// <summary>YouTube hesabındaki oynatma listeleri (giriş yapılmışsa).</summary>
        async Task YtLoadAccountLists()
        {
            if (web == null || !web.Ready || web.App != "youtube") return;
            int gen = ++ytNavGen; ytPageList = null;
            try
            {
                await web.Navigate(Cfg("youtube", "playlistsUrl") ?? "https://www.youtube.com/feed/playlists", 20000);
                List<object> res = null;
                for (int i = 0; i < 20; i++)
                {
                    if (gen != ytNavGen || web == null) return;
                    res = await web.Eval(Cfg("youtube", "playlists")) as List<object>;
                    if (res != null && res.Count > 0) break;
                    await Task.Delay(400);
                }
                if (gen != ytNavGen || res == null) return;
                ytAccountLists = res.OfType<Dictionary<string, object>>()
                    .Select(d => new YtList { Name = d.Str("title", ""), YtId = d.Str("id", "") })
                    .Where(l => l.Name.Length > 0 && l.YtId.Length > 0).ToList();
                if (cur.Id == "yt_playlists") { YtFillLists(); RefreshUi(); }
            }
            catch { }
        }

        async Task YtOpenList(YtList l)
        {
            ytOpenList = l;
            if (l.Local)
            {
                SetList("ytListVideos", l.Videos.Select(v => new ListItem { Label = v.Title, Data = v, Thumb = v.Id }));
                Go("yt_list");
                if (l.Videos.Count == 0) Flash("Bu liste boş. Video izlerken \"Listeye ekle\" ile ekleyebilirsiniz.", 6000);
                RefreshUi();
                return;
            }
            SetList("ytListVideos", new ListItem[0]);
            Go("yt_list");
            RefreshUi();
            if (web == null || !web.Ready || web.App != "youtube") return;
            int gen = ++ytNavGen; ytPageList = null;
            Flash("Liste yükleniyor...", 15000);
            try
            {
                await web.Navigate((Cfg("youtube", "playlistUrl") ?? "https://www.youtube.com/playlist?list=%L%").Replace("%L%", Esc(l.YtId)), 20000);
                bool ok = await YtScrape("ytListVideos", gen, true, 25, l.YtId);
                if (gen != ytNavGen) return;
                Flash(ok ? "" : "Bu listede video bulunamadı");
                if (ok) { ytPageList = "ytListVideos"; RefreshUi(); await YtLoadMore("ytListVideos", gen, 2); }
            }
            catch (Exception ex) { Flash("YouTube: " + Short(ex)); }
            RefreshUi();
        }

        void YtListDelete()
        {
            var l = ytOpenList;
            if (l == null || !l.Local) return;
            ytLists.Remove(l);
            SavePlaylists();
            ytOpenList = null;
            Back();
            if (cur.Id == "yt_playlists") YtFillLists();
            Flash("Liste silindi: " + l.Name, 4000);
        }

        void LoadPlaylists()
        {
            ytLists = new List<YtList>();
            var d = Files.ReadWithBackup(P("oynatma_listeleri.json"), t => Json.Parse(t) as Dictionary<string, object>);
            if (d == null) return;
            foreach (var o in d.Arr("lists") ?? new List<object>())
                if (o is Dictionary<string, object> ld)
                {
                    var l = new YtList { Name = ld.Str("name", "Liste") };
                    foreach (var vo in ld.Arr("videos") ?? new List<object>())
                        if (vo is Dictionary<string, object> vd && vd.Str("id", "").Length > 0)
                            l.Videos.Add(new YtVideo { Id = vd.Str("id"), Title = vd.Str("title", "") });
                    ytLists.Add(l);
                }
        }

        void SavePlaylists()
        {
            var root = new Dictionary<string, object> { { "lists", ytLists.Select(l => (object)new Dictionary<string, object> {
                { "name", l.Name },
                { "videos", l.Videos.Select(v => (object)new Dictionary<string, object> { { "id", v.Id }, { "title", v.Title } }).ToList() } }).ToList() } };
            try { Files.WriteAtomic(P("oynatma_listeleri.json"), Json.Write(root) + "\n"); }
            catch (Exception ex) { Flash("Liste kaydedilemedi: " + ex.Message, 6000); }
        }

        // ------------------------------------------------------------ arama önerileri (yazarken, YouTube'daki gibi)
        List<string> ytSug = new List<string>();
        string ytSugFor, ytSugWant;
        readonly HashSet<string> ytSugSet = new HashSet<string>();

        List<string> YtSuggestions(string t, int n)
        {
            string q = Regex.Replace(t ?? "", @"\s+", " ").Trim().ToLower(Tr);
            if (q.Length == 0) return pred.Suggest(t, n);
            if (ytSugFor != q && ytSugWant != q) _ = FetchYtSuggest(q);
            // önceki öneriler hâlâ uyuyorsa onlar kalsın: her harfte boşalıp dolmasın
            var keep = ytSug.Where(s => s.StartsWith(q, StringComparison.Ordinal) && s != q).Take(n).ToList();
            if (keep.Count == 0 && ytSugFor == q) return pred.Suggest(t, n);   // YouTube önerisi yok (internet yok vb.)
            return keep;
        }

        async Task FetchYtSuggest(string q)
        {
            ytSugWant = q;
            await Task.Delay(120);   // hızlı yazarken her harfe ayrı istek gitmesin
            if (ytSugWant != q) return;
            var res = new List<string>();
            try
            {
                string url = (Cfg("youtube", "suggestUrl") ?? "https://suggestqueries.google.com/complete/search?client=firefox&ds=yt&hl=tr&gl=TR&q=%Q%").Replace("%Q%", Esc(q));
                using (var cts = new CancellationTokenSource(5000))
                using (var resp = await Net.Get(url, cts.Token))
                {
                    if (resp.IsSuccessStatusCode)
                    {
                        var arr = Json.Parse(Encoding.UTF8.GetString(await resp.Content.ReadAsByteArrayAsync())) as List<object>;
                        if (arr != null && arr.Count > 1 && arr[1] is List<object> l)
                            res = l.OfType<string>().Select(s => Regex.Replace(s, @"\s+", " ").Trim().ToLower(Tr)).Where(s => s.Length > 0).Distinct().ToList();
                    }
                }
            }
            catch { }
            if (ytSugWant != q) return;   // bu arada başka harf yazıldı
            ytSugWant = null; ytSugFor = q; ytSug = res;
            if (ytSugSet.Count > 3000) ytSugSet.Clear();
            foreach (var s in res) ytSugSet.Add(s);
            if (activeBuf == "yt") RefreshUi();
        }

        // ------------------------------------------------------------ kapak resimleri
        readonly Dictionary<string, Image> thumbs = new Dictionary<string, Image>();
        readonly HashSet<string> thumbLoading = new HashSet<string>();
        readonly Dictionary<string, long> thumbFailed = new Dictionary<string, long>();

        Image ThumbImage(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (thumbs.TryGetValue(id, out var im)) return im;
            if (thumbFailed.TryGetValue(id, out long ft) && Uptime.Ms - ft < 60000) return null;
            if (thumbLoading.Add(id)) _ = LoadThumb(id);
            return null;
        }

        async Task LoadThumb(string id)
        {
            try
            {
                string url = (Cfg("youtube", "thumbUrl") ?? "https://i.ytimg.com/vi/%ID%/mqdefault.jpg").Replace("%ID%", Esc(id));
                byte[] bytes;
                using (var cts = new CancellationTokenSource(15000))
                using (var resp = await Net.Get(url, cts.Token))
                {
                    if (!resp.IsSuccessStatusCode) { thumbFailed[id] = Uptime.Ms; return; }
                    bytes = await resp.Content.ReadAsByteArrayAsync();
                }
                Image img;
                using (var ms = new MemoryStream(bytes))
                using (var tmp = Image.FromStream(ms)) img = new Bitmap(tmp);
                if (thumbs.Count > 300)
                    foreach (var k in thumbs.Keys.Take(100).ToList()) { thumbs[k].Dispose(); thumbs.Remove(k); }
                thumbs[id] = img;
                Invalidate();
            }
            catch { thumbFailed[id] = Uptime.Ms; }
            finally { thumbLoading.Remove(id); }
        }

        static readonly StringFormat VideoTitleFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord };

        /// <summary>Video kutusu: üstte kapak resmi, altında iki satır başlık.</summary>
        void DrawVideoItem(Graphics g, Btn b)
        {
            var r = b.Rect;
            bool hot = dwell.Current == b && b.Enabled;
            Color fill = ParseColor(b.Color ?? "#1E2328");
            if (hot) fill = Lighten(fill, 0.12f);
            using (var path = Rounded(r, Math.Min(22, Math.Min(r.Width, r.Height) * 0.12f)))
            using (var br = new SolidBrush(fill)) g.FillPath(br, path);
            float pad = Math.Max(6, Math.Min(12, r.Width * 0.03f));
            float titleH = Math.Max(36, r.Height * 0.28f);
            var area = new RectangleF(r.X + pad, r.Y + pad, r.Width - 2 * pad, r.Height - titleH - 2 * pad);
            float iw = area.Width, ih = iw * 9 / 16;
            if (ih > area.Height) { ih = area.Height; iw = ih * 16 / 9; }
            var ir = new RectangleF(area.X + (area.Width - iw) / 2, area.Y + (area.Height - ih) / 2, iw, ih);
            var img = ThumbImage(b.Thumb);
            if (img != null)
            {
                var st = g.Save();
                using (var clipPath = Rounded(ir, 10)) g.SetClip(clipPath, CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(img, ir);
                g.Restore(st);
            }
            else
            {
                using (var p = Rounded(ir, 10)) using (var br = new SolidBrush(Color.FromArgb(48, 54, 61))) g.FillPath(br, p);
                DrawCenteredText(g, "▶", ir, Color.FromArgb(110, 255, 255, 255), ir.Height * 0.4f);
            }
            var tr = new RectangleF(r.X + pad + 4, ir.Bottom + 6, r.Width - 2 * pad - 8, r.Bottom - ir.Bottom - pad - 6);
            int px = (int)(Math.Max(14, Math.Min(tr.Height * 0.4f, 28)) * S.FontScale);
            using (var br = new SolidBrush(Color.FromArgb(240, 240, 240))) g.DrawString(b.Label, F(px), br, tr, VideoTitleFmt);
            if (hot) DrawHighlight(g, b);
        }
    }
}
