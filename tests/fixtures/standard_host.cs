// Offline adapter for exercising the production transaction without a user registry.
// All paths are relative to the new per-test working directory set by the Python test.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class ExitCleanup
    {
        internal static string Retire(string path, string digest, string id, bool removeRoot)
        {
            throw new Exception("The test runner must never be a removal target");
        }
    }

    internal static class CurrentUser
    {
        // Keep contention inside one fixture. Independent test runs and the real
        // installer must never block one another or share a Windows mutex.
        internal static string InstallationMutex => @"Local\mpvnet-kit.Test." + Token(LocalData);
        internal static string LocalData => Path.Combine(Environment.CurrentDirectory, "local");
        internal static string RoamingData => Path.Combine(Environment.CurrentDirectory, "roaming");
        internal static string Override;
        internal static IEnumerable<string> ConfigOverrides() { yield return Override; }
        internal static readonly Dictionary<string, ShellEntry> Values = new Dictionary<string, ShellEntry>(StringComparer.OrdinalIgnoreCase);
        internal static int Installations => Values.Values.Count(e => e.Name == "UninstallString");
        internal static bool Exists(string key) { return Values.Values.Any(a => Same(a.Key, key)); }
        internal static string Address(ShellEntry entry) { return entry.Key + "|" + entry.Name; }
        internal static ShellEntry Actual(ShellEntry item)
        {
            ShellEntry entry;
            return Values.TryGetValue(Address(item), out entry) ? entry : null;
        }
        internal static bool HasOtherWebHandler() { return Exists(@"Software\Classes\ush"); }
        internal static bool ExtraHandler;
        internal static bool WebProtocolExclusive() => !ExtraHandler;
        internal static bool EffectiveWebCommand() { return false; }
        internal static void Store(ShellEntry address, ShellEntry wanted)
        {
            if (wanted == null) Values.Remove(Address(address));
            else Values[Address(address)] = wanted;
        }
        internal static void DeleteEmptyKey(string path) { }
    }

    internal static class WindowsShell
    {
        internal static IEnumerable<ShellEntry> Registration(InstallLocation l, SetupOptions o, string version, string id) =>
            ShellTemplates.Registration(l, o, version, id);
        internal static void OpenDefaults() { throw new NotSupportedException(); }
        internal static string ShortcutPath(bool desktop) =>
            Path.Combine(Environment.CurrentDirectory, desktop ? "desktop" : "start", "test.lnk");
        internal static bool MatchesShortcut(InstallLocation l, string file) => ShellTemplates.MatchesShortcut(l, file);
        internal static void CreateShortcut(InstallLocation l, string file) => ShellTemplates.CreateShortcut(l, file);
        internal static void Refresh() { }
    }

    internal sealed class PackageBundle : IDisposable
    {
        internal static string SourceFolder => Path.GetDirectoryName(typeof(PackageBundle).Assembly.Location);
        internal static string Media => Path.Combine(SourceFolder, Version + ".zip");
        internal static string LocalHelper;
        internal static string SelfPath => HasPayload ? Media : LocalHelper ??
            Path.Combine(Environment.CurrentDirectory, "player root", Maintenance);
        internal static string Version { get; set; } = "1.0.0";
        internal static bool HasPayload { get; set; } = true;
        internal static string PlayerVersion => "7.1.2.0";
        internal static string PayloadHash => FileHash(Media);
        internal static string ManifestHash => Hash(Utf8.GetBytes("manifest"));
        internal static string PlayerHash => Hash(Utf8.GetBytes("player"));
        internal static string CoreHash => Hash(Utf8.GetBytes("core"));
        internal static string LauncherHash => Hash(Utf8.GetBytes("launcher"));
        internal static long PayloadBytes => new FileInfo(Media).Length;
        internal static long AddonBytes(SetupOptions o) { return o.Register ? PayloadBytes : 0; }
        internal static long EstimateBytes(bool ffmpeg, bool python, bool online, bool web) { return PayloadBytes; }
        internal static byte[] GetMaintenanceBytes() { return Utf8.GetBytes("maintenance " + Version); }
        internal ZipArchive Archive { get; private set; }
        internal string EntryHash(string name)
        {
            using (var stream = Archive.GetEntry(name).Open())
            using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); return Hash(buffer.ToArray()); }
        }
        string openedPath;
        internal string ManifestDigest => ManifestHash;
        internal static PackageBundle Open(string path, Installation target = null)
        {
            Check(FileHash(path) == (target?.Payload ?? PayloadHash) &&
                new FileInfo(path).Length == (target?.Size ?? PayloadBytes), "wrong media");
            return new PackageBundle { openedPath = path, Archive = new ZipArchive(File.OpenRead(path), ZipArchiveMode.Read) };
        }
        internal void CopyPayloadTo(Stream output)
        {
            using (Stream input = File.OpenRead(openedPath)) input.CopyTo(output);
        }
        public void Dispose() { Archive.Dispose(); }
    }
}
