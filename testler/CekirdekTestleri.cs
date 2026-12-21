using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using GozIletisim.Core;
using Xunit;

public class DwellTestleri
{
    static Btn B(float x, string action = "speak") => new Btn { Label = "b" + x, Action = action, Rect = new RectangleF(x, 0, 200, 200) };
    static readonly PointF Orta = new PointF(100, 100);

    static int Say(DwellEngine d, List<Btn> t, PointF? p, double ms)
    {
        int n = 0;
        for (double x = 0; x < ms; x += 20) if (d.Update(t, p, 20) != null) n++;
        return n;
    }

    [Fact] public void SureDolmadanSecmez() => Assert.Equal(0, Say(new DwellEngine(), new List<Btn> { B(0) }, Orta, 960));

    [Fact] public void BakisAyrilmadanIkinciKezSecmez() => Assert.Equal(1, Say(new DwellEngine(), new List<Btn> { B(0) }, Orta, 6000));

    [Fact] public void TekrarlananTusSecmeyeDevamEder() => Assert.True(Say(new DwellEngine(), new List<Btn> { B(0, "backspace") }, Orta, 6000) >= 3);

    [Fact]
    public void GozKirpmaSecimiBozmaz()
    {
        var d = new DwellEngine(); var t = new List<Btn> { B(0) };
        Say(d, t, Orta, 600);
        double once = d.Progress;
        Say(d, t, null, 200);
        Assert.Equal(once, d.Progress, 3);
        Assert.Equal(1, Say(d, t, Orta, 460));
    }

    [Fact]
    public void BaskaButonaGecinceSifirdanBaslar()
    {
        var d = new DwellEngine(); var t = new List<Btn> { B(0), B(400) };
        Say(d, t, Orta, 900);
        Assert.Equal(0, Say(d, t, new PointF(500, 100), 900));
        Assert.Same(t[1], d.Current);
    }
}

public class TahminTestleri : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "goz_" + Guid.NewGuid().ToString("N"));
    public TahminTestleri() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);
    string Ogr => Path.Combine(dir, "o.json");
    Predictor Yeni() => new Predictor(Path.Combine("config", "kelimeler.txt"), Ogr);

    [Fact]
    public void OgrenilenIkiliOneCikar()
    {
        Yeni().Learn("Zeytinyağlı enginar istiyorum");
        Assert.Equal("enginar", Yeni().Suggest("zeytinyağlı ", 5)[0]);
    }

    [Fact]
    public void BozukDosyadaYedektenOkur()
    {
        var p = Yeni(); p.Learn("enginar"); p.Learn("enginar");
        File.WriteAllText(Ogr, "{ yarım");
        Assert.Equal(1, Yeni().LearnedWordCount);
    }

    [Theory]
    [InlineData("su ist", "istiyorum", "su istiyorum ")]
    [InlineData("", "merhaba", "merhaba ")]
    public void OneriyiUygular(string yazi, string secilen, string beklenen) => Assert.Equal(beklenen, Predictor.Apply(yazi, secilen));
}

public class DosyaTestleri
{
    [Fact]
    public void JsonGidipGelir()
    {
        string s = "ı İ \" \\ \n 😘";
        var d = (Dictionary<string, object>)Json.Parse(Json.Write(new Dictionary<string, object> { { "a", s }, { "b", 1.5 } }));
        Assert.Equal(s, d.Str("a")); Assert.Equal(1.5, d.Num("b", 0));
    }

    [Fact]
    public void AyarlarGuvenliSinirlardaKalir()
    {
        var s = new Settings { AlarmSeconds = 0, SpeechVolume = 0, DwellMs = 1 };
        s.Clamp();
        Assert.True(s.AlarmSeconds >= 10 && s.SpeechVolume >= 10 && s.DwellMs >= 300);
    }

    [Fact]
    public void EkranlarVeGecislerGecerli()
    {
        var L = Layout.Load(Path.Combine("config", "layout.json"));
        foreach (var s in L.Screens.Values)
            foreach (var b in s.AllButtons())
            {
                if (b.Action == "goto") Assert.True(L.Screens.ContainsKey(b.Target), s.Id + " -> " + b.Target);
                if (!string.IsNullOrEmpty(b.Then)) Assert.True(L.Screens.ContainsKey(b.Then), s.Id + " -> " + b.Then);
            }
        // bakıcı çağrısı ana ekranda her zaman olmalı
        Assert.Contains(L.Screens[L.Start].AllButtons(), b => b.Action == "alarm");
    }

    [Theory]
    [InlineData("webapps.json")] [InlineData("yapay_zeka.json")] [InlineData("haberler.json")] [InlineData("aktiviteler.json")] [InlineData("klavye.json")]
    public void AyarDosyalariOkunur(string f) => Assert.IsType<Dictionary<string, object>>(Json.Parse(File.ReadAllText(Path.Combine("config", f))));

    [Fact]
    public void KlavyedeButunHarflerVar()
    {
        var k = KeypadLayouts.Load(Path.Combine("config", "klavye.json"));
        foreach (var ad in k.Names)
        {
            var hepsi = k.Get(ad).SelectMany(g => g.Keys).Select(x => x.ToLower(new System.Globalization.CultureInfo("tr-TR"))).ToHashSet();
            foreach (char c in "abcçdefgğhıijklmnoöprsştuüvyz") Assert.Contains(c.ToString(), hepsi);
        }
    }

    [Fact]
    public void RssOkur()
    {
        var l = News.ParseFeed(System.Text.Encoding.UTF8.GetBytes("<rss><channel><item><title>Örnek &amp;amp; başlık</title><link>https://ornek.test/1</link><description>&lt;p&gt;Özet&lt;/p&gt;</description></item></channel></rss>"));
        Assert.Equal("Örnek & başlık", l.Single().Title); Assert.Equal("Özet", l[0].Summary);
    }
}
