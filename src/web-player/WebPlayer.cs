using System;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

// Only the verified mpv.net executable installed alongside this adapter may receive a URL.
internal static class WebPlayer
{
    private static readonly Regex WatchPage = new Regex(
        @"\Ahttps://(?:www\.youtube\.com/watch\?v=[A-Za-z0-9_-]{11}(?:&list=[A-Za-z0-9_-]{1,128})?(?:&index=[1-9][0-9]{0,5})?(?:&t=[0-9]{1,7})?|www\.bilibili\.com/(?:video/(?:BV[A-Za-z0-9]{10}|av[1-9][0-9]*)|bangumi/play/ep[1-9][0-9]*)/?(?:\?p=[1-9][0-9]{0,4}(?:&t=[0-9]{1,7})?|\?t=[0-9]{1,7})?)\z",
        RegexOptions.CultureInvariant);

    private static int Main(string[] args)
    {
        if (args.Length != 1 || args[0].Length > 512 || !WatchPage.IsMatch(args[0])) return 2;
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        string player = Path.Combine(directory, "mpvnet.exe");
        try
        {
            using (var locked = File.OpenRead(player))
            using (var hash = SHA256.Create())
            {
                string digest = BitConverter.ToString(hash.ComputeHash(locked)).Replace("-", "");
                if (!String.Equals(digest, PlayerIdentity.Sha256, StringComparison.OrdinalIgnoreCase)) return 3;
                var start = new ProcessStartInfo(player, "\"" + args[0] + "\"");
                start.UseShellExecute = false;
                start.WorkingDirectory = directory;
                // .NET Framework cannot materialize ProcessStartInfo.EnvironmentVariables
                // when a browser passes both Path and PATH. This one-shot adapter can
                // set just its own process variable and let the child inherit it.
                using (RegistryKey bindings = Registry.CurrentUser.OpenSubKey(@"Software\mpvnet-kit\WebPlayer")) {
                    string config = bindings == null ? null : bindings.GetValue(player) as string;
                    if (config != null) {
                        if (!Path.IsPathRooted(config) || !Directory.Exists(config)) return 3;
                    } else if (!Directory.Exists(Environment.GetEnvironmentVariable("MPVNET_HOME"))) {
                        // Another user may still have a mapping from before per-user bindings.
                        string portable = Path.Combine(directory, "portable_config");
                        if (Directory.Exists(portable)) config = portable;
                    }
                    if (config != null) Environment.SetEnvironmentVariable("MPVNET_HOME", config, EnvironmentVariableTarget.Process);
                }
                using (Process instance = Process.Start(start)) { return instance == null ? 4 : 0; }
            }
        }
        catch (IOException) { return 3; }
        catch (System.Security.SecurityException) { return 3; }
        catch (UnauthorizedAccessException) { return 3; }
        catch (System.ComponentModel.Win32Exception) { return 4; }
    }
}
