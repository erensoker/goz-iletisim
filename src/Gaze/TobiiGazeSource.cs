using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using GozIletisim.Core;

namespace GozIletisim.Gaze
{
    /// <summary>
    /// Tobii Stream Engine (tobii_stream_engine.dll) ile doğrudan bakış noktası okur.
    /// DLL çalışma anında aranır ve yüklenir; bulunamazsa program fare ile çalışmaya devam eder.
    /// Hem 4.x (field_of_use parametreli) hem eski 2.x/3.x imzaları desteklenir.
    /// Veri yalnızca etkileşim için kullanılır, kaydedilmez (Tobii "interactive" kullanım şartı).
    /// </summary>
    public sealed class TobiiGazeSource : IGazeSource
    {
        // ---- kernel32 ----
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr h, string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool SetDllDirectoryW(string path);

        // ---- Stream Engine tipleri ----
        const int NO_ERROR = 0, ERR_NOT_AVAILABLE = 4, ERR_CONNECTION_FAILED = 5, ERR_TIMED_OUT = 6;
        const int FIELD_OF_USE_INTERACTIVE = 1;

        [StructLayout(LayoutKind.Sequential)] struct TobiiVersion { public int major, minor, revision, build; }
        [StructLayout(LayoutKind.Sequential)] struct GazePoint { public long timestamp_us; public int validity; public float x, y; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetApiVersionFn(out TobiiVersion v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ApiCreateFn(out IntPtr api, IntPtr alloc, IntPtr log);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ApiDestroyFn(IntPtr api);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void UrlReceiverFn(IntPtr url, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EnumerateFn(IntPtr api, UrlReceiverFn cb, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate int DeviceCreate4Fn(IntPtr api, string url, int fieldOfUse, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate int DeviceCreate3Fn(IntPtr api, string url, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DeviceFn(IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void GazeCallbackFn(IntPtr gazePoint, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GazeSubscribeFn(IntPtr device, GazeCallbackFn cb, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Wait4Fn(int count, IntPtr[] devices);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Wait3Fn(IntPtr engine, int count, IntPtr[] devices);

        GetApiVersionFn getVersion; ApiCreateFn apiCreate; ApiDestroyFn apiDestroy; EnumerateFn enumerate;
        DeviceCreate4Fn deviceCreate4; DeviceCreate3Fn deviceCreate3; DeviceFn deviceDestroy, deviceReconnect, processCallbacks, gazeUnsubscribe;
        GazeSubscribeFn gazeSubscribe; Wait4Fn wait4; Wait3Fn wait3;

        // GC toplamasın diye delegeleri alanlarda tutuyoruz
        readonly GazeCallbackFn gazeCb;
        readonly UrlReceiverFn urlCb;
        readonly List<string> foundUrls = new List<string>();

        readonly object sync = new object();
        float gx, gy; bool gValid; long gTick;
        volatile bool running = true;
        volatile string status = "Tobii başlatılıyor";
        string loggedStatus;
        volatile bool connected;
        readonly Thread thread;
        readonly Func<Rectangle> screenBounds;
        int apiMajor;

        public TobiiGazeSource(Func<Rectangle> screenBounds)
        {
            this.screenBounds = screenBounds;
            gazeCb = OnGaze;
            urlCb = (url, ud) => { var s = Marshal.PtrToStringAnsi(url); if (s != null) foundUrls.Add(s); };
            thread = new Thread(Run) { IsBackground = true, Name = "Tobii", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public bool IsEyeTracker => true;
        public bool Connected => connected;
        public string Status => status;

        /// <summary>Durum değişince kayit.txt'ye de yazar: Tobii kurulumunda sorun olursa bakıcı bu dosyayı gönderebilir.</summary>
        void SetStatus(string s)
        {
            status = s;
            if (s == loggedStatus) return;
            loggedStatus = s;
            Program.Log("Tobii: " + s, null);
        }

        public PointF? Current
        {
            get
            {
                lock (sync)
                {
                    // 300 ms'den eski veri: göz kırpma/bakmıyor
                    if (!gValid || Uptime.Ms - gTick > 300) return null;
                    var b = screenBounds();
                    return new PointF(b.X + gx * b.Width, b.Y + gy * b.Height);
                }
            }
        }

        void OnGaze(IntPtr p, IntPtr ud)
        {
            var g = (GazePoint)Marshal.PtrToStructure(p, typeof(GazePoint));
            lock (sync)
            {
                gValid = g.validity == 1;
                if (gValid) { gx = g.x; gy = g.y; gTick = Uptime.Ms; }
            }
        }

        static IEnumerable<string> Candidates()
        {
            string app = AppDomain.CurrentDomain.BaseDirectory;
            yield return Path.Combine(app, "tobii_stream_engine.dll");
            yield return Path.Combine(app, "tobii", "tobii_stream_engine.dll");
            yield return Path.Combine(app, "tobii", "lib", "x64", "tobii_stream_engine.dll");
            foreach (var root in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetEnvironmentVariable("ProgramW6432") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                string tobiiDir = Path.Combine(root, "Tobii");
                if (!Directory.Exists(tobiiDir)) continue;
                string[] found;
                try { found = Directory.GetFiles(tobiiDir, "tobii_stream_engine.dll", SearchOption.AllDirectories); }
                catch { continue; }
                foreach (var f in found) yield return f;
            }
        }

        T Fn<T>(IntPtr lib, string name, bool required = true) where T : class
        {
            IntPtr p = GetProcAddress(lib, name);
            if (p == IntPtr.Zero)
            {
                if (required) throw new EntryPointNotFoundException(name);
                return null;
            }
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        bool LoadDll()
        {
            foreach (var path in Candidates())
            {
                if (!File.Exists(path)) continue;
                SetDllDirectoryW(Path.GetDirectoryName(path));
                IntPtr lib = LoadLibraryW(path);
                if (lib == IntPtr.Zero) continue; // örn. 32-bit DLL
                try
                {
                    getVersion = Fn<GetApiVersionFn>(lib, "tobii_get_api_version");
                    apiCreate = Fn<ApiCreateFn>(lib, "tobii_api_create");
                    apiDestroy = Fn<ApiDestroyFn>(lib, "tobii_api_destroy");
                    enumerate = Fn<EnumerateFn>(lib, "tobii_enumerate_local_device_urls");
                    deviceDestroy = Fn<DeviceFn>(lib, "tobii_device_destroy");
                    deviceReconnect = Fn<DeviceFn>(lib, "tobii_device_reconnect", false) ?? Fn<DeviceFn>(lib, "tobii_reconnect", false);
                    processCallbacks = Fn<DeviceFn>(lib, "tobii_device_process_callbacks", false) ?? Fn<DeviceFn>(lib, "tobii_process_callbacks");
                    gazeSubscribe = Fn<GazeSubscribeFn>(lib, "tobii_gaze_point_subscribe");
                    gazeUnsubscribe = Fn<DeviceFn>(lib, "tobii_gaze_point_unsubscribe");
                    getVersion(out var v);
                    apiMajor = v.major;
                    Program.Log("Tobii: " + path + " yüklendi, Stream Engine " + v.major + "." + v.minor + "." + v.revision + "." + v.build, null);
                    if (apiMajor >= 4)
                    {
                        deviceCreate4 = Fn<DeviceCreate4Fn>(lib, "tobii_device_create");
                        wait4 = Fn<Wait4Fn>(lib, "tobii_wait_for_callbacks");
                    }
                    else
                    {
                        deviceCreate3 = Fn<DeviceCreate3Fn>(lib, "tobii_device_create");
                        wait3 = Fn<Wait3Fn>(lib, "tobii_wait_for_callbacks");
                    }
                    return true;
                }
                catch (Exception) { /* sonraki adayı dene */ }
            }
            return false;
        }

        void Run()
        {
            try
            {
                if (!LoadDll())
                {
                    SetStatus("Tobii yazılımı (tobii_stream_engine.dll) bulunamadı");
                    return;
                }
                if (apiCreate(out IntPtr api, IntPtr.Zero, IntPtr.Zero) != NO_ERROR) { SetStatus("Tobii başlatılamadı"); return; }
                try { DeviceLoop(api); }
                finally { apiDestroy(api); }
            }
            catch (Exception ex)
            {
                SetStatus("Tobii hatası: " + ex.Message);
                connected = false;
            }
        }

        void DeviceLoop(IntPtr api)
        {
            while (running)
            {
                // 1) cihazı bul (takılı değilse 2 sn'de bir tekrar dene)
                foundUrls.Clear();
                enumerate(api, urlCb, IntPtr.Zero);
                if (foundUrls.Count == 0)
                {
                    SetStatus("Tobii cihazı bulunamadı (USB takılı ve Tobii Experience açık mı?)");
                    connected = false;
                    Sleep(2000);
                    continue;
                }

                IntPtr dev;
                int r = apiMajor >= 4 ? deviceCreate4(api, foundUrls[0], FIELD_OF_USE_INTERACTIVE, out dev)
                                      : deviceCreate3(api, foundUrls[0], out dev);
                if (r != NO_ERROR) { SetStatus("Tobii cihazına bağlanılamadı (kod " + r + ")"); Sleep(2000); continue; }

                try
                {
                    r = gazeSubscribe(dev, gazeCb, IntPtr.Zero);
                    if (r != NO_ERROR) { SetStatus("Bakış verisi alınamadı (kod " + r + ")"); Sleep(2000); continue; }
                    connected = true;
                    SetStatus("Tobii bağlı");
                    var devs = new[] { dev };
                    long errSince = 0; bool erring = false;
                    while (running)
                    {
                        r = apiMajor >= 4 ? wait4(1, devs) : wait3(IntPtr.Zero, 1, devs);
                        if (r == ERR_TIMED_OUT) { erring = false; continue; }
                        if (r == NO_ERROR) r = processCallbacks(dev);
                        if (r == NO_ERROR) { erring = false; continue; }
                        if (!erring) { erring = true; errSince = Uptime.Ms; }
                        // Bilinmeyen hata 2 sn sürüyorsa (ör. yeni sürümlerdeki sürücü hataları) kopmuş say.
                        if (r == ERR_CONNECTION_FAILED || r == ERR_NOT_AVAILABLE || Uptime.Ms - errSince > 2000)
                        {
                            erring = false;
                            Program.Log("Tobii: hata kodu " + r, null);
                            connected = false;
                            SetStatus("Tobii bağlantısı koptu, yeniden bağlanıyor");
                            if (!Reconnect(dev)) break;
                            connected = true;
                            SetStatus("Tobii bağlı");
                        }
                        else Thread.Sleep(50);
                    }
                    gazeUnsubscribe(dev);
                }
                finally
                {
                    connected = false;
                    deviceDestroy(dev);
                }
            }
        }

        bool Reconnect(IntPtr dev)
        {
            if (deviceReconnect == null) return false;
            for (int i = 0; i < 60 && running; i++)
            {
                if (deviceReconnect(dev) == NO_ERROR) return true;
                Sleep(1000);
            }
            return false; // dış döngü cihazı baştan arar
        }

        void Sleep(int ms) { for (int t = 0; t < ms && running; t += 100) Thread.Sleep(100); }

        public void Dispose()
        {
            running = false;
            thread.Join(1500);
        }
    }
}
