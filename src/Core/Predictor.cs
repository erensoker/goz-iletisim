using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GozIletisim.Core
{
    /// <summary>
    /// Türkçe kelime tahmini. Hazır sıklık listesiyle başlar, hastanın kullandığı kelimeleri
    /// ve kelime ikililerini (ör. "su istiyorum") öğrenir. Hastanın kelimeleri hazır listenin
    /// her zaman önüne geçer; yakın zamanda kullanılanlar biraz daha öne çıkar.
    /// Öğrenilenler ogrenilen_kelimeler.json dosyasında tutulur.
    /// </summary>
    public class Predictor
    {
        static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

        readonly Dictionary<string, double> baseScore = new Dictionary<string, double>();
        readonly Dictionary<string, UserWord> user = new Dictionary<string, UserWord>();
        readonly Dictionary<string, int> pairs = new Dictionary<string, int>(); // "önceki sonraki" -> sayı
        readonly string learnedPath;
        List<KeyValuePair<string, double>> baseSorted;

        class UserWord { public int Count; public long Last; }

        public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public Predictor(string baseWordsPath, string learnedPath)
        {
            this.learnedPath = learnedPath;
            if (File.Exists(baseWordsPath))
            {
                var lines = File.ReadAllLines(baseWordsPath, Encoding.UTF8).Where(l => l.Trim().Length > 0 && !l.StartsWith("#")).ToList();
                for (int i = 0; i < lines.Count; i++)
                {
                    var p = lines[i].Split('\t');
                    string w = Norm(p[0]);
                    double c = p.Length > 1 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : lines.Count - i;
                    if (w.Length > 0 && !baseScore.ContainsKey(w)) baseScore[w] = Math.Log10(c + 1); // ~0..7
                }
            }
            baseSorted = baseScore.OrderByDescending(kv => kv.Value).ToList();
            LoadLearned();
        }

        public static string Norm(string w) => (w ?? "").Trim().ToLower(Tr);

        // ---------------- öneri ----------------
        double UserScore(UserWord u)
        {
            double ageDays = Math.Max(0, (Now() - u.Last) / 86400.0);
            double recency = 3.0 * Math.Exp(-ageDays / 7.0);       // son günlerde kullanılan biraz öne
            return 10 + 3 * Math.Log(1 + u.Count, 2) + recency;     // 10: hazır listenin (en çok ~7) üstü
        }

        double Score(string w, string prev)
        {
            double s = baseScore.TryGetValue(w, out var b) ? b : 0;
            if (user.TryGetValue(w, out var u)) s = Math.Max(s, UserScore(u));
            if (prev != null && pairs.TryGetValue(prev + " " + w, out int pc)) s += 6 + 3 * Math.Log(1 + pc, 2);
            return s;
        }

        public static void Split(string text, out string prev, out string partial)
        {
            text = text ?? "";
            var words = text.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            bool endsWithSpace = text.Length == 0 || text.EndsWith(" ") || text.EndsWith("\n");
            partial = endsWithSpace ? "" : Norm(words.LastOrDefault());
            int prevIdx = endsWithSpace ? words.Length - 1 : words.Length - 2;
            // Learn kelimeleri noktalamadan ayırarak öğrenir: "istiyorum," da "istiyorum" olarak aransın
            prev = prevIdx >= 0 ? Norm(words[prevIdx]).Trim(',', '.', '?', '!', ';', ':') : null;
            if (prev != null && prev.Length == 0) prev = null;
        }

        public List<string> Suggest(string text, int n)
        {
            Split(text, out string prev, out string partial);
            var cands = new HashSet<string>();

            if (partial.Length == 0)
            {
                // yeni kelime: önce bu kelimeden sonra hastanın kullandıkları, sonra en çok kullandıkları
                if (prev != null)
                    foreach (var kv in pairs) if (kv.Key.StartsWith(prev + " ", StringComparison.Ordinal)) cands.Add(kv.Key.Substring(prev.Length + 1));
                foreach (var w in user.OrderByDescending(kv => UserScore(kv.Value)).Take(n * 3)) cands.Add(w.Key);
                foreach (var kv in baseSorted.Take(n * 3)) cands.Add(kv.Key);
            }
            else
            {
                foreach (var w in user.Keys) if (w.StartsWith(partial, StringComparison.Ordinal) && w != partial) cands.Add(w);
                foreach (var kv in baseSorted)
                {
                    if (kv.Key.StartsWith(partial, StringComparison.Ordinal) && kv.Key != partial) cands.Add(kv.Key);
                    if (cands.Count > 400) break;
                }
            }
            return cands.OrderByDescending(w => Score(w, prev)).ThenBy(w => w.Length).Take(n).ToList();
        }

        /// <summary>Seçilen öneriyi metne uygular: yarım kelimeyi tamamlar ve boşluk ekler.</summary>
        public static string Apply(string text, string word)
        {
            text = text ?? "";
            int i = text.Length;
            while (i > 0 && text[i - 1] != ' ' && text[i - 1] != '\n') i--;
            return text.Substring(0, i) + word + " ";
        }

        // ---------------- öğrenme ----------------
        public void Learn(string sentence)
        {
            var words = sentence.Split(new[] { ' ', '\t', '\n', ',', '.', '?', '!', ';', ':' }, StringSplitOptions.RemoveEmptyEntries)
                                .Select(Norm).Where(w => w.Length > 0).ToList();
            long now = Now();
            for (int i = 0; i < words.Count; i++)
            {
                string w = words[i];
                if (!user.TryGetValue(w, out var u)) user[w] = u = new UserWord();
                u.Count++; u.Last = now;
                if (i > 0)
                {
                    string key = words[i - 1] + " " + w;
                    pairs.TryGetValue(key, out int c);
                    pairs[key] = c + 1;
                }
            }
            SaveLearned();
        }

        public void ResetLearned()
        {
            user.Clear(); pairs.Clear();
            SaveLearned();
        }

        public int LearnedWordCount => user.Count;

        void LoadLearned()
        {
            try
            {
                // dosya bozulduysa .bak yedeğinden: hastanın aylarca öğrettiği kelimeler kaybolmasın
                var root = Files.ReadWithBackup(learnedPath, t => Json.Parse(t) as Dictionary<string, object>);
                if (root == null) return;
                if (root.TryGetValue("words", out var wo) && wo is Dictionary<string, object> wd)
                    foreach (var kv in wd)
                        if (kv.Value is Dictionary<string, object> e)
                            user[Norm(kv.Key)] = new UserWord { Count = (int)e.Num("c", 1), Last = (long)e.Num("t", 0) };
                if (root.TryGetValue("pairs", out var po) && po is Dictionary<string, object> pd)
                    foreach (var kv in pd) pairs[kv.Key] = (int)(kv.Value is double d ? d : 1);
            }
            catch { /* bozuk dosya: sıfırdan öğrenmeye devam */ }
        }

        void SaveLearned()
        {
            try
            {
                var words = new Dictionary<string, object>();
                foreach (var kv in user)
                    words[kv.Key] = new Dictionary<string, object> { { "c", (double)kv.Value.Count }, { "t", (double)kv.Value.Last } };
                var pd = new Dictionary<string, object>();
                foreach (var kv in pairs) pd[kv.Key] = (double)kv.Value;
                var root = new Dictionary<string, object> { { "words", words }, { "pairs", pd } };
                Files.WriteAtomic(learnedPath, Json.Write(root));
            }
            catch { }
        }
    }
}
