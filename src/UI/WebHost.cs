using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using GozIletisim.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GozIletisim.UI
{
    /// <summary>
    /// Gömülü tarayıcı (WebView2). Yalnızca WhatsApp ya da YouTube ekranı açıkken yaşar, çıkınca kapatılır
    /// (zayıf bilgisayarda bellek boşalsın). Tıklama ve yazma, sayfanın gerçek kullanıcı girdisi saydığı
    /// DevTools "Input" komutlarıyla yapılır.
    /// </summary>
    public sealed class WebHost : IDisposable
    {
        public string App { get; private set; }
        public bool Ready { get; private set; }
        public string LastError { get; private set; } = "";
        readonly Control parent;
        readonly string userData;
        WebView2 view;
        TaskCompletionSource<bool> navDone;
        static CoreWebView2Environment env;

        public WebHost(Control parent, string userData) { this.parent = parent; this.userData = userData; }

        /// <summary>WebView2 çalışma zamanı sürümü; kurulu değilse null.</summary>
        public static string RuntimeVersion()
        {
            try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch { return null; }
        }

        public async Task<bool> Start(string app, string url)
        {
            App = app;
            try
            {
                Directory.CreateDirectory(userData);
                // ortam bir kez kurulur, sonraki açılışlarda yeniden kullanılır (aynı veri klasörü)
                if (env == null)
                {
                    // Sayfa gizliyken (ekranda değilken) Chromium onu uyutmasın: WhatsApp gizlide de yüklenip güncellensin
                    var opts = new CoreWebView2EnvironmentOptions(
                        "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling " +
                        "--disable-renderer-backgrounding --disable-backgrounding-occluded-windows " +
                        "--disable-features=CalculateNativeWinOcclusion");
                    env = await CoreWebView2Environment.CreateAsync(null, userData, opts);
                }
                // Görünür ama ekran dışında başlar: gizli (Visible=false) ya da 0x0 sayfa yüklenmeyebilir,
                // tıklama noktaları da yanlış hesaplanır. Gösterilmesi gerekmeyen ekranlarda ekranın dışına itilir.
                view = new WebView2 { DefaultBackgroundColor = Color.Black, Bounds = Offscreen() };
                parent.Controls.Add(view);
                await view.EnsureCoreWebView2Async(env);
                parent.Focus();
                var s = view.CoreWebView2.Settings;
                s.AreDefaultContextMenusEnabled = false;
                s.IsStatusBarEnabled = false;
                s.IsZoomControlEnabled = false;
                s.AreBrowserAcceleratorKeysEnabled = false;
                view.CoreWebView2.NewWindowRequested += (o, e) =>
                {
                    e.Handled = true; // açılır pencere yok
                    if (App == "youtube" && e.Uri.StartsWith("https://www.youtube.com/")) view.CoreWebView2.Navigate(e.Uri);
                };
                view.CoreWebView2.NavigationCompleted += (o, e) => navDone?.TrySetResult(e.IsSuccess);
                Ready = true;
                await Navigate(url, 30000);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Dispose();
                return false;
            }
        }

        public string Url => Ready ? view.CoreWebView2.Source : "";

        Rectangle lastShown;

        Rectangle Offscreen()
        {
            // gerçek boyutunu koru (sayfa düzeni ve tıklama noktaları doğru kalsın), yalnızca ekranın dışına it
            var size = lastShown.Width > 50 ? lastShown.Size : new Size(Math.Max(800, parent.ClientSize.Width * 3 / 4), Math.Max(500, parent.ClientSize.Height * 3 / 4));
            return new Rectangle(new Point(-size.Width - 4000, 0), size);
        }

        public void Place(RectangleF r, bool visible)
        {
            if (view == null) return;
            Rectangle rr;
            if (visible && r.Width > 10 && r.Height > 10) { rr = Rectangle.Round(r); lastShown = rr; }
            else rr = Offscreen();
            if (view.Bounds != rr) view.Bounds = rr;
            if (!view.Visible) view.Visible = true;
            if (rr.X < 0 && view.ContainsFocus) parent.Focus();   // gizliyken tuşlar programa gelsin
        }

        public async Task<bool> Navigate(string url, int timeoutMs)
        {
            if (!Ready) return false;
            navDone = new TaskCompletionSource<bool>();
            view.CoreWebView2.Navigate(url);
            var done = await Task.WhenAny(navDone.Task, Task.Delay(timeoutMs));
            return done == navDone.Task && navDone.Task.Result;
        }

        /// <summary>Betik çalıştırır; betik JSON.stringify(...) döndürmeli. Sonuç ayrıştırılmış değer.</summary>
        public async Task<object> Eval(string js)
        {
            if (!Ready) return null;
            string raw = await view.CoreWebView2.ExecuteScriptAsync(js);
            object v = Json.Parse(raw);           // ExecuteScript sonucu JSON kodludur
            if (v is string s && s.Length > 0 && (s[0] == '[' || s[0] == '{' || s == "null"))
            {
                try { return Json.Parse(s); } catch { return s; }
            }
            return v;
        }

        public Task AddCss(string css)
        {
            string js = "(()=>{let s=document.getElementById('gozcss');if(!s){s=document.createElement('style');s.id='gozcss';document.documentElement.appendChild(s);}s.textContent=" +
                        JsString(css) + ";window.dispatchEvent(new Event('resize'));return 'ok';})()";
            return Eval(js);
        }

        Task<string> Cdp(string method, Dictionary<string, object> args) =>
            view.CoreWebView2.CallDevToolsProtocolMethodAsync(method, Json.Write(args));

        public async Task Click(double x, double y)
        {
            if (!Ready) return;
            foreach (var t in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            {
                var a = new Dictionary<string, object> { { "type", t }, { "x", x }, { "y", y } };
                if (t != "mouseMoved") { a["button"] = "left"; a["clickCount"] = 1.0; }
                await Cdp("Input.dispatchMouseEvent", a);
                await Task.Delay(30);
            }
        }

        public async Task Wheel(double x, double y, double dy)
        {
            if (!Ready) return;
            await Cdp("Input.dispatchMouseEvent", new Dictionary<string, object> {
                { "type", "mouseWheel" }, { "x", x }, { "y", y }, { "deltaX", 0.0 }, { "deltaY", dy } });
        }

        public async Task InsertText(string text)
        {
            if (!Ready) return;
            await Cdp("Input.insertText", new Dictionary<string, object> { { "text", text } });
        }

        public async Task PressEnter()
        {
            if (!Ready) return;
            foreach (var t in new[] { "keyDown", "keyUp" })
            {
                var a = new Dictionary<string, object> {
                    { "type", t }, { "key", "Enter" }, { "code", "Enter" },
                    { "windowsVirtualKeyCode", 13.0 }, { "nativeVirtualKeyCode", 13.0 } };
                if (t == "keyDown") a["text"] = "\r";
                await Cdp("Input.dispatchKeyEvent", a);
            }
        }

        public static string JsString(string s) => Json.Write(s ?? "");

        public static double Num(object o, string key)
        {
            if (o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is double x) return x;
            return double.NaN;
        }

        public void Dispose()
        {
            Ready = false;
            try { if (view != null) { parent.Controls.Remove(view); view.Dispose(); } } catch { }
            view = null;
        }
    }
}
