using System.Runtime.InteropServices;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Enumerate the adapter's resolutions for the graphics menu. The desktop mode is never changed.
/// </summary>
public static class DisplayNative
{
    /// <summary>The display's modes in the system's order, or null when they cannot be read.</summary>
    public static List<DisplayMode> Enumerate()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Win.Enumerate();
            if (OperatingSystem.IsLinux()) return X11.Enumerate();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Godot.GD.PushWarning("display: mode list unavailable: " + ex.Message);
        }
        return null;
    }

    static class Win
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);
        static DEVMODE New() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>(), dmDeviceName = "", dmFormName = "" };

        public static List<DisplayMode> Enumerate()
        {
            var list = new List<DisplayMode>();
            var dm = New();
            for (int i = 0; EnumDisplaySettingsW(null, i, ref dm); i++)
                list.Add(new DisplayMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmBitsPerPel));
            return list;
        }

    }

    static class X11
    {
        [DllImport("libX11.so.6")] static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport("libX11.so.6")] static extern int XCloseDisplay(IntPtr dpy);
        [DllImport("libX11.so.6")] static extern ulong XDefaultRootWindow(IntPtr dpy);
        [DllImport("libXrandr.so.2")] static extern IntPtr XRRGetScreenResourcesCurrent(IntPtr dpy, ulong window);
        [DllImport("libXrandr.so.2")] static extern void XRRFreeScreenResources(IntPtr res);
        [DllImport("libXrandr.so.2")] static extern ulong XRRGetOutputPrimary(IntPtr dpy, ulong window);
        [DllImport("libXrandr.so.2")] static extern IntPtr XRRGetOutputInfo(IntPtr dpy, IntPtr res, ulong output);
        [DllImport("libXrandr.so.2")] static extern void XRRFreeOutputInfo(IntPtr info);

        // XRRScreenResources (Xrandr.h): timestamp, configTimestamp, ncrtc, crtcs, noutput, outputs, nmode, modes
        const int ResNOutput = 32, ResOutputs = 40, ResNMode = 48, ResModes = 56;
        // XRRModeInfo: id, width, height, ..., 80 bytes
        const int ModeSize = 80, ModeWidth = 8, ModeHeight = 12;
        // XRROutputInfo: ..., connection at 48, nmode at 80, modes at 88
        const int OutConnection = 48, OutNMode = 80, OutModes = 88;

        /// <summary>The primary output's modes (the first connected output's when no primary is set), in the output's
        /// order. X screens of depth 24 store 32-bit pixels, so each mode counts as 32 bpp.</summary>
        public static List<DisplayMode> Enumerate()
        {
            var dpy = XOpenDisplay(IntPtr.Zero);
            if (dpy == IntPtr.Zero) return null;
            try
            {
                ulong root = XDefaultRootWindow(dpy);
                var res = XRRGetScreenResourcesCurrent(dpy, root);
                if (res == IntPtr.Zero) return null;
                try
                {
                    var outputs = new List<ulong>();
                    ulong primary = XRRGetOutputPrimary(dpy, root);
                    if (primary != 0) outputs.Add(primary);
                    int nOut = Marshal.ReadInt32(res, ResNOutput);
                    var outPtr = Marshal.ReadIntPtr(res, ResOutputs);
                    for (int i = 0; i < nOut; i++) outputs.Add((ulong)Marshal.ReadInt64(outPtr, i * 8));
                    foreach (var output in outputs)
                    {
                        var info = XRRGetOutputInfo(dpy, res, output);
                        if (info == IntPtr.Zero) continue;
                        try
                        {
                            if (Marshal.ReadInt16(info, OutConnection) != 0) continue;   // RR_Connected = 0
                            var list = ModesOf(res, info);
                            if (list.Count > 0) return list;
                        }
                        finally { XRRFreeOutputInfo(info); }
                    }
                    return null;
                }
                finally { XRRFreeScreenResources(res); }
            }
            finally { XCloseDisplay(dpy); }
        }

        static List<DisplayMode> ModesOf(IntPtr res, IntPtr info)
        {
            int nModes = Marshal.ReadInt32(res, ResNMode);
            var modes = Marshal.ReadIntPtr(res, ResModes);
            var byId = new Dictionary<ulong, (int, int)>();
            for (int i = 0; i < nModes; i++)
            {
                var m = modes + i * ModeSize;
                byId[(ulong)Marshal.ReadInt64(m)] = (Marshal.ReadInt32(m, ModeWidth), Marshal.ReadInt32(m, ModeHeight));
            }
            var list = new List<DisplayMode>();
            int n = Marshal.ReadInt32(info, OutNMode);
            var ids = Marshal.ReadIntPtr(info, OutModes);
            for (int i = 0; i < n; i++)
                if (byId.TryGetValue((ulong)Marshal.ReadInt64(ids, i * 8), out var wh)) list.Add(new DisplayMode(wh.Item1, wh.Item2, 32));
            return list;
        }
    }
}
