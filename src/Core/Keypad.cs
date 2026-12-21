using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GozIletisim.Core
{
    /// <summary>
    /// Gruplu klavye: önce harf grubu, sonra gruptaki harf seçilir.
    /// Düzenler klavye.json'da durur; ayarlardan değiştirilir.
    /// </summary>
    public class KeypadLayouts
    {
        public class Group
        {
            public string Label;        // grup karosunun yazısı
            public List<string> Keys;   // seçilince yazılacaklar
        }

        public Dictionary<string, List<Group>> Layouts = new Dictionary<string, List<Group>>(StringComparer.OrdinalIgnoreCase);
        public List<string> Names = new List<string>();
        public int Columns = 4;

        public static KeypadLayouts Load(string path)
        {
            var k = new KeypadLayouts();
            if (File.Exists(path))
            {
                var root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path));
                k.Columns = (int)root.Num("columns", 4);
                if (root.TryGetValue("layouts", out var lo) && lo is Dictionary<string, object> layouts)
                    foreach (var kv in layouts)
                    {
                        var groups = new List<Group>();
                        foreach (var g in (List<object>)kv.Value)
                        {
                            // "ABCÇD" ya da {"label":"123","keys":["1","2",...]}
                            if (g is string str) groups.Add(FromString(str));
                            else if (g is Dictionary<string, object> gd)
                            {
                                var keys = (gd.Arr("keys") ?? new List<object>()).Select(x => x.ToString()).ToList();
                                groups.Add(new Group { Label = gd.Str("label", string.Join(" ", keys)), Keys = keys });
                            }
                        }
                        if (groups.Count > 0) { k.Layouts[kv.Key] = groups; k.Names.Add(kv.Key); }
                    }
            }
            if (k.Layouts.Count == 0)
            {
                var def = new[] { "ABCÇD", "EFGĞH", "IİJKL", "MNOÖP", "RSŞTU", "ÜVYZ" }.Select(FromString).ToList();
                def.Add(new Group { Label = ". , ? !", Keys = new List<string> { ".", ",", "?", "!" } });
                k.Layouts["alfabetik"] = def; k.Names.Add("alfabetik");
            }
            return k;
        }

        static Group FromString(string s)
        {
            var keys = s.Where(c => !char.IsWhiteSpace(c)).Select(c => c.ToString()).ToList();
            return new Group { Label = string.Join(" ", keys), Keys = keys };
        }

        public List<Group> Get(string name) =>
            name != null && Layouts.TryGetValue(name, out var g) ? g : Layouts[Names[0]];

        public string Next(string name)
        {
            int i = Names.FindIndex(n => n.Equals(name ?? "", StringComparison.OrdinalIgnoreCase));
            return Names[(i + 1) % Names.Count];
        }
    }
}
