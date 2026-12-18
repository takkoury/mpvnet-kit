using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("mpvnet-kit")]
[assembly: System.Reflection.AssemblyProduct("mpvnet-kit")]

internal static class PlayerLaunch
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string directory = Path.Combine(root, "player");
            string player = Path.Combine(directory, "mpvnet.exe");
            string config = Path.Combine(directory, "portable_config");
            string marker = Path.Combine(config, ".mpvnet-kit-install.json");
            string store = Path.Combine(root, ".mpvnet-kit");
            if (args.Length != 0)
            {
                if (args.Length != 2 && args.Length != 3) return Refuse();
                // Old installers put a standalone launcher in a separate folder.
                // A bundled launcher must never follow a stale link to another copy.
                string suppliedPlayer = DecodeAbsolutePath(args[0]);
                string suppliedConfig = DecodeAbsolutePath(args[1]);
                if (!Directory.Exists(directory) && !Directory.Exists(store))
                {
                    player = suppliedPlayer;
                    config = suppliedConfig;
                }
                else if (!String.Equals(player, suppliedPlayer, StringComparison.OrdinalIgnoreCase) ||
                         !String.Equals(config, suppliedConfig, StringComparison.OrdinalIgnoreCase))
                    return Refuse();
            }
            if ((args.Length == 0 || Directory.Exists(store) || File.Exists(marker)) &&
                !IsLocalInstallation(player, config, marker, store)) return Refuse();
            if (!String.Equals(Path.GetFileName(player), "mpvnet.exe", StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(config))
                return Refuse();

            // Explorer substitutes one literal filename for "%1". Never pass
            // arbitrary arguments, mpv options, URLs or shell commands through.
            string arguments = "";
            if (args.Length == 3)
            {
                if (!IsLocalFile(args[2]))
                    return Refuse("请选择本机上已有的视频、音频或播放列表文件。");
                arguments = "\"" + args[2] + "\"";
            }

            // Hold the verified player open until CreateProcess has accepted it.
            using (var locked = File.OpenRead(player))
            using (var hash = SHA256.Create())
            {
                string digest = BitConverter.ToString(hash.ComputeHash(locked)).Replace("-", "");
                if (!String.Equals(digest, PlayerIdentity.Sha256, StringComparison.OrdinalIgnoreCase))
                    return Refuse();

                var start = new ProcessStartInfo(player, arguments)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(player),
                };
                // This process launches one player and exits. Let the child
                // inherit the environment without reconstructing a dictionary
                // that rejects coexisting Path and PATH keys on .NET Framework.
                Environment.SetEnvironmentVariable("MPVNET_HOME", config, EnvironmentVariableTarget.Process);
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
        catch (System.Security.SecurityException) { return Refuse(); }
        catch (Win32Exception) { return Refuse(); }
    }

    private static bool IsLocalInstallation(string player, string config, string marker, string store)
    {
        if (!Regex.IsMatch(marker, @"\A[A-Za-z]:\\")) return false;
        var drive = new DriveInfo(marker.Substring(0, 3)).DriveType;
        if (drive != DriveType.Fixed && drive != DriveType.Removable) return false;
        for (int end = marker.IndexOf('\\', 3); end >= 0; end = marker.IndexOf('\\', end + 1))
            if ((File.GetAttributes(marker.Substring(0, end)) & FileAttributes.ReparsePoint) != 0) return false;
        if (((File.GetAttributes(player) | File.GetAttributes(marker)) & FileAttributes.ReparsePoint) != 0)
            return false;

        byte[] bytes = ReadBounded(marker, 4096);
        var record = Parse(Utf8.GetString(bytes).TrimStart('\uFEFF'), 4096);
        object schema;
        if (!record.TryGetValue("schema", out schema) || !Object.Equals(schema, 1) ||
            Text(record, "owner") != "mpvnet-kit" || Text(record, "kind") != "receipt") return false;

        string target = Text(record, "target");
        bool portable = target == ".";
        string id = Text(record, portable ? "portableInstance" : "standardInstance");
        Guid instance;
        if (!Guid.TryParseExact(id, "N", out instance) || instance == Guid.Empty || id != instance.ToString("N"))
            return false;
        if (!portable)
            return drive == DriveType.Fixed && !Directory.Exists(store) && !record.ContainsKey("portableInstance") &&
                String.Equals(target, config, StringComparison.OrdinalIgnoreCase);

        string version = Text(record, "packageVersion");
        return record.Count == 7 && Regex.IsMatch(version, @"\A[0-9]+\.[0-9]+\.[0-9]+\z") &&
            Regex.IsMatch(Text(record, "packageManifestSha256"), @"\A[0-9a-f]{64}\z") &&
            MatchesPortableRecord(store, id, version, Digest(bytes));
    }

    // Only the current directory is authoritative. Do not resolve paths from
    // the record, consult a per-user installation, or probe the old location.
    private static bool MatchesPortableRecord(string store, string id, string version, string markerHash)
    {
        const int limit = 8 * 1024 * 1024;
        string path = Path.Combine(store, "installation.json");
        if (((File.GetAttributes(store) | File.GetAttributes(path)) & FileAttributes.ReparsePoint) != 0 ||
            File.Exists(Path.Combine(store, "pending.json"))) return false;
        var envelope = Parse(Utf8.GetString(ReadBounded(path, limit)), limit);
        string content = Text(envelope, "Content");
        if (content.Length == 0 || Digest(Utf8.GetBytes(content)) != Text(envelope, "Sha256")) return false;
        var state = Parse(content, limit);
        object files;
        if (Text(state, "Format") != "mpvnet-kit/portable/1" || Text(state, "Root") != "." ||
            Text(state, "Instance") != id || Text(state, "Version") != version ||
            !state.TryGetValue("Files", out files) || !(files is object[])) return false;
        foreach (object item in (object[])files)
        {
            var asset = item as Dictionary<string, object>;
            if (asset != null && Text(asset, "Name") == "player/portable_config/.mpvnet-kit-install.json")
                return Text(asset, "Hash") == markerHash;
        }
        return false;
    }

    private static string Digest(byte[] bytes)
    {
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    private static string Text(Dictionary<string, object> record, string key)
    {
        object value;
        return record.TryGetValue(key, out value) ? value as string ?? "" : "";
    }

    private static byte[] ReadBounded(string path, int limit)
    {
        using (var file = File.OpenRead(path))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length == 0 || file.Length > limit) throw new IOException();
            return reader.ReadBytes((int)file.Length);
        }
    }

    private static Dictionary<string, object> Parse(string text, int limit)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = limit, RecursionLimit = 12 };
        try
        {
            return json.DeserializeObject(text) as Dictionary<string, object> ?? throw new IOException();
        }
        catch (InvalidOperationException ex) { throw new IOException("Invalid installation record.", ex); }
    }

    private static bool IsLocalFile(string path)
    {
        // Require a drive-qualified ordinary file. Exclude device paths, UNC,
        // alternate streams, quotes and path normalization ambiguities.
        if (!Regex.IsMatch(path, @"\A[A-Za-z]:\\[^""*?<>:|/\x00-\x1f]+\z")) return false;
        foreach (string part in path.Substring(3).Split('\\'))
        {
            if (part.Length == 0 || part.Length > 255 || part.EndsWith(".") || part.EndsWith(" ") ||
                Regex.IsMatch(part, @"\A(?:CON|NUL|PRN|AUX|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|\z)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return false;
        }
        var drive = new DriveInfo(path.Substring(0, 3)).DriveType;
        if (drive != DriveType.Fixed && drive != DriveType.Removable &&
            drive != DriveType.CDRom && drive != DriveType.Ram)
            return false;
        // The player treats links and frameserver scripts specially. They are
        // not media associations and can redirect to a different input.
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".lnk": case ".url": case ".avs": case ".vpy":
            case ".cmd": case ".bat": case ".ps1": case ".exe":
                return false;
        }
        // Check a canonical path with the long-path prefix, but pass the
        // original drive-qualified filename to mpv.net without the prefix.
        return File.Exists(@"\\?\" + path);
    }

    private static string DecodeAbsolutePath(string argument)
    {
        string path = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(argument));
        string fullPath = Path.GetFullPath(path);
        if (!String.Equals(path, fullPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("An absolute path is required.");
        return fullPath;
    }

    private static int Refuse(string message = "请检查播放器和配置目录，或重新运行安装程序。")
    {
        MessageBox.Show(message, "无法启动 mpv.net",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return 1;
    }
}
