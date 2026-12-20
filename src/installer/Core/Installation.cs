using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // Persisted in installation, original and undo-update records. Keep the
    // existing numeric IDs stable, including the portable ZIP inventory.
    internal enum Part
    {
        Base = 0,
        Ffmpeg = 1,
        Python = 2,
        Online = 3,
        Web = 4,
        Desktop = 5,
        StartMenu = 6
    }

    internal sealed class Asset
    {
        public string Name { get; set; }
        public string Hash { get; set; }
        public Part Part { get; set; }
        public string Archive { get; set; }
    }

    internal sealed class Installation
    {
        public string Format { get; set; }
        public string Instance { get; set; }
        public string Root { get; set; }
        public string Version { get; set; }
        public string Payload { get; set; }
        public long Size { get; set; }
        public string KitPlayerHash { get; set; }
        public string KitCoreHash { get; set; }
        public string MaintenanceVersion { get; set; }
        public UndoUpdate Previous { get; set; }
        public SetupOptions Options { get; set; }
        public List<Asset> Files { get; set; } = new List<Asset>();
        public List<string> Directories { get; set; } = new List<string>();
        public List<string> RegistryKeys { get; set; } = new List<string>();
        public string DesktopPath { get; set; }
        public string StartPath { get; set; }
        public string ConfigPath { get; set; }
        public string HostHash { get; set; }
        public string HostVersion { get; set; }
        public List<Original> Originals { get; set; }
        public string WebBinding { get; set; }
        public string LinkBinding { get; set; }

        // v1 records require the original launcher and registration template.
        // A native update never relocates an existing player or its profile.
        internal const string LegacyStandard = "mpvnet-kit/standard/1";
        internal const string Standard = "mpvnet-kit/standard/2";
        internal const string AddonFormat = AddonTarget.Format;
        internal const string LegacyPortableFormat = "mpvnet-kit/portable/1";
        internal const string NestedPortableFormat = "mpvnet-kit/portable/nested/2";
        internal const string PortableFormat = "mpvnet-kit/portable/2";
        internal bool Addon => Format == AddonFormat;
        internal bool Portable => FlatPortable || Format == NestedPortableFormat || Format == LegacyPortableFormat;
        internal bool FlatPortable => Format == PortableFormat;
        internal bool LegacyLauncher => Format == LegacyStandard || Format == LegacyPortableFormat;
        internal bool Supported => Format == Standard || Format == LegacyStandard || Addon || Portable;
        internal bool KeepPackage => !Portable && (!Addon || Options.Register);
        private InstallStore portableStore;
        internal InstallStore Store => Portable ? portableStore : Addon ? InstallStore.ForAddon(Root) : InstallStore.Standard;
        internal string PhysicalRoot => Portable ? portableStore.SelectedRoot : Root;
        internal InstallLocation Location() => new InstallLocation(PhysicalRoot, Addon, ConfigPath,
            Addon ? Store.Helper : null, Portable, Portable ? PortableFolder.WindowsId(this) : null, LegacyLauncher, FlatPortable);

        // The actual location is supplied by the caller or the running local helper.
        // Never assign a portable absolute path from JSON, including recovery records.
        internal void Bind(InstallStore store)
        {
            Check(Portable == store.Portable && (!Portable || Root == "."), "安装记录与所选安装方式不符。");
            if (Portable) portableStore = store;
        }
        internal Asset Find(string name) { return Files.FirstOrDefault(f => Same(f.Name, name)); }

        internal static Installation Load(InstallStore store = null)
        {
            store = store ?? InstallStore.Standard;
            var current = Read<Installation>(store.Record);
            current?.Bind(store);
            if (current != null) current.Validate();
            store.Match(current);
            return current;
        }

        internal static bool Includes(SetupOptions o, Part part)
        {
            switch (part)
            {
                case Part.Base: return true;
                case Part.Ffmpeg: return o.Ffmpeg;
                case Part.Python: return o.Python;
                case Part.Online: return o.Online;
                case Part.Web: return o.Web;
                case Part.Desktop: return o.Desktop;
                case Part.StartMenu: return o.StartMenu;
                default: return false;
            }
        }

        internal static bool Fits(string name, Part part)
        {
            switch (part)
            {
                case Part.Base:
                    return name == Maintenance || name == Launcher || name == Identity ||
                        name == "LICENSE" || name == "LICENSES.md" || name.StartsWith("licenses/", StringComparison.Ordinal) ||
                        (name.StartsWith("player/", StringComparison.Ordinal) && !Personal.IsPersonal(name) &&
                         !name.StartsWith(Config + "kit-tools/", StringComparison.OrdinalIgnoreCase) &&
                         !Same(name, Config + "yt-dlp.exe") && !Same(name, "player/KitWebPlayer.exe"));
                case Part.Ffmpeg: return name == Config + "kit-tools/ffmpeg/ffmpeg.exe";
                case Part.Python: return name.StartsWith(Config + "kit-tools/python/", StringComparison.Ordinal);
                case Part.Online: return name == Config + "yt-dlp.exe" || name == Config + "kit-tools/deno/deno.exe";
                case Part.Web: return name == "player/KitWebPlayer.exe" || name == "web/url-scheme-handler.exe" ||
                        name == "web/vcruntime140.dll" || name == "web/config.json" ||
                        name.StartsWith(Config + "kit-tools/browser/", StringComparison.Ordinal);
                case Part.Desktop: return name == Desktop;
                case Part.StartMenu: return name == Menu;
                default: return false;
            }
        }

        internal string PathFor(string name)
        {
            if (Addon) return AddonTarget.Resolve(this, name);
            if (name == Desktop || name == Menu)
            {
                if (Portable) return PortableFolder.Shortcut(name);
                string stored = name == Desktop ? DesktopPath : StartPath;
                Check(Same(stored, WindowsShell.ShortcutPath(name == Desktop)),
                    "快捷方式目录已移动，请检查原位置后重试。");
                return Local(stored);
            }
            return Child(PhysicalRoot, FlatPortable ? PortableFolder.FlatName(name) : name);
        }

        internal string DirectoryPath(string name)
        {
            if (Addon) return AddonTarget.DirectoryPath(this, name);
            return name == "" ? PhysicalRoot : Child(PhysicalRoot, FlatPortable ? PortableFolder.FlatName(name) : name);
        }

        internal IEnumerable<string> OwnedFolders()
        {
            var folders = PossibleDirectories(Files);
            if (FlatPortable) return folders.Where(d => d != "player");
            // The host root, player, watch history and shader cache were never ours.
            return !Addon ? folders : folders.Where(d => d != "" && d != "player" &&
                d != Config + "cache" && d != Config + "watch_later");
        }

        internal static IEnumerable<string> PossibleDirectories(IEnumerable<Asset> files)
        {
            // These exact runtime folders may be created only after the first playback.
            var values = new HashSet<string>(Names) { "", Config + "cache", Config + "watch_later" };
            foreach (var f in files)
            {
                string path = f.Name;
                int i;
                while ((i = path.LastIndexOf('/')) >= 0)
                {
                    path = path.Substring(0, i);
                    values.Add(path);
                }
            }
            return values;
        }

        internal void Validate()
        {
            const string bad = "安装记录不完整，无法安全维护。请保留现有文件。";
            Check(Supported && Instance != null && Id.IsMatch(Instance) && Options != null &&
                  Version != null && Regex.IsMatch(Version, @"\A[0-9]+\.[0-9]+\.[0-9]+\z") &&
                  Payload != null && Digest.IsMatch(Payload) && Size > 0 && Files != null &&
                  (KitPlayerHash == null || Digest.IsMatch(KitPlayerHash)) &&
                  (KitCoreHash == null || Digest.IsMatch(KitCoreHash)) &&
                  (MaintenanceVersion == null || System.Version.TryParse(MaintenanceVersion, out _)) &&
                  Files.Count > 0 && Files.Count <= 5000 && Directories != null && RegistryKeys != null &&
                  (Portable ? Root == "." && portableStore != null : Same(Root, InstallRoot(Root))), bad);
            if (Portable) PortableFolder.Validate(this);
            else Check(WebBinding == null && LinkBinding == null, bad);
            if (Addon)
            {
                AddonTarget.ValidateConfig(Root, ConfigPath);
                AddonTarget.RequireOptions(Options);
                Check(HostHash != null && Digest.IsMatch(HostHash) && !string.IsNullOrEmpty(HostVersion) &&
                      DesktopPath == null && StartPath == null, bad);
                Original.Validate(this);
            }
            else Check(ConfigPath == null && HostHash == null && HostVersion == null && Originals == null &&
                       !Options.Register, bad);
            var seen = new HashSet<string>(Names);
            foreach (var asset in Files)
            {
                Check(asset != null && asset.Name != null && seen.Add(asset.Name) &&
                      asset.Hash != null && Digest.IsMatch(asset.Hash) && Includes(Options, asset.Part) &&
                      (asset.Archive == null || Digest.IsMatch(asset.Archive)) &&
                      Fits(asset.Name, asset.Part), bad);
                if ((asset.Name != Desktop && asset.Name != Menu) || PortableFolder.BoundLinks(this))
                    PathFor(asset.Name);
            }
            foreach (var important in Addon ? new[] { Maintenance, Identity, Config + "mpv.conf" } :
                                             new[] { Player, Core, Maintenance, Identity, Config + "mpv.conf" })
                Check(seen.Contains(important), bad);
            Check(seen.Contains(Launcher) == LegacyLauncher &&
                  seen.Contains(Desktop) == Options.Desktop && seen.Contains(Menu) == Options.StartMenu &&
                  seen.Contains(Config + "yt-dlp.exe") == Options.Online &&
                  seen.Contains(Config + "kit-tools/python/python.exe") == Options.Python &&
                  seen.Contains(Config + "kit-tools/ffmpeg/ffmpeg.exe") == Options.Ffmpeg &&
                  seen.Contains(Config + "kit-tools/browser/selected.txt") == Options.Web, bad);
            var allowed = new HashSet<string>(OwnedFolders(), Names);
            Check(Directories.All(allowed.Contains), bad);
            var keys = RegistryPlan.Parents(RegistryPlan.Expected(this, true));
            Check(RegistryKeys.All(keys.Contains), bad);
            Previous?.Validate(this);
        }

        internal void VerifyIdentity()
        {
            var proof = Find(Identity);
            Check(proof != null && FileHash(PathFor(Identity)) == proof.Hash,
                  "无法确认这里仍是原来的安装。请将原目录和安装记录放回原处，现有文件不会被接管。");
        }

        // .NET Framework can return a ProcessModule with no backing data
        // while a process is starting or exiting. Confine that race to the
        // property read; a live process with no verifiable path still blocks.
        static string ImagePath(Process process)
        {
            try { return process.MainModule?.FileName; }
            catch (NullReferenceException) { return null; }
        }

        internal void RequireIdle()
        {
            foreach (string name in new[] { "mpvnet", "KitWebPlayer", "KitPlayerLaunch" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        try
                        {
                            string file = ImagePath(process);
                            if (string.IsNullOrEmpty(file))
                            {
                                if (process.WaitForExit(150)) continue;
                                process.Refresh();
                                file = ImagePath(process);
                            }
                            Check(!string.IsNullOrEmpty(file), "暂时无法确认播放器的位置，请关闭播放器后再试。");
                            if (Under(file, PhysicalRoot) || (Addon && Same(ConfigPath, AddonTarget.Roaming)))
                                throw new SetupException("请先关闭使用此处配置的 mpv.net，再重试。");
                        }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                }
            }
        }
    }

    internal sealed class RetainedProfile
    {
        public string Root { get; set; }
        public string Instance { get; set; }
        public List<string> Directories { get; set; } = new List<string>();
    }

    // Explicit names only. Other media, downloads, custom history paths and exports never enter the plan.
    internal static class Personal
    {
        private static readonly string[] UserNames = {
            "mpvnet-user.json", "script-opts/mpvnet-local.conf", "watch_history.jsonl",
            ".mpvnet-kit-update.json", "settings.xml"
        };
        private const string ProgressFolder = Config + "watch_later/";
        private const string CacheFolder = Config + "cache/";
        private static readonly Regex Shader = new Regex(@"\Ashader_[a-f0-9]{16}\z");
        private static readonly Regex ProgressFile = new Regex(@"\A[0-9A-Fa-f]{32}\z");

        internal static bool IsPersonal(string relative)
        {
            if (!relative.StartsWith(Config, StringComparison.OrdinalIgnoreCase)) return false;
            return UserNames.Contains(relative.Substring(Config.Length), Names) ||
                (relative.StartsWith(ProgressFolder, StringComparison.OrdinalIgnoreCase) &&
                 ProgressFile.IsMatch(relative.Substring(ProgressFolder.Length))) ||
                (relative.StartsWith(CacheFolder, StringComparison.OrdinalIgnoreCase) &&
                 Shader.IsMatch(relative.Substring(CacheFolder.Length)));
        }

        internal static IEnumerable<string> Present(Installation item)
        {
            foreach (string name in UserNames)
                if (File.Exists(item.PathFor(Config + name))) yield return Config + name;
            foreach (string folder in new[] { ProgressFolder, CacheFolder })
            {
                string dir = item.DirectoryPath(folder.TrimEnd('/'));
                if (!Directory.Exists(dir)) continue;
                foreach (string path in Directory.EnumerateFiles(dir))
                {
                    string name = folder + Path.GetFileName(path);
                    if (!IsPersonal(name)) continue;
                    NoLinks(path);
                    yield return name;
                }
            }
        }

        internal static bool IsProfileDirectory(string dir)
        {
            return dir == "" || Same(dir, "player") || Same(dir, Config.TrimEnd('/')) ||
                Same(dir, Config + "script-opts") || Same(dir, Config + "cache") || Same(dir, Config + "watch_later");
        }

        internal static bool CheckNewRoot(string root)
        {
            if (!Directory.Exists(root) || !Directory.EnumerateFileSystemEntries(root).Any()) return false;
            var previous = Read<RetainedProfile>(Saved);
            Check(previous != null && previous.Instance != null && Id.IsMatch(previous.Instance) &&
                  Same(previous.Root, root) && !File.Exists(Child(root, Player)) &&
                  !File.Exists(Child(root, Identity)) && !File.Exists(Child(root, Maintenance)),
                  "安装目录里已有文件。请选择空文件夹，原播放器和配置不会被改动。");
            // A previous uninstallation retained this profile. Refuse any unknown new program or script.
            CheckRetainedTree(root, "");
            return true;
        }

        private static void CheckRetainedTree(string root, string relative)
        {
            string dir = relative == "" ? root : Child(root, relative);
            foreach (string path in Directory.EnumerateFileSystemEntries(dir))
            {
                NoLinks(path);
                string rel = (relative == "" ? "" : relative + "/") + Path.GetFileName(path);
                if (Directory.Exists(path) && IsProfileDirectory(rel))
                    CheckRetainedTree(root, rel);
                else
                    Check(File.Exists(path) && IsPersonal(rel), "原目录中还有其他文件，请先将它们移出或另选空目录。\n" + path);
            }
        }
    }
}
