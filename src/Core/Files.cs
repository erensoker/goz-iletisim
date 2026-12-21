using System;
using System.IO;
using System.Text;

namespace GozIletisim.Core
{
    /// <summary>
    /// Dosyaları yarım kalmayacak şekilde yazar: önce geçici dosyaya, sonra yerine koyar ve bir önceki sürümü .bak olarak tutar.
    /// Elektrik kesilir ya da program yazarken kapanırsa ayar dosyası bozulup program açılmaz hale gelmesin.
    /// </summary>
    public static class Files
    {
        public static void WriteAtomic(string path, string text, Encoding enc = null)
        {
            enc = enc ?? new UTF8Encoding(false);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, enc);
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, path + ".bak", true); return; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                // Replace desteklenmezse (ör. ağ sürücüsü): eskisini sil, yenisini taşı
                File.Copy(path, path + ".bak", true);
                File.Delete(path);
            }
            File.Move(tmp, path);
        }

        /// <summary>Dosyayı okur; bozuk ya da okunamazsa .bak yedeğini dener. İkisi de yoksa null.</summary>
        public static T ReadWithBackup<T>(string path, Func<string, T> parse) where T : class
        {
            foreach (var p in new[] { path, path + ".bak" })
            {
                try
                {
                    if (!File.Exists(p)) continue;
                    var r = parse(File.ReadAllText(p));
                    if (r != null) return r;
                }
                catch { /* sıradakini dene */ }
            }
            return null;
        }
    }
}
