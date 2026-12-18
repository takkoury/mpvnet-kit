using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MpvNetKit.Setup
{
    // Only the standard edition advertises a player. Add-ons optionally
    // register their own maintenance entry and never claim the host's types.
    internal static class WindowsShell
    {
        private const string Name = "mpvnet-kit";
        private const string Capabilities = @"Software\mpvnet-kit\Capabilities";
        private const string Classes = @"Software\Classes\";
        private const string LegacyApplication = Classes + @"Applications\KitPlayerLaunch.exe";
        private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\mpvnet-kit-";

        // Based on mpv 0.41 video-exts/audio-exts with common mpv.net formats.
        // Do not advertise frame-server scripts, images, discs or shell links.
        private const string Video = "3g2 3gp asf avi f4v flv h264 h265 hevc ivf m2t m2ts m2v m4v mj2 mkv mov mp4 mpeg mpg mts mxf ogv rm rmvb ts vob webm wmv y4m";
        private const string Audio = "aac ac3 aif aiff alac ape au dts eac3 flac m4a mka mp2 mp3 mpa oga ogg ogm opus thd wav wma wv";
        private const string Playlists = "m3u m3u8 pls";

        // Preserve the old byte-for-byte contract for ownership checks and rollback.
        // Direct shortcuts need no arguments, even in a folder named %TEMP%.
        internal static string LaunchArguments(InstallLocation location)
        {
            if (!location.LegacyLauncher) return "";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(location.Player)) + " " +
                   Convert.ToBase64String(Encoding.UTF8.GetBytes(location.Config));
        }

        // All paths are relative to HKCU. The caller owns the snapshot, writes
        // and rollback. The default value of .ext and UserChoice are never set.
        internal static IEnumerable<ShellEntry> Registration(InstallLocation location, SetupOptions options, string version, string id)
        {
            if (location.Portable || (location.Addon && !options.Register)) yield break;
            if (!Regex.IsMatch(id, @"\A[a-zA-Z0-9_-]{1,64}\z"))
                throw new ArgumentException("无法识别安装记录。");
            if (!String.Equals(Path.GetFullPath(location.Root), location.Root, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetFullPath(location.Maintenance), location.Maintenance, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("安装位置必须是完整路径。");

            string icon = "\"" + (location.Addon ? location.Maintenance : location.Player) + "\",0";
            if (!location.Addon && (options.Video || options.Audio || options.Playlists))
            {
                // Applications\mpvnet.exe is shared by every copy of the upstream
                // player. Only our own ProgIDs may advertise the direct command.
                bool legacy = location.LegacyLauncher;
                string command = "\"" + location.Player + "\" \"%1\"";
                if (legacy)
                {
                    command = "\"" + location.Launcher + "\" " + LaunchArguments(location) + " \"%1\"";
                    yield return new ShellEntry(LegacyApplication, "FriendlyAppName", Name);
                    yield return new ShellEntry(LegacyApplication + @"\shell\open\command", "", command);
                }
                yield return new ShellEntry(Capabilities, "ApplicationName", Name);
                yield return new ShellEntry(Capabilities, "ApplicationDescription", "使用 mpv.net 和 mpvnet-kit 播放本地媒体。");
                yield return new ShellEntry(Capabilities, "ApplicationIcon", icon);
                if (options.Video)
                    foreach (var value in FileTypes("Video", "视频", Video, icon, command, legacy)) yield return value;
                if (options.Audio)
                    foreach (var value in FileTypes("Audio", "音频", Audio, icon, command, legacy)) yield return value;
                if (options.Playlists)
                    foreach (var value in FileTypes("Playlist", "播放列表", Playlists, icon, command, legacy)) yield return value;
                yield return new ShellEntry(@"Software\RegisteredApplications", Name, Capabilities);
            }

            // An add-on owns its private maintenance directory, not the
            // existing player. Show that player's location to distinguish copies.
            string key = Uninstall + (location.Addon ? "addon-" : "") + id;
            string display = location.Addon ? Name + " 加装（" + location.Root + "）" : Name;
            string directory = location.Addon ? Path.GetDirectoryName(location.Maintenance) : location.Root;
            string maintenance = "\"" + location.Maintenance + "\"";
            yield return new ShellEntry(key, "DisplayName", display);
            yield return new ShellEntry(key, "DisplayVersion", version);
            yield return new ShellEntry(key, "Publisher", Name);
            yield return new ShellEntry(key, "InstallLocation", directory);
            yield return new ShellEntry(key, "DisplayIcon", icon);
            yield return new ShellEntry(key, "ModifyPath", maintenance + " --manage");
            yield return new ShellEntry(key, "UninstallString", maintenance + " --uninstall");
        }

        private static IEnumerable<ShellEntry> FileTypes(string category, string label, string extensions, string icon,
                                                          string command, bool legacy)
        {
            string progId = "MpvNetKit." + category + ".1";
            string key = Classes + progId;
            yield return new ShellEntry(key, "", Name + " " + label);
            yield return new ShellEntry(key, "AllowSilentDefaultTakeOver", "", RegistryValueKind.None);
            yield return new ShellEntry(key + @"\DefaultIcon", "", icon);
            yield return new ShellEntry(key + @"\Application", "ApplicationName", Name);
            yield return new ShellEntry(key + @"\Application", "ApplicationIcon", icon);
            yield return new ShellEntry(key + @"\shell\open\command", "", command);
            foreach (string suffix in extensions.Split(' '))
            {
                string extension = "." + suffix;
                if (legacy) yield return new ShellEntry(LegacyApplication + @"\SupportedTypes", extension, "");
                yield return new ShellEntry(Capabilities + @"\FileAssociations", extension, progId);
                yield return new ShellEntry(Classes + extension + @"\OpenWithProgids", progId, "", RegistryValueKind.None);
            }
        }

        internal static string ShortcutPath(bool desktop)
        {
            var folder = desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs;
            string directory = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
            if (String.IsNullOrEmpty(directory)) throw new IOException("找不到当前用户的快捷方式目录。");
            return Path.Combine(directory, Name + ".lnk");
        }

        internal static void CreateShortcut(InstallLocation location, string destination)
        {
            if (location.Addon) throw new ArgumentException("加装套件不创建播放器快捷方式。");
            if (!Path.GetExtension(destination).Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFullPath(destination).Equals(destination, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("需要指定新的快捷方式文件。");
            byte[] bytes = ShortcutBytes(location);
            using (var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.Write(bytes, 0, bytes.Length);
        }

        private static byte[] ShortcutBytes(InstallLocation location)
        {
            // Two different drives may reuse a letter. The description is also
            // part of the ownership check after Windows refreshes link metadata.
            string description = location.Portable ? Name + " 便携版 · " + location.PortableInstance : Name;
            string target = location.LegacyLauncher ? location.Launcher : location.Player;
            return ShellLinkWriter.Build(target, LaunchArguments(location), location.Player, description);
        }

        internal static bool MatchesShortcut(InstallLocation location, string path)
        {
            if (location.Addon) return false;
            try
            {
                if (String.IsNullOrEmpty(path) || !Regex.IsMatch(path, @"\A[A-Za-z]:\\[^:]+\.lnk\z", RegexOptions.IgnoreCase) ||
                    !Path.GetFullPath(path).Equals(path, StringComparison.OrdinalIgnoreCase) ||
                    new DriveInfo(path.Substring(0, 3)).DriveType != DriveType.Fixed)
                    return false;
                for (int end = path.IndexOf('\\', 3); end >= 0; end = path.IndexOf('\\', end + 1))
                    if ((File.GetAttributes(path.Substring(0, end)) & FileAttributes.ReparsePoint) != 0) return false;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;

                var expected = ShortcutBytes(location);
                using (var file = File.OpenRead(path))
                {
                    if (file.Length != expected.Length) return false;
                    // MS-SHLLINK §2.1: the Shell may refresh the target's
                    // archive/normal attributes, timestamps and size. Require
                    // every other byte, including the entire ID list, flags,
                    // strings and extra data, to match our freshly built link.
                    for (int i = 0; i < expected.Length; i++)
                    {
                        int difference = file.ReadByte() ^ expected[i];
                        if (i == 24) difference &= ~0xa0;
                        if (difference != 0 && (i < 28 || i >= 56)) return false;
                    }
                }
                return true;
            }
            catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException ||
                e is NotSupportedException || e is COMException || e is System.Security.SecurityException)
            {
                return false;
            }
        }

        internal static void OpenDefaults()
        {
            const string page = "ms-settings:defaultapps";
            try { OpenSettings(page + "?registeredAppUser=" + Uri.EscapeDataString(Name)); }
            catch (Win32Exception) { OpenSettings(page); }
        }

        private static void OpenSettings(string uri)
        {
            using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })) { }
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern void SHChangeNotify(uint change, uint flags, IntPtr item1, IntPtr item2);

        // Notify the shell after a successful commit or completed rollback.
        internal static void Refresh()
        {
            const uint associationChanged = 0x08000000, idList = 0x0000, flushNoWait = 0x2000;
            SHChangeNotify(associationChanged, idList | flushNoWait, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
