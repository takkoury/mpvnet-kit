using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // Only the two native mpv.net locations can own an add-on. Never follow a
    // path supplied by an old receipt, adapter binding or MPVNET_HOME override.
    internal static class AddonTarget
    {
        internal const string Format = "mpvnet-kit/addon/1";
        const string Adapter = "player/KitWebPlayer.exe";
        internal static string Portable(string root) => Child(root, "portable_config");
        internal static string Roaming => Local(Path.Combine(CurrentUser.RoamingData, "mpv.net"));

        internal static string Locate(string root)
        {
            string local = Portable(root);
            Check(!File.Exists(local), "播放器旁的 portable_config 不是文件夹。请先检查这里的配置。");
            Check(!CurrentUser.ConfigOverrides().Any(value => !string.IsNullOrWhiteSpace(value)),
                "检测到 MPVNET_HOME。多份播放器可能正在使用同一配置。请先确认并取消共享设置，再重试。");
            return Directory.Exists(local) ? local : Roaming;
        }

        internal static void ValidateConfig(string root, string config)
        {
            Check(config != null && (Same(config, Portable(root)) || Same(config, Roaming)) &&
                  !Under(root, config) && !Under(config, Path.GetDirectoryName(Data)),
                  "无法核实加装时的配置目录。现有文件已保留。");
            NoLinks(config);
        }

        internal static LegacyInstallation CheckTarget(string root, string config, bool fresh)
        {
            ValidateConfig(root, config);
            CheckLegacy(config);
            Check(Same(config, Locate(root)), "这份播放器实际使用的配置目录已改变。请恢复原来的配置位置再试。");
            if (!fresh) return null;
            PortableFolder.CheckOutside(root, true);
            PortableFolder.CheckOutside(config, true);
            InstallStore.CheckVacant(root, config);
            return LegacyInstallation.Inspect(config);
        }

        internal static void CheckLegacy(string config)
        {
            var marker = Child(config, ".mpvnet-kit-operation.json");
            Check(!File.Exists(marker) && !Directory.Exists(marker),
                  "配置目录里有未完成的旧版操作。请先用原来的维护程序恢复。\n" + config);
        }

        internal static string InspectPlayer(string root, out string version)
        {
            string player = Child(root, "mpvnet.exe");
            string hash = FileHash(player);
            Check(hash != null && File.Exists(Child(root, "libmpv-2.dll")),
                  "请选择完整的 mpv.net 播放器，目录中需要有 mpvnet.exe 和 libmpv-2.dll。");
            version = PackageBundle.PlayerVersion;
            if (hash != PackageBundle.PlayerHash)
            {
                var info = FileVersionInfo.GetVersionInfo(player);
                Check((Same(info.ProductName, "mpv.net") || Same(info.ProductName, "mpvnet")) &&
                      !string.IsNullOrEmpty(info.FileVersion),
                      "无法确认这是 mpv.net 播放器。请检查所选的 mpvnet.exe。");
                version = info.FileVersion;
            }
            return hash;
        }

        internal static void RequireOptions(SetupOptions options)
        {
            Check(!options.Video && !options.Audio && !options.Playlists && !options.Desktop && !options.StartMenu,
                  "加装套件不会更改播放器的打开方式或快捷方式。");
        }

        internal static bool ManagedName(string name)
        {
            // Logical package names stay the same in both layouts. Only this mapping
            // can select a target outside the private maintenance directory.
            return name == Maintenance || name == Adapter || name == "LICENSE" || name == "LICENSES.md" ||
                   name.StartsWith("licenses/", StringComparison.Ordinal) ||
                   name.StartsWith(Config, StringComparison.Ordinal) ||
                   name.StartsWith("web/", StringComparison.Ordinal);
        }

        internal static string Resolve(Installation item, string name)
        {
            Check(ManagedName(name), "这个文件不属于加装套件。\n" + name);
            if (name.StartsWith(Config, StringComparison.Ordinal))
                return Child(item.ConfigPath, name.Substring(Config.Length));
            if (name == Adapter) return Child(item.Root, "KitWebPlayer.exe");
            return Child(item.Store.Data, name);
        }

        internal static string DirectoryPath(Installation item, string dir)
        {
            if (dir == Config.TrimEnd('/')) return item.ConfigPath;
            if (dir.StartsWith(Config, StringComparison.Ordinal))
                return Child(item.ConfigPath, dir.Substring(Config.Length));
            Check(dir == "web" || dir == "licenses" || dir.StartsWith("licenses/", StringComparison.Ordinal),
                  "无法确认加装目录的范围。");
            return Child(item.Store.Data, dir);
        }

        internal static bool CanReplace(string name)
        {
            return !Same(name, Identity) && !Personal.IsPersonal(name) &&
                   (name == Adapter || name.StartsWith(Config, StringComparison.Ordinal));
        }
    }
}
