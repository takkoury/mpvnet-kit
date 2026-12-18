using System;
using System.IO;
using Microsoft.Win32;

namespace MpvNetKit.Setup
{
    internal sealed class SetupOptions
    {
        public bool Ffmpeg { get; set; }
        public bool Python { get; set; }
        public bool Online { get; set; }
        public bool Bilibili { get; set; }
        public bool YouTube { get; set; }
        public bool Video { get; set; }
        public bool Audio { get; set; }
        public bool Playlists { get; set; }
        public bool Desktop { get; set; }
        public bool StartMenu { get; set; }
        public bool Register { get; set; }
        public bool Web { get { return Bilibili || YouTube; } }

        public SetupOptions Copy() { return (SetupOptions)MemberwiseClone(); }

        public static SetupOptions Recommended()
        {
            return new SetupOptions { Ffmpeg = true, Python = true, Online = true,
                Bilibili = true, YouTube = true, Video = true, Playlists = true };
        }
    }

    internal sealed class InstallLocation
    {
        public string Root { get; private set; }
        public bool Addon { get; private set; }
        public bool Portable { get; private set; }
        public string PortableInstance { get; private set; }
        public bool LegacyLauncher { get; private set; }
        public bool FlatPortable { get; private set; }
        public string Player { get { return Path.Combine(Root, Addon || FlatPortable ? "mpvnet.exe" : @"player\mpvnet.exe"); } }
        public string Config { get; private set; }
        public string Launcher { get { return Path.Combine(Root, "KitPlayerLaunch.exe"); } }
        public string Maintenance { get; private set; }
        public InstallLocation(string root, bool addon = false, string config = null, string maintenance = null,
                               bool portable = false, string portableInstance = null,
                               bool legacyLauncher = false, bool flatPortable = false)
        {
            Root = root;
            Addon = addon;
            Portable = portable;
            PortableInstance = portableInstance;
            LegacyLauncher = legacyLauncher;
            FlatPortable = flatPortable;
            Config = addon ? config : Path.Combine(Path.GetDirectoryName(Player), "portable_config");
            Maintenance = maintenance ?? Path.Combine(root, "mpvnet-kit.exe");
        }
    }

    internal sealed class ShellEntry
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Value { get; set; }
        public RegistryValueKind Kind { get; set; }
        public ShellEntry() { }
        public ShellEntry(string key, string name, string value, RegistryValueKind kind = RegistryValueKind.String)
        {
            Key = key;
            Name = name;
            Value = value;
            Kind = kind;
        }
    }

    internal enum SetupAction { Install, Modify, Repair, Update, Uninstall, Recover, Rollback }

    internal sealed class SetupSnapshot
    {
        public bool Portable { get; set; }
        public bool FlatPortable { get; set; }
        public bool CanRebindWeb { get; set; }
        public bool CanSwitchWeb { get; set; }
        public string PreviousVersion { get; set; }
        public bool Addon { get; set; }
        public bool CanSelect { get; set; }
        public string ConfigPath { get; set; }
        public string MaintenancePath { get; set; }
        public bool Installed { get; set; }
        public bool CanUpdate { get; set; }
        public bool SavesPreviousVersion { get; set; }
        public bool Pending { get; set; }
        public bool CacheAvailable { get; set; }
        public bool HasSource { get; set; }
        public bool CanLaunch { get; set; }
        public string Root { get; set; }
        public string Version { get; set; }
        public string InstalledVersion { get; set; }
        public string PlayerVersion { get; set; }
        public long PackageBytes { get; set; }
        internal Func<SetupOptions, long> Estimate { get; set; }
        public long EstimateBytes(SetupOptions options) { return Estimate?.Invoke(options) ?? 0L; }
        public SetupOptions Options { get; set; }
        public string Notice { get; set; }
    }

    internal sealed class SetupRequest
    {
        public bool RebindWeb { get; set; }
        public bool SwitchWeb { get; set; }
        public SetupAction Action { get; set; }
        public string Root { get; set; }
        public SetupOptions Options { get; set; }
        public string SourcePath { get; set; }
        public bool Purge { get; set; }
    }

    internal sealed class SetupPlan
    {
        public SetupRequest Request { get; set; }
        public string WebSwitchFrom { get; set; }
        public int MissingFiles { get; set; }
        public bool NeedsSource { get; set; }
        public bool HasChanges { get; set; }
        public string[] Changes { get; set; } = new string[0];
        public string[] Warnings { get; set; } = new string[0];
        internal string Token { get; set; }
        internal string Instance { get; set; }
    }

    internal sealed class SetupProgress
    {
        public int Percent { get; set; }
        public string Message { get; set; }
    }

    internal sealed class SetupResult
    {
        public SetupSnapshot State { get; set; }
        public string Message { get; set; }
        public string[] Warnings { get; set; } = new string[0];
    }

    // Both the WPF window and the unattended command use the same preflight and receipt.
    internal abstract class SetupServices
    {
        public abstract SetupServices SelectPortable(string root);
        public abstract SetupServices SelectPlayer(string playerPath);
        public abstract SetupSnapshot Read();
        public abstract SetupPlan Preview(SetupRequest request);
        public abstract SetupResult Execute(SetupPlan plan, IProgress<SetupProgress> progress);
        public abstract void Launch();
        public abstract void OpenDefaults();
        public abstract void OpenGuide();
        public abstract void OpenFolder();
    }
}
