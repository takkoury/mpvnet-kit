using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal static class PlayerLaunch
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2)
                return Refuse();

            // A shell link can expand percent-delimited names in its arguments.
            // The installer passes two encoded paths, with no shell syntax.
            string player = DecodeAbsolutePath(args[0]);
            string config = DecodeAbsolutePath(args[1]);
            if (!String.Equals(Path.GetFileName(player), "mpvnet.exe", StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(config))
                return Refuse();

            // Hold the verified player open until CreateProcess has accepted it.
            using (var locked = File.OpenRead(player))
            using (var hash = SHA256.Create())
            {
                string digest = BitConverter.ToString(hash.ComputeHash(locked)).Replace("-", "");
                if (!String.Equals(digest, PlayerIdentity.Sha256, StringComparison.OrdinalIgnoreCase))
                    return Refuse();

                var start = new ProcessStartInfo(player)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(player),
                };
                start.EnvironmentVariables["MPVNET_HOME"] = config;
                using (Process instance = Process.Start(start))
                {
                    return instance != null ? 0 : Refuse();
                }
            }
        }
        catch (ArgumentException) { return Refuse(); }
        catch (FormatException) { return Refuse(); }
        catch (IOException) { return Refuse(); }
        catch (NotSupportedException) { return Refuse(); }
        catch (UnauthorizedAccessException) { return Refuse(); }
        catch (Win32Exception) { return Refuse(); }
    }

    private static string DecodeAbsolutePath(string argument)
    {
        string path = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(argument));
        string fullPath = Path.GetFullPath(path);
        if (!String.Equals(path, fullPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("An absolute path is required.");
        return fullPath;
    }

    private static int Refuse()
    {
        MessageBox.Show("请检查播放器和配置目录，或重新运行安装程序。", "无法启动 mpv.net",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return 1;
    }
}
