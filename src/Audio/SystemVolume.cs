using System;
using System.Runtime.InteropServices;

namespace GozIletisim.Audio
{
    /// <summary>
    /// Windows ana ses düzeyi (Core Audio). Bakıcı çağrısı, bilgisayarın sesi kısık ya da kapalıyken de duyulsun diye
    /// alarm başlarken sesi açar, alarm bitince eski hâline getirir. Hata olursa sessizce vazgeçer: alarm yine çalar.
    /// </summary>
    public static class SystemVolume
    {
        static float savedLevel = -1; static bool savedMute;

        /// <summary>Sesi açar ve en az <paramref name="min"/> (0-1) düzeyine çıkarır. Eski değeri saklar.</summary>
        public static void EnsureAudible(float min)
        {
            try
            {
                var v = Endpoint();
                if (v == null) return;
                try
                {
                    v.GetMute(out bool mute); v.GetMasterVolumeLevelScalar(out float level);
                    if (savedLevel < 0) { savedLevel = level; savedMute = mute; }
                    if (mute) v.SetMute(false, Guid.Empty);
                    if (level < min) v.SetMasterVolumeLevelScalar(min, Guid.Empty);
                }
                finally { Marshal.ReleaseComObject(v); }
            }
            catch { }
        }

        /// <summary>EnsureAudible öncesindeki düzeye döner.</summary>
        public static void Restore()
        {
            if (savedLevel < 0) return;
            try
            {
                var v = Endpoint();
                if (v == null) return;
                try { v.SetMasterVolumeLevelScalar(savedLevel, Guid.Empty); if (savedMute) v.SetMute(true, Guid.Empty); }
                finally { Marshal.ReleaseComObject(v); }
            }
            catch { }
            finally { savedLevel = -1; }
        }

        public static float? Level()
        {
            try
            {
                var v = Endpoint(); if (v == null) return null;
                try { v.GetMasterVolumeLevelScalar(out float l); v.GetMute(out bool m); return m ? 0 : l; }
                finally { Marshal.ReleaseComObject(v); }
            }
            catch { return null; }
        }

        static IAudioEndpointVolume Endpoint()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            try
            {
                if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out IMMDevice dev) != 0 || dev == null) return null;
                try
                {
                    var iid = typeof(IAudioEndpointVolume).GUID;
                    if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out object o) != 0) return null;
                    return o as IAudioEndpointVolume;
                }
                finally { Marshal.ReleaseComObject(dev); }
            }
            finally { Marshal.ReleaseComObject(en); }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDb, Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float levelDb, Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float levelDb);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }
}
