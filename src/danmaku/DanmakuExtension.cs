using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using MpvNet;
using MpvNet.Windows.WinForms;

namespace KitDanmaku;

// mpv.net owns the HWND and the main client. Hand the worker its own libmpv
// client while on the UI thread, never retain the main player's handle.
public sealed class DanmakuExtension : IExtension
{
    private const string SupportedHost = "7.1.2.0+96afc62165b5a1df186fc79c58813f37061ace9a";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AttachProc(IntPtr window, IntPtr player);

    public DanmakuExtension()
    {
        try
        {
            var version = typeof(MainForm).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (version != SupportedHost || !Environment.Is64BitProcess) return;

            // Resolve only the sibling installed with the extension. Verify the
            // build pair off the UI thread before executing any native code.
            var path = Path.Combine(Global.Player.ConfigFolder, "extensions", "KitDanmaku", "KitDanmaku.Native.dll");
            if (!Path.IsPathFullyQualified(path)) return;
            var expected = typeof(DanmakuExtension).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(a => a.Key == "KitDanmaku.NativeSha256").Value;
            using var source = File.OpenRead(path);
            if (!Convert.ToHexString(SHA256.HashData(source)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                return;
            if (Application.Current?.Dispatcher is not { HasShutdownStarted: false } dispatcher) return;
            var native = NativeLibrary.Load(path);
            // The module must remain available until its last native thread has exited.
            dispatcher.BeginInvoke((Action)(() => Attach(native)));
        }
        catch (Exception) { /* Lua uses the ASS path when the extension is absent. */ }
    }

    private static void Attach(IntPtr native)
    {
        try
        {
            var main = MainForm.Instance;
            if (Application.Current?.Dispatcher is not { HasShutdownStarted: false } ||
                main is not { IsHandleCreated: true, IsDisposed: false, Disposing: false } ||
                !Global.Player.IsQuitNeeded || Global.Player.Handle == IntPtr.Zero) return;
            var start = Marshal.GetDelegateForFunctionPointer<AttachProc>(
                NativeLibrary.GetExport(native, "AttachDanmaku"));
            if (start(main.Handle, Global.Player.Handle) == 0) return;
        }
        catch (Exception) { /* An incompatible host must not affect video playback. */ }
        NativeLibrary.Free(native);
    }
}
