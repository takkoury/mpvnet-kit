using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

// These types take precedence over the Win32 namespace imported by WebPlayer.
// The only binding is for this fixture; neither process accesses the registry.
internal sealed class RegistryKey : IDisposable
{
    public object GetValue(string name) { return Environment.GetEnvironmentVariable("BINDING"); }
    public RegistryKey OpenSubKey(string key) { return this; }
    public void Dispose() { }
}
internal static class Registry
{
    public static readonly RegistryKey CurrentUser = new RegistryKey();
}
internal static class PlayerIdentity
{
    // The recorder is a byte-for-byte copy of this probe, named mpvnet.exe.
    public static string Sha256 {
        get {
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(Assembly.GetExecutingAssembly().Location))
                return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
        }
    }
}

internal static class WebPlayerProbe
{
    static int Main(string[] args)
    {
        try {
            if (Path.GetFileName(Assembly.GetExecutingAssembly().Location) == "mpvnet.exe") {
                File.WriteAllLines("capture.tmp", new[] { Environment.GetEnvironmentVariable("MPVNET_HOME") });
                File.AppendAllLines("capture.tmp", args);
                File.Move("capture.tmp", "capture.txt");
                return 0;
            }
            var env = Environment.GetEnvironmentVariables();
            if (!env.Contains("Path") || !env.Contains("PATH")) return 90;
            var entry = typeof(WebPlayer).GetMethod("Main", BindingFlags.Static | BindingFlags.NonPublic);
            return (int)entry.Invoke(null, new object[] { args });
        } catch (Exception ex) {
            File.WriteAllText("error.txt", ex.GetBaseException().ToString());
            return 91;
        }
    }
}
