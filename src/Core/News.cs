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
            using (var resp = await Net.Client.GetAsync(url, cts.Token).ConfigureAwait(false))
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
            using (var resp = await Net.Client.GetAsync(url, cts.Token).ConfigureAwait(false))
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
            string body = html;
            var art = Regex.Match(html, @"<article[^>]*>(.*?)</article>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (art.Success && Regex.Matches(art.Groups[1].Value, "<p[ >]", RegexOptions.IgnoreCase).Count >= 2) body = art.Groups[1].Value;
            body = Regex.Replace(body, @"<(script|style|nav|footer|header|aside|figure|form)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            var paras = new List<string>();
            foreach (Match m in Regex.Matches(body, @"<p[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                string t = Clean(m.Groups[1].Value);
                if (t.Length < 40) continue;
                string low = t.ToLowerInvariant();
                if (Junk.Any(j => low.Contains(j))) continue;
                if (paras.Count > 0 && paras[paras.Count - 1] == t) continue;
                paras.Add(t);
                if (paras.Count >= 60) break;
            }
            return paras;
        }
    }

    /// <summary>Tek, paylaşılan HTTP istemcisi (TLS 1.2 açık).</summary>
    public static class Net
    {
        static HttpClient client;
        public static HttpClient Client
        {
            get
            {
                if (client == null)
                {
                    try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; }
                    catch { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
                    var h = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
                    // Süre sınırını her çağrı kendi CancellationToken'ı ile koyar (haber 20 sn, yapay zekâ 45-60 sn).
                    // Burada 20 sn olunca uzun haber özetleri hep "gecikti" diye kesiliyordu.
                    client = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(120) };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) GozIletisim/0.6");
                }
                return client;
            }
        }
    }
}
