using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;

namespace GozIletisim.Core
{
    public class NewsSource { public string Name, Url; }

    public class NewsItem
    {
        public string Title, Link, Summary;
        public DateTime? Date;
    }

    /// <summary>RSS / Atom / RDF haber akışlarını okur, haber sayfasından düz metni çıkarır.</summary>
    public static class News
    {
        public static List<NewsSource> LoadSources(string path)
        {
            var list = new List<NewsSource>();
            if (!File.Exists(path)) return list;
            var root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path));
            foreach (var o in root.Arr("sources") ?? new List<object>())
            {
                var d = (Dictionary<string, object>)o;
                if (d.Bool("enabled", true) && !string.IsNullOrEmpty(d.Str("url")))
                    list.Add(new NewsSource { Name = d.Str("name", d.Str("url")), Url = d.Str("url") });
            }
            return list;
        }

        public static async Task<List<NewsItem>> FetchFeed(string url)
        {
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20)))
            using (var resp = await Net.Get(url, cts.Token).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                return ParseFeed(await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
            }
        }

        /// <summary>RSS 2.0, RSS 1.0 (RDF) ve Atom'u ad alanından bağımsız okur.</summary>
        public static List<NewsItem> ParseFeed(byte[] bytes)
        {
            var doc = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using (var ms = new MemoryStream(bytes))
            using (var xr = XmlReader.Create(ms, settings))
                doc.Load(xr);

            var items = new List<NewsItem>();
            var nodes = doc.SelectNodes("//*[local-name()='item' or local-name()='entry']");
            foreach (XmlNode n in nodes)
            {
                string title = Clean(Child(n, "title"));
                if (title.Length == 0) continue;
                string link = Child(n, "link");
                if (string.IsNullOrWhiteSpace(link))
                {
                    // Atom: <link rel="alternate" href="..."/>
                    foreach (XmlNode l in n.ChildNodes)
                        if (l.LocalName == "link" && l.Attributes?["href"] != null &&
                            (l.Attributes["rel"] == null || l.Attributes["rel"].Value == "alternate"))
                        { link = l.Attributes["href"].Value; break; }
                }
                if (string.IsNullOrWhiteSpace(link)) link = Child(n, "guid");
                string summary = Clean(Child(n, "description") ?? Child(n, "summary") ?? Child(n, "content") ?? "");
                DateTime? date = null;
                string ds = Child(n, "pubDate") ?? Child(n, "updated") ?? Child(n, "published") ?? Child(n, "date");
                if (ds != null && DateTime.TryParse(ds.Replace(" GMT", " +0000").Replace(" UT", " +0000"),
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var dt)) date = dt;
                items.Add(new NewsItem { Title = title, Link = (link ?? "").Trim(), Summary = summary, Date = date });
            }
            return items;
        }

        static string Child(XmlNode n, string local)
        {
            foreach (XmlNode c in n.ChildNodes)
                if (c.LocalName == local) return c.InnerText;
            return null;
        }

        /// <summary>HTML etiketlerini ve karakter kodlarını temizler.</summary>
        public static string Clean(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string s = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<br\s*/?>", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", " ");
            s = WebUtility.HtmlDecode(WebUtility.HtmlDecode(s));
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        public static async Task<List<string>> FetchArticle(string url)
        {
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20)))
            using (var resp = await Net.Get(url, cts.Token).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                string charset = resp.Content.Headers.ContentType?.CharSet;
                return ExtractParagraphs(Decode(bytes, charset));
            }
        }

        public static string Decode(byte[] bytes, string charset)
        {
            Encoding enc = null;
            if (string.IsNullOrEmpty(charset))
            {
                // <meta charset="..."> ya da http-equiv
                string head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
                var m = Regex.Match(head, @"charset\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase);
                if (m.Success) charset = m.Groups[1].Value;
            }
            try { if (!string.IsNullOrEmpty(charset)) enc = Encoding.GetEncoding(charset.Trim('"')); } catch { }
            return (enc ?? Encoding.UTF8).GetString(bytes);
        }

        static readonly string[] Junk = { "abone ol", "©", "tüm hakları", "çerez", "cookie", "reklam", "bizi takip", "whatsapp kanal", "google news", "e-bülten", "giriş yap" };

        /// <summary>Haber sayfasından okunacak paragrafları çıkarır (menü, reklam vb. atılır).</summary>
        public static List<string> ExtractParagraphs(string html)
        {
            const RegexOptions O = RegexOptions.Singleline | RegexOptions.IgnoreCase;
            string body = html;
            var art = Regex.Match(html, @"<article[^>]*>(.*?)</article>", O);
            if (art.Success && Regex.Matches(art.Groups[1].Value, "<p[ >]", RegexOptions.IgnoreCase).Count >= 2) body = art.Groups[1].Value;
            body = Regex.Replace(body, @"<(script|style|nav|footer|header|aside|figure|form|noscript)[^>]*>.*?</\1>", " ", O);
            var paras = Paragraphs(body, 40);
            if (paras.Count < 2) paras = Paragraphs(Regex.Replace(html, @"<(script|style|nav|footer|header|aside|form|noscript)[^>]*>.*?</\1>", " ", O), 30);

            // Birçok haber sitesi metni <p> yerine sayfaya gömülü JSON-LD "articleBody" alanında verir.
            if (paras.Sum(p => p.Length) < 400)
            {
                string ld = ArticleBodyFromJsonLd(html);
                if (ld != null && ld.Length > paras.Sum(p => p.Length)) paras = SplitText(ld);
            }
            // son çare: sayfanın kendi açıklaması
            if (paras.Count == 0)
            {
                var m = Regex.Match(html, @"<meta[^>]+(?:property|name)\s*=\s*[""'](?:og:description|description)[""'][^>]*content\s*=\s*[""']([^""']+)", RegexOptions.IgnoreCase);
                if (m.Success) { string t = Clean(m.Groups[1].Value); if (t.Length >= 40) paras.Add(t); }
            }
            return paras;
        }

        static List<string> Paragraphs(string body, int minLen)
        {
            var paras = new List<string>();
            foreach (Match m in Regex.Matches(body, @"<p[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                string t = Clean(m.Groups[1].Value);
                if (t.Length < minLen) continue;
                string low = t.ToLowerInvariant();
                if (Junk.Any(j => low.Contains(j))) continue;
                if (paras.Contains(t)) continue;
                paras.Add(t);
                if (paras.Count >= 60) break;
            }
            return paras;
        }

        /// <summary>&lt;script type="application/ld+json"&gt; içindeki en uzun "articleBody".</summary>
        static string ArticleBodyFromJsonLd(string html)
        {
            string best = null;
            foreach (Match m in Regex.Matches(html, @"<script[^>]+application/ld\+json[^>]*>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                object root;
                try { root = Json.Parse(m.Groups[1].Value.Trim()); } catch { continue; }
                foreach (var s in FindKey(root, "articleBody", 0))
                {
                    string t = Clean(s);
                    if (best == null || t.Length > best.Length) best = t;
                }
            }
            return best;
        }

        static IEnumerable<string> FindKey(object o, string key, int depth)
        {
            if (depth > 8) yield break;
            if (o is Dictionary<string, object> d)
            {
                foreach (var kv in d)
                {
                    if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value is string s) yield return s;
                    else foreach (var x in FindKey(kv.Value, key, depth + 1)) yield return x;
                }
            }
            else if (o is List<object> l)
                foreach (var it in l) foreach (var x in FindKey(it, key, depth + 1)) yield return x;
        }

        /// <summary>Paragrafsız uzun metni okunabilir parçalara (3-4 cümle) böler.</summary>
        static List<string> SplitText(string t)
        {
            var parts = new List<string>();
            var sentences = Regex.Split(t, @"(?<=[.!?…])\s+(?=[A-ZÇĞİÖŞÜ0-9""“])");
            var sb = new StringBuilder();
            foreach (var s in sentences)
            {
                sb.Append(s).Append(' ');
                if (sb.Length > 320) { parts.Add(sb.ToString().Trim()); sb.Clear(); }
                if (parts.Count >= 60) break;
            }
            if (sb.Length > 0 && parts.Count < 60) parts.Add(sb.ToString().Trim());
            return parts.Where(p => p.Length > 0).ToList();
        }
    }

    /// <summary>Tek, paylaşılan HTTP istemcisi (TLS 1.2 açık).</summary>
    public static class Net
    {
        static readonly Lazy<HttpClient> client = new Lazy<HttpClient>(Create, true);   // iş parçacığı güvenli, tek örnek
        public static HttpClient Client => client.Value;

        /// <summary>GET; .NET Framework'ün kendisi izlemediği 308 (kalıcı) yönlendirmeleri de izler (NTV akışları böyle).</summary>
        public static async Task<HttpResponseMessage> Get(string url, System.Threading.CancellationToken ct)
        {
            var uri = new Uri(url);
            for (int hop = 0; ; hop++)
            {
                var resp = await Client.GetAsync(uri, ct).ConfigureAwait(false);
                int code = (int)resp.StatusCode;
                if ((code == 307 || code == 308 || code == 301 || code == 302) && hop < 5 && resp.Headers.Location != null)
                {
                    var next = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location : new Uri(uri, resp.Headers.Location);
                    resp.Dispose();
                    uri = next;
                    continue;
                }
                return resp;
            }
        }

        static HttpClient Create()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; }
            catch { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            // .NET Framework aynı sunucuya varsayılan olarak yalnız 2 bağlantı açar: ses indirmeleri sürerken
            // özet / cümle isteği sırada bekleyip "gecikti" hatasına düşüyordu.
            if (ServicePointManager.DefaultConnectionLimit < 16) ServicePointManager.DefaultConnectionLimit = 16;
            // POST'ta "100-continue" beklemesi her istek başına ~350 ms boşa gider
            ServicePointManager.Expect100Continue = false;
            // uzun açık kalan bağlantılar internet değişince (modem yeniden başlayınca) ölü kalmasın
            try { ServicePointManager.FindServicePoint(new Uri("https://api.openai.com/")).ConnectionLeaseTimeout = 120000; } catch { }
            ServicePointManager.DnsRefreshTimeout = 120000;
            var h = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            // Süre sınırını her çağrı kendi CancellationToken'ı ile koyar (haber 20 sn, yapay zekâ 45-60 sn).
            var c = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(120) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 GozIletisim");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("tr-TR,tr;q=0.9,en;q=0.5");
            return c;
        }
    }
}
