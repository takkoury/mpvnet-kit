using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;
using static MpvNetKit.Setup.CurrentUser;

namespace MpvNetKit.Setup
{
    // Fixed installations keep their own adapter mappings. A portable mapping
    // must retire with its command because the folder can move at any time.
    internal static partial class RegistryPlan
    {
        const string Conflict = "无法确认当前网页关联属于哪份安装。请先在原程序中取消关联，或暂不启用网页播放。";
        static readonly ShellEntry Command = new ShellEntry(WebCommand, "", "");
        static readonly ShellEntry Owner = new ShellEntry(PortableOwner, "Instance", "");
        static readonly HashSet<string> WebKeys = Parents(new[] { Command, Owner, new ShellEntry(WebPlayer, "", "") });

        static bool Shared(ShellEntry e) => Protocol(e) || Same(e.Key, PortableOwner);
        static bool DistinctPlayers(Installation source, Installation next) =>
            PortableFolder.WindowsId(source) != PortableFolder.WindowsId(next) &&
            !Same(source.Location().Player, next.Location().Player);
        static bool SwitchValue(ShellEntry e) => EqualAddress(e, Command) || EqualAddress(e, Owner);
        static bool EqualAddress(ShellEntry e, ShellEntry address) => e != null && Same(e.Key, address.Key) && Same(e.Name, address.Name);
        static ShellEntry Mapping(InstallLocation location) => new ShellEntry(WebPlayer, location.Player, location.Config);
        static ShellEntry Marker(Installation item) => item.Portable ?
            new ShellEntry(PortableOwner, "Instance", item.Instance + "/" + item.WebBinding) : null;

        internal static bool WebInactive(Installation item)
        {
            return item != null && item.Options.Web && PortableFolder.BoundWeb(item) &&
                (!Equal(Expected(item).Single(e => EqualAddress(e, Command)), Actual(Command)) ||
                 !Equal(Marker(item), Actual(Owner)) || !WebProtocolExclusive());
        }

        static string HandlerRoot(ShellEntry entry)
        {
            const string suffix = "\\web\\url-scheme-handler.exe\" run \"%1\"";
            string line = entry?.Value;
            Check(line != null && line.StartsWith("\"", StringComparison.Ordinal) &&
                  line.EndsWith(suffix, StringComparison.Ordinal) && line.Length > suffix.Length + 1, Conflict);
            return LocalName(line.Substring(1, line.Length - suffix.Length - 1));
        }

        // The command only locates a candidate. The fixed catalogue or portable
        // record, actual identity file, mapping and handler must all agree.
        static Installation ReadSource(ShellEntry command, bool recovering = false)
        {
            string root = Local(HandlerRoot(command), true);
            InstallStore store;
            if (Same(Path.GetDirectoryName(root), Path.Combine(Home, @"mpvnet-kit\addons")) &&
                Digest.IsMatch(Path.GetFileName(root)))
            {
                var item = Read<Installation>(Child(root, "installation.json"));
                Check(item != null && item.Addon, Conflict);
                store = InstallStore.ForAddon(item.Root);
                Check(Same(root, store.Data), Conflict);
            }
            else store = Directory.Exists(Child(root, InstallStore.LocalFolder)) ?
                InstallStore.ForPortable(root) : InstallStore.Standard;
            Check(!File.Exists(store.PendingPath) && !File.Exists(store.CommittedPath),
                  "原播放器有未完成的操作。请先完成恢复，再切换网页关联。");
            var source = Installation.Load(store);
            Check(source != null && source.Options.Web && PortableFolder.BoundWeb(source) &&
                  Expected(source).Any(e => Equal(command, e)), Conflict);
            var mapping = Mapping(source.Location());
            var actual = Actual(mapping);
            Check(Equal(mapping, actual) || (recovering && source.Portable && actual == null), Conflict);
            VerifyPlayer(source);
            return source;
        }

        static void VerifyPlayer(Installation item)
        {
            const string damaged = "播放器或网页组件缺失或已更改。请先检查与修复，再切换网页关联。";
            item.VerifyIdentity();
            Check(FileHash(item.Location().Player) == (item.Addon ? item.HostHash : item.Find(Player).Hash) &&
                  (item.Addon ? File.Exists(Child(item.Root, "libmpv-2.dll")) :
                                FileHash(item.PathFor(Core)) == item.Find(Core).Hash), damaged);
            foreach (string name in new[] { "player/KitWebPlayer.exe", "web/url-scheme-handler.exe",
                                            "web/config.json", "web/vcruntime140.dll" })
                Check(item.Find(name)?.Part == Part.Web && FileHash(item.PathFor(name)) == item.Find(name).Hash, damaged);
        }

        static void RemoveShared(Dictionary<string, ShellEntry> entries, bool mapping = false)
        {
            foreach (var entry in entries.Values.Where(e => Shared(e) || (mapping && Same(e.Key, WebPlayer))).ToArray())
                entries.Remove(Address(entry));
        }

        static void UseSource(Dictionary<string, ShellEntry> previous, Installation source)
        {
            RemoveShared(previous);
            foreach (var e in Expected(source).Where(e => Shared(e) || (source.Portable && Same(e.Key, WebPlayer))))
                previous.Add(Address(e), e);
        }

        static Installation PlanWeb(Installation old, Installation next, Dictionary<string, ShellEntry> previous,
            Dictionary<string, ShellEntry> desired, bool wasWeb, bool wantsWeb, bool switchWeb, bool onlyChanges,
            List<string> warnings)
        {
            if (switchWeb)
            {
                Check(wasWeb && wantsWeb && WebInactive(old), "请重新检查这份安装的网页关联。");
                VerifyPlayer(old);
                RemoveShared(previous, old.Portable);
            }
            if (wantsWeb && (!wasWeb || switchWeb))
            {
                Check(WebProtocolExclusive(), Conflict);
                if (!HasOtherWebHandler())
                {
                    Check(Actual(Command) == null && Actual(Owner) == null && !EffectiveWebCommand(), Conflict);
                    return null;
                }
                var source = ReadSource(Actual(Command));
                Check(DistinctPlayers(source, next) &&
                      Equal(Marker(source), Actual(Owner)) && Expected(source).Where(Shared).All(e => Equal(e, Actual(e))), Conflict);
                UseSource(previous, source);
                return source;
            }
            if (!wasWeb) return null;
            var actual = Actual(Command);
            bool sameCommand = Equal(previous[Address(Command)], actual);
            var registered = Actual(Owner);
            bool sameOwner = Equal(Marker(old), registered);
            if (sameCommand && sameOwner && WebProtocolExclusive()) return null;

            // A removable drive can reuse another drive's exact command path.
            // Its player mapping is indistinguishable, so neither claim nor remove it.
            bool reused = old.Portable && !sameOwner && (sameCommand || (actual == null && registered != null));
            Check(!reused || !wantsWeb || onlyChanges, "此目录的网页关联属于另一份便携版，已保留原有设置。");
            RemoveShared(previous, old.Portable);
            RemoveShared(desired, old.Portable);
            warnings.Add("网页关联未指向这份安装，本次不更改 Windows 的网页打开方式。");
            return null;
        }

        static void CheckPendingWeb(Installation old, List<ValueChange> changes)
        {
            bool writes = changes.Any(c => Protocol(c.Address));
            var own = Expected(old).FirstOrDefault(e => EqualAddress(e, Command));
            if (!writes && own == null) return;
            Check(!InstallStore.PendingRegistrations().Any(c =>
                    (writes && Protocol(c.Address)) || (own != null && Equal(c.Before, own))),
                "另一份安装尚未完成网页关联的更改。请先恢复那份安装，或暂不更改网页关联。");
        }

        static ValueChange CommandChange(List<ValueChange> values) => values.FirstOrDefault(c => EqualAddress(c?.Address, Command));
        internal static string SwitchFrom(List<ValueChange> values) => CommandChange(values)?.WebSource?.Location().Player;
        internal static string SwitchProof(List<ValueChange> values)
        {
            var source = CommandChange(values)?.WebSource;
            return source == null ? null : Token(source);
        }

        static void BindSwitch(List<ValueChange> values, Installation source, Installation next)
        {
            var change = CommandChange(values);
            Check(change != null && DistinctPlayers(source, next), Conflict);
            change.WebSource = source;
            change.WebTarget = next;
            var marker = values.FirstOrDefault(c => EqualAddress(c?.Address, Owner));
            Check(Equal(marker?.Before, Marker(source)) && Equal(marker?.After, Marker(next)), Conflict);
            if (source.Portable)
            {
                var oldMapping = Mapping(source.Location());
                var removal = values.FirstOrDefault(c => EqualAddress(c?.Address, oldMapping));
                Check(removal != null && Equal(removal.Before, oldMapping) && removal.After == null &&
                      values.IndexOf(removal) > values.IndexOf(change), Conflict);
            }
            if (source.Portable && !next.Portable && source.RegistryKeys.Contains(PortableOwner, Names))
                marker.RetireOwnerKey = true;
        }

        static void ValidateSwitch(List<ValueChange> values, Dictionary<string, ShellEntry> previous,
                                   Installation next, string former, bool done, string proof)
        {
            var change = CommandChange(values);
            Check(former == null && next != null && next.Options.Web && PortableFolder.BoundWeb(next) &&
                  Digest.IsMatch(proof) && change?.Before != null && change.After != null, Conflict);
            // Cleanup after commit may outlive the old installation. Its before-
            // image can no longer be written and must not require the old drive.
            if (done)
            {
                if (values.Any(c => EqualAddress(c?.Before, Owner)))
                {
                    string root = HandlerRoot(change.Before);
                    var prior = Mapping(new InstallLocation(root, portable: true, flatPortable: true));
                    if (!values.Any(c => Equal(c?.Before, prior)))
                        prior = Mapping(new InstallLocation(root, portable: true));
                    previous[Address(prior)] = prior;
                }
                return;
            }
            var source = ReadSource(change.Before, true);
            Check(Token(source) == proof, Conflict);
            BindSwitch(values, source, next);
            UseSource(previous, source);
        }

        internal static void VerifyWeb(List<ValueChange> values, bool recovery, string proof)
        {
            if (!values.Any(c => Protocol(c.Address))) return;
            Check(WebProtocolExclusive(), Conflict);
            var change = CommandChange(values);
            if (!recovery && change?.After != null)
            {
                if (change.Before == null) Check(!HasOtherWebHandler() && Actual(Owner) == null, Conflict);
                VerifyPlayer(change.WebTarget);
            }
            if (proof == null) return;
            var source = ReadSource(change.Before, recovery);
            Check(Token(source) == proof, Conflict);
            var target = change.WebTarget;
            foreach (var e in Expected(source).Where(e => Same(e.Key, Ush)))
                Check(Equal(e, Actual(e)), Conflict);
            var marker = Actual(Owner);
            Check(Equal(marker, Marker(source)) || (recovery && Equal(marker, Marker(target))), Conflict);
            var mapping = Mapping(target.Location());
            if (!values.Any(c => EqualAddress(c.Address, mapping))) Check(Equal(mapping, Actual(mapping)), Conflict);
        }
    }
}
