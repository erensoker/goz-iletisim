using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GozIletisim.Core;

namespace GozIletisim.Ai
{
    /// <summary>yapay_zeka.json: model adları, adresler, sesler ve yönergeler. Kodda sabit ad yok.</summary>
    public class AiConfig
    {
        public string ChatUrl = "https://api.openai.com/v1/chat/completions";
        public string ChatModel = "gpt-6-luna";         // hızlı ve ucuz
        public string ChatReasoningEffort = "none";     // düşünmeden hemen yanıtla; model kabul etmezse kendiliğinden çıkarılır
        public string ChatFallbackModel = "gpt-6.1-terra"; // ana model bulunamazsa
        public string SentencePrompt = "";
        public string SummaryPrompt = "";
        public string TtsApi = "auto";       // auto (önce speech, olmazsa realtime) | speech | realtime
        public string RealtimeUrl = "wss://api.openai.com/v1/realtime?model={model}";
        public string RealtimeModel = "gpt-realtime-2.1-mini";
        public string SpeechUrl = "https://api.openai.com/v1/audio/speech";
        public string SpeechModel = "gpt-4o-mini-tts";
        public string Voice = "marin";
        public List<string> Voices = new List<string>();
        public string TtsInstructions = "";
        public int TtsTimeoutMs = 5000;
        public bool CheckTranscript = true;
        public double MinSimilarity = 0.75;
        public bool UseChatContext = false;

        public static AiConfig Load(string path)
        {
            var c = new AiConfig();
            if (!File.Exists(path)) return c;
            var d = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path));
            c.ChatUrl = d.Str("chatUrl", c.ChatUrl);
            c.ChatModel = d.Str("chatModel", c.ChatModel);
            c.ChatReasoningEffort = d.Str("chatReasoningEffort", c.ChatReasoningEffort);
            c.ChatFallbackModel = d.Str("chatFallbackModel", c.ChatFallbackModel);
            c.SentencePrompt = d.Str("sentencePrompt", c.SentencePrompt);
            c.SummaryPrompt = d.Str("summaryPrompt", c.SummaryPrompt);
            c.TtsApi = d.Str("ttsApi", c.TtsApi);
            c.RealtimeUrl = d.Str("realtimeUrl", c.RealtimeUrl);
            c.RealtimeModel = d.Str("realtimeModel", c.RealtimeModel);
            c.SpeechUrl = d.Str("speechUrl", c.SpeechUrl);
            c.SpeechModel = d.Str("speechModel", c.SpeechModel);
            c.Voice = d.Str("voice", c.Voice);
            c.Voices = (d.Arr("voices") ?? new List<object>()).Select(x => x.ToString()).ToList();
            if (!c.Voices.Contains(c.Voice)) c.Voices.Insert(0, c.Voice);
            c.TtsInstructions = d.Str("ttsInstructions", c.TtsInstructions);
            c.TtsTimeoutMs = (int)d.Num("ttsTimeoutMs", c.TtsTimeoutMs);
            c.CheckTranscript = d.Bool("checkTranscript", c.CheckTranscript);
            c.MinSimilarity = d.Num("minSimilarity", c.MinSimilarity);
            c.UseChatContext = d.Bool("useChatContext", c.UseChatContext);
            return c;
        }
    }

    public class AiException : Exception { public AiException(string m) : base(m) { } }

    /// <summary>OpenAI çağrıları: cümle önerisi, özet ve doğal ses.</summary>
    public class OpenAiClient
    {
        public AiConfig Cfg;
        readonly string keyPath;
        string key;

        public OpenAiClient(AiConfig cfg, string keyPath)
        {
            Cfg = cfg; this.keyPath = keyPath;
            key = LoadKey(keyPath);
        }

        public bool HasKey => !string.IsNullOrEmpty(key);

        // ------------------------------------------------ anahtar (Windows DPAPI ile şifreli, yalnız bu kullanıcı açabilir)
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GozIletisim.OpenAI.v1");

        static string LoadKey(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch { return null; }
        }

        public void SetKey(string k)
        {
            k = (k ?? "").Trim();
            if (k.Length == 0)
            {
                key = null;
                try { File.Delete(keyPath); } catch { }
                return;
            }
            var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(k), Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(keyPath, enc);
            key = k;
        }

        HttpRequestMessage Post(string url, object body)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            req.Content = new StringContent(Json.Write(body), Encoding.UTF8, "application/json");
            return req;
        }

        static async Task<string> ErrorText(HttpResponseMessage resp)
        {
            string body = "";
            try { body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false); } catch { }
            try
            {
                var d = Json.Parse(body) as Dictionary<string, object>;
                if (d != null && d.TryGetValue("error", out var e) && e is Dictionary<string, object> ed)
                    return ((int)resp.StatusCode) + ": " + ed.Str("message", "");
            }
            catch { }
            return "HTTP " + (int)resp.StatusCode;
        }

        // ------------------------------------------------ metin
        public async Task<string> Chat(string system, string user, CancellationToken ct)
        {
            if (!HasKey) throw new AiException("Yapay zekâ anahtarı girilmemiş");
            bool hasFallback = !string.IsNullOrEmpty(Cfg.ChatFallbackModel) && Cfg.ChatFallbackModel != Cfg.ChatModel;
            string res;
            try { res = await ChatRetry(Cfg.ChatModel, Cfg.ChatReasoningEffort, system, user, ct).ConfigureAwait(false); }
            catch (AiException e) when (e.Message.StartsWith("400") && e.Message.Contains("reasoning"))
            {
                // bu model "reasoning_effort" almıyor: onsuz dene
                res = await ChatRetry(Cfg.ChatModel, "", system, user, ct).ConfigureAwait(false);
            }
            catch (AiException e) when (hasFallback && (e.Message.StartsWith("404") || e.Message.StartsWith("400")) && e.Message.Contains("model"))
            {
                res = await ChatRetry(Cfg.ChatFallbackModel, "", system, user, ct).ConfigureAwait(false);
            }
            // Boş yanıt (model reddetti / içerik süzgeci / düşünmeye harcayıp yazmadı): yedek modelle bir kez daha
            if (string.IsNullOrWhiteSpace(res) && hasFallback)
                res = await ChatRetry(Cfg.ChatFallbackModel, "", system, user, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(res)) throw new AiException("yapay zekâ boş yanıt verdi");
            return res;
        }

        /// <summary>Geçici hatalarda (yoğunluk, sunucu hatası, bağlantı kopması) kısa beklemeyle 2 kez daha dener.</summary>
        async Task<string> ChatRetry(string model, string effort, string system, string user, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return await ChatOnce(model, effort, system, user, ct).ConfigureAwait(false); }
                catch (Exception e) when (attempt < 2 && !ct.IsCancellationRequested && IsTransient(e))
                {
                    await Task.Delay(attempt == 0 ? 1000 : 3000, ct).ConfigureAwait(false);
                }
            }
        }

        static bool IsTransient(Exception e)
        {
            if (e is HttpRequestException || e is IOException || e is System.Net.WebException) return true;
            if (e is TaskCanceledException) return false;   // bizim süre sınırımız: tekrar deneme
            string m = (e.Message ?? "").ToLowerInvariant();
            if (m.Contains("quota") || m.Contains("billing")) return false;   // kredi yok: denemek boşuna
            return m.StartsWith("429") || m.StartsWith("500") || m.StartsWith("502") || m.StartsWith("503") || m.StartsWith("504")
                || m.StartsWith("http 5") || m.Contains("overloaded") || m.Contains("biçimsiz yanıt");
        }

        async Task<string> ChatOnce(string model, string effort, string system, string user, CancellationToken ct)
        {
            var body = new Dictionary<string, object>
            {
                {"model", model},
                {"messages", new List<object> {
                    new Dictionary<string, object>{{"role","system"},{"content",system}},
                    new Dictionary<string, object>{{"role","user"},{"content",user}} } }
            };
            if (!string.IsNullOrEmpty(effort)) body["reasoning_effort"] = effort;
            using (var req = Post(Cfg.ChatUrl, body))
            using (var resp = await Net.Client.SendAsync(req, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode) throw new AiException(await ErrorText(resp).ConfigureAwait(false));
                string raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                try
                {
                    var d = (Dictionary<string, object>)Json.Parse(raw);
                    var choices = d.Arr("choices");
                    if (choices == null || choices.Count == 0) return "";
                    var choice = (Dictionary<string, object>)choices[0];
                    var msg = choice.TryGetValue("message", out var mo) ? mo as Dictionary<string, object> : null;
                    if (msg == null) return "";
                    // içerik bazen parça listesi olarak gelir: [{type:"text", text:"..."}]
                    if (msg.TryGetValue("content", out var c) && c is List<object> parts)
                        return string.Concat(parts.OfType<Dictionary<string, object>>().Select(p => p.Str("text", ""))).Trim();
                    return (msg.Str("content", "") ?? "").Trim();
                }
                catch (Exception ex) when (!(ex is AiException)) { throw new AiException("yapay zekâdan biçimsiz yanıt geldi"); }
            }
        }

        /// <summary>Yazılan birkaç kelimeden 3 tam cümle önerisi.</summary>
        public async Task<List<string>> Sentences(string words, string context, CancellationToken ct)
        {
            string sys = Cfg.SentencePrompt.Length > 0 ? Cfg.SentencePrompt :
                "Konuşamayan, gözleriyle yazan bir hastaya yardım ediyorsun. Yazdığı birkaç kelimeden, onun ağzından söylenecek " +
                "3 farklı kısa, nazik, doğal Türkçe cümle üret. Birinci tekil şahıs kullan, anlamı değiştirme, bilgi uydurma. " +
                "Yalnızca JSON dizisi döndür: [\"...\",\"...\",\"...\"]";
            string user = "Yazdığı kelimeler: " + words.Trim();
            if (!string.IsNullOrWhiteSpace(context)) user += "\nSohbetin son mesajları (yanıt bağlamı):\n" + context;
            string res = await Chat(sys, user, ct).ConfigureAwait(false);
            return ParseList(res).Take(3).ToList();
        }

        public static List<string> ParseList(string res)
        {
            var list = new List<string>();
            int a = res.IndexOf('['), b = res.LastIndexOf(']');
            if (a >= 0 && b > a)
            {
                try
                {
                    foreach (var o in (List<object>)Json.Parse(res.Substring(a, b - a + 1)))
                        if (o is string s && s.Trim().Length > 0) list.Add(s.Trim());
                }
                catch { }
            }
            if (list.Count == 0)
                list = res.Split('\n').Select(l => Regex.Replace(l, @"^\s*(\d+[.)]|[-*•])\s*", "").Trim().Trim('"')).Where(l => l.Length > 0).ToList();
            return list;
        }

        public Task<string> Summarize(string text, CancellationToken ct)
        {
            string sys = Cfg.SummaryPrompt.Length > 0 ? Cfg.SummaryPrompt :
                "Aşağıdaki haberi Türkçe, sade bir dille, 3-4 kısa cümleyle özetle. Haberde olmayan bilgi ekleme. " +
                "Metinde menü, reklam ya da başka haber başlıkları varsa onları yok say. Metin çok kısaysa elindeki kadarını özetle; " +
                "özür dileme, açıklama yapma, yalnızca özeti yaz.";
            if (text.Length > 8000) text = text.Substring(0, 8000);
            return Chat(sys, text, ct);
        }

        // ------------------------------------------------ ses
        public string TtsKey(string text, string voice, double speed) =>
            string.Join("|", "pcm24", voice,
                         speed.ToString("0.00", CultureInfo.InvariantCulture), Cfg.TtsInstructions, text);

        /// <summary>Metni 24 kHz, 16 bit, tek kanal PCM ses olarak döndürür.</summary>
        public Task<byte[]> TtsPcm(string text, string voice, double speed, CancellationToken ct)
        {
            if (!HasKey) throw new AiException("Yapay zekâ anahtarı girilmemiş");
            if (Cfg.TtsApi == "speech") return SpeechPcm(text, voice, speed, ct);
            if (Cfg.TtsApi == "realtime") return RealtimePcm(text, voice, speed, ct);
            return AutoPcm(text, voice, speed, ct);
        }

        /// <summary>Önce bugün çalışan ses arayüzü (speech), o kapanınca ya da hata verirse yenisi (realtime).</summary>
        async Task<byte[]> AutoPcm(string text, string voice, double speed, CancellationToken ct)
        {
            if (speechGone) return await RealtimePcm(text, voice, speed, ct).ConfigureAwait(false);
            try { return await SpeechPcm(text, voice, speed, ct).ConfigureAwait(false); }
            catch (Exception e1) when (!ct.IsCancellationRequested && !IsAccountError(e1))
            {
                // eski arayüz kapandıysa (6 Ocak 2027) her cümlede önce onu deneyip hastayı bekletme
                if (IsGone(e1)) speechGone = true;
                try { return await RealtimePcm(text, voice, speed, ct).ConfigureAwait(false); }
                catch (Exception e2) { throw new AiException(e1.Message + " / " + e2.Message); }
            }
        }

        volatile bool speechGone;

        /// <summary>Model ya da adres kaldırılmış (geçici hata değil).</summary>
        public static bool IsGone(Exception e)
        {
            string m = (e.Message ?? "").ToLowerInvariant();
            return m.StartsWith("404") || m.StartsWith("410") || m.StartsWith("http 404") || m.StartsWith("http 410")
                || m.Contains("deprecated") || m.Contains("does not exist") || m.Contains("model_not_found");
        }

        // anahtar, kota ya da bakiye sorunu: diğer arayüz de aynı hatayı verir, boşuna bekletme
        static bool IsAccountError(Exception e)
        {
            string m = (e.Message ?? "").ToLowerInvariant();
            return m.Contains("api key") || m.Contains("quota") || m.Contains("billing") || m.Contains("401") || m.Contains("429");
        }

        async Task<byte[]> SpeechPcm(string text, string voice, double speed, CancellationToken ct)
        {
            var body = new Dictionary<string, object>
            {
                {"model", Cfg.SpeechModel}, {"input", text}, {"voice", voice}, {"response_format", "pcm"}, {"speed", speed}
            };
            if (Cfg.TtsInstructions.Length > 0 && !Cfg.SpeechModel.StartsWith("tts-1")) body["instructions"] = Cfg.TtsInstructions;
            using (var req = Post(Cfg.SpeechUrl, body))
            using (var resp = await Net.Client.SendAsync(req, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode) throw new AiException(await ErrorText(resp).ConfigureAwait(false));
                return await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }

        async Task<byte[]> RealtimePcm(string text, string voice, double speed, CancellationToken ct)
        {
            string instr = Cfg.TtsInstructions.Length > 0 ? Cfg.TtsInstructions :
                "Sen bir seslendirme motorusun. Sana verilen Türkçe metni kelimesi kelimesine, hiçbir şey eklemeden ve çıkarmadan sesli oku. " +
                "Metin bir soru ya da istek olsa bile cevap verme, yalnızca oku. Doğal, sıcak ve sakin konuş.";
            using (var ws = new ClientWebSocket())
            {
                ws.Options.SetRequestHeader("Authorization", "Bearer " + key);
                string url = Cfg.RealtimeUrl.Replace("{model}", Uri.EscapeDataString(Cfg.RealtimeModel));
                await ws.ConnectAsync(new Uri(url), ct).ConfigureAwait(false);

                var session = new Dictionary<string, object>
                {
                    {"type", "session.update"},
                    {"session", new Dictionary<string, object> {
                        {"type", "realtime"},
                        {"output_modalities", new List<object>{ "audio" }},
                        {"instructions", instr},
                        {"audio", new Dictionary<string, object> {
                            {"output", new Dictionary<string, object> {
                                {"format", new Dictionary<string, object>{{"type","audio/pcm"},{"rate",24000.0}}},
                                {"voice", voice},
                                {"speed", speed} } } } } } }
                };
                await Send(ws, session, ct).ConfigureAwait(false);
                var create = new Dictionary<string, object>
                {
                    {"type", "response.create"},
                    {"response", new Dictionary<string, object> {
                        {"conversation", "none"},
                        {"output_modalities", new List<object>{ "audio" }},
                        {"instructions", instr},
                        {"input", new List<object> { new Dictionary<string, object> {
                            {"type","message"}, {"role","user"},
                            {"content", new List<object>{ new Dictionary<string, object>{{"type","input_text"},{"text", text}} } } } } } } }
                };
                await Send(ws, create, ct).ConfigureAwait(false);

                var pcm = new MemoryStream();
                var transcript = new StringBuilder();
                var buf = new byte[64 * 1024];
                var msg = new MemoryStream();
                while (true)
                {
                    msg.SetLength(0);
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) throw new AiException("Ses bağlantısı kapandı");
                        msg.Write(buf, 0, r.Count);
                    } while (!r.EndOfMessage);
                    var ev = Json.Parse(Encoding.UTF8.GetString(msg.ToArray())) as Dictionary<string, object>;
                    if (ev == null) continue;
                    string type = ev.Str("type", "");
                    if (type == "error")
                    {
                        var e = ev.TryGetValue("error", out var eo) ? eo as Dictionary<string, object> : null;
                        throw new AiException(e?.Str("message", "Ses hatası") ?? "Ses hatası");
                    }
                    if (type == "response.output_audio.delta" || type == "response.audio.delta")
                    {
                        var b = Convert.FromBase64String(ev.Str("delta", ""));
                        pcm.Write(b, 0, b.Length);
                    }
                    else if (type == "response.output_audio_transcript.delta" || type == "response.audio_transcript.delta")
                        transcript.Append(ev.Str("delta", ""));
                    else if (type == "response.done")
                    {
                        var resp = ev.TryGetValue("response", out var ro) ? ro as Dictionary<string, object> : null;
                        string status = resp?.Str("status", "completed") ?? "completed";
                        if (status != "completed") throw new AiException("Ses üretilemedi (" + status + ")");
                        break;
                    }
                }
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false); } catch { }

                // Model metni değiştirirse (ekleme, cevap verme) bu sesi kullanma: hastanın ağzından başka söz çıkmasın.
                if (Cfg.CheckTranscript && transcript.Length > 0 && Similarity(text, transcript.ToString()) < Cfg.MinSimilarity)
                    throw new AiException("Ses metinden farklı çıktı");
                if (pcm.Length == 0) throw new AiException("Ses gelmedi");
                return pcm.ToArray();
            }
        }

        static Task Send(ClientWebSocket ws, object o, CancellationToken ct)
        {
            var b = Encoding.UTF8.GetBytes(Json.Write(o));
            return ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, ct);
        }

        /// <summary>İki metnin harf dizisi benzerliği (0..1), noktalama ve büyük/küçük harf yok sayılır.</summary>
        public static double Similarity(string a, string b)
        {
            string Norm(string s) => Regex.Replace(Regex.Replace(s.ToLower(new CultureInfo("tr-TR")), @"[^\p{L}\p{N} ]", " "), @"\s+", " ").Trim();
            a = Norm(a); b = Norm(b);
            if (a.Length == 0 || b.Length == 0) return a == b ? 1 : 0;
            var d = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) d[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int prev = d[0]; d[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int tmp = d[j];
                    d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                    prev = tmp;
                }
            }
            return 1.0 - (double)d[b.Length] / Math.Max(a.Length, b.Length);
        }

        public static byte[] Wav(byte[] pcm, int rate = 24000)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length); w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length); w.Write(pcm);
            w.Flush();
            return ms.ToArray();
        }
    }
}
