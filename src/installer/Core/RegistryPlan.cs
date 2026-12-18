using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using static MpvNetKit.Setup.Storage;
using static MpvNetKit.Setup.CurrentUser;

namespace MpvNetKit.Setup
{
    internal sealed class ValueChange
    {
        public ShellEntry Before { get; set; }
        public ShellEntry After { get; set; }
        internal ShellEntry Address { get { return After ?? Before; } }
        // Reconstructed from the verified system command during recovery. Do not
        // serialize a second installation or its absolute paths onto removable media.
        internal Installation WebSource;
        internal Installation WebTarget;
        internal bool RetireOwnerKey;
    }

    // Calculate HKCU changes using the same rules for install, repair, removal and rollback.
    // A changed, unrelated value is never copied into the transaction as a value we own.
    internal static partial class RegistryPlan
    {
        private const string Ush = @"Software\Classes\ush";
        private const string WebCommand = Ush + @"\shell\open\command";
        private const string WebPlayer = @"Software\mpvnet-kit\WebPlayer";
        private const string PortableOwner = @"Software\mpvnet-kit\PortableWeb";
        private const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        private static string Address(ShellEntry e) { return e.Key + "\0" + e.Name; }
        private static bool Protocol(ShellEntry e) { return Same(e.Key, Ush) || Under(e.Key, Ush); }

        internal static IEnumerable<ShellEntry> Expected(Installation state, bool includeDetached = false, string former = null)
        {
            if (state == null) yield break;
            // A new registration layout needs a new installation format and must
            // keep this template to retire values belonging to existing installations.
            Check(state.Supported, "此版本不支持这份安装记录。");
            var location = state.Location();
            Check(location.Addon == state.Addon, "播放器位置与安装方式不匹配。");
            foreach (var e in WindowsShell.Registration(location, state.Options, state.Version, state.Instance))
                yield return e;
            if (state.Options.Web && (includeDetached || former != null || PortableFolder.BoundWeb(state)))
            {
                if (former != null)
                {
                    Check(state.Portable && PortableFolder.BoundWeb(state, former),
                          "无法核实先前的网页关联。");
                    location = new InstallLocation(former, portable: true, flatPortable: state.FlatPortable);
                }
                yield return Mapping(location);
                string handler = former != null ? Path.Combine(former, @"web\url-scheme-handler.exe") :
                    state.PathFor("web/url-scheme-handler.exe");
                yield return new ShellEntry(WebCommand, "", "\"" + handler + "\" run \"%1\"");
                yield return new ShellEntry(Ush, "", "URL: USH Protocol");
                yield return new ShellEntry(Ush, "URL Protocol", "");
                if (state.Portable) yield return Marker(state);
            }
        }

        internal static HashSet<string> Parents(IEnumerable<ShellEntry> values)
        {
            var keys = new HashSet<string>(Names);
            foreach (var e in values)
                for (string key = e.Key; key != null; key = Path.GetDirectoryName(key))
                {
                    if (Same(key, "Software") || Same(key, @"Software\Classes") ||
                        Same(key, @"Software\Classes\Applications") ||
                        Same(key, @"Software\RegisteredApplications") ||
                        Same(key, UninstallRoot)) break;
                    keys.Add(key);
                }
            return keys;
        }

        private static bool Equal(ShellEntry a, ShellEntry b)
        {
            return a == null || b == null ? a == b :
                Same(a.Key, b.Key) && Same(a.Name, b.Name) && a.Kind == b.Kind && a.Value == b.Value;
        }

        internal static bool HasOtherWebHandler() { return CurrentUser.HasOtherWebHandler(); }

        // Resolve an earlier binding only from HKCU, never a path recorded on
        // removable media. A copy cannot steal a working installation's handler.
        internal static string PreviousPortableLocation(Installation old)
        {
            if (!HasOtherWebHandler()) return null;
            const string conflict = "无法核实原来的网页关联。请先在原来的播放器里取消关联，再试一次。";
            string prior = HandlerRoot(Actual(Command));
            if (!PortableFolder.BoundWeb(old, prior)) return null;
            var type = new DriveInfo(Path.GetPathRoot(prior)).DriveType;
            bool absent = type == DriveType.NoRootDirectory;
            if (!absent)
            {
                Check(type == DriveType.Fixed || type == DriveType.Removable, conflict);
                NoLinks(prior);
                absent = !Directory.Exists(prior);
            }
            Check(!Same(old.PhysicalRoot, prior) && absent && WebProtocolExclusive() &&
                  Expected(old, false, prior).All(e => Equal(e, Actual(e))), conflict);
            return prior;
        }

        internal static List<ValueChange> Prepare(Installation old, Installation next, List<string> warnings,
                                                   bool onlyChanges, string former = null, bool switchWeb = false)
        {
            var previous = Expected(old, false, former).ToDictionary(Address, Names);
            var desired = Expected(next).ToDictionary(Address, Names);
            bool wasWeb = old != null && old.Options.Web && (former != null || PortableFolder.BoundWeb(old));
            bool wantsWeb = next != null && next.Options.Web && PortableFolder.BoundWeb(next);
            var source = PlanWeb(old, next, previous, desired, wasWeb, wantsWeb, switchWeb, onlyChanges, warnings);
            var changes = new List<ValueChange>();
            foreach (var name in previous.Keys.Union(desired.Keys, Names))
            {
                ShellEntry before, after;
                previous.TryGetValue(name, out before);
                desired.TryGetValue(name, out after);
                var address = before ?? after;
                if (onlyChanges && Equal(before, after) && !(switchWeb && Same(address.Key, WebPlayer))) continue;
                if (before == null && address.Name == "UninstallString" &&
                    Under(address.Key, UninstallRoot) && Exists(address.Key))
                    throw new SetupException("这份安装的 Windows 维护入口已被占用。原有登记已保留。");
                var actual = Actual(address);
                if (actual != null && !Equal(before, actual))
                {
                    if (after == null)
                    {
                        const string notice = "已被其他程序更改的 Windows 登记将保留。";
                        if (!warnings.Contains(notice)) warnings.Add(notice);
                        continue;
                    }
                    throw new SetupException("Windows 中已有其他登记占用此入口，未改动原有内容。\n" +
                        address.Key + (address.Name.Length == 0 ? "" : "\\" + address.Name));
                }
                if (!Equal(actual, after)) changes.Add(new ValueChange { Before = actual, After = after });
            }
            // An interrupted operation can still need to write or roll back USH,
            // even when there is currently no command registered in Windows.
            CheckPendingWeb(old, changes);
            var command = CommandChange(changes);
            if (command?.After != null)
            {
                // Create the destination mapping, point USH at it, then retire
                // the previous portable mapping. Recovery reverses that order.
                changes = changes.OrderBy(c => c == command ? 1 :
                    c.After == null && Same(c.Address.Key, WebPlayer) ? 2 : 0).ToList();
                if (source != null) BindSwitch(changes, source, next);
                else command.WebTarget = next;
            }
            if (next != null && next.Portable && next.Options.Web && !wantsWeb)
            {
                // Moving the directory suspends Windows writes. Keep the original
                // key list for an eventual verified rebind, even across updates.
                Check(old != null && !wasWeb && next.WebBinding == old.WebBinding,
                      "无法确认原来的网页关联。");
                next.RegistryKeys = new List<string>(old.RegistryKeys);
            }
            else if (next != null)
            {
                // A missing key for an untouched option is not one we created.
                // Take ownership only of new keys needed by an actual write.
                var owned = new HashSet<string>(Names);
                if (old != null && (!old.Portable || wasWeb)) owned.UnionWith(old.RegistryKeys);
                if (source != null) owned.UnionWith(source.RegistryKeys.Where(WebKeys.Contains));
                var writes = changes.Where(c => c.After != null).Select(c => c.After);
                foreach (var key in Parents(writes))
                    if (!Exists(key)) owned.Add(key);
                next.RegistryKeys = Parents(desired.Values).Where(owned.Contains).OrderBy(k => k, Names).ToList();
            }
            return changes;
        }

        internal static void ValidateChanges(Installation previous, Installation next, List<ValueChange> values,
                                             string former = null, bool done = false, string webSource = null)
        {
            var old = Expected(previous, false, former).ToDictionary(Address, Names);
            var after = Expected(next).ToDictionary(Address, Names);
            if (webSource != null)
                ValidateSwitch(values, old, next, former, done, webSource);
            var seen = new HashSet<string>(Names);
            foreach (var item in values)
            {
                const string bad = "安装操作包含无法核实的系统登记。";
                Check(item != null && item.Address != null, bad);
                string key = Address(item.Address);
                ShellEntry was, will;
                old.TryGetValue(key, out was);
                after.TryGetValue(key, out will);
                Check(seen.Add(key) && Equal(will, item.After) &&
                      (item.Before == null || Equal(was, item.Before) ||
                       (done && webSource != null && SwitchValue(item.Address))), bad);
            }
        }

        internal static void Verify(ValueChange item, bool recovery)
        {
            var current = Actual(item.Address);
            Check(Equal(current, item.Before) || (recovery && Equal(current, item.After)),
                  "检查后 Windows 登记发生变化，已停止操作。\n" + item.Address.Key);
        }

        internal static void Write(ValueChange item, bool reverse)
        {
            Verify(item, reverse);
            var wanted = reverse ? item.Before : item.After;
            if (reverse && Equal(Actual(item.Address), wanted)) return;
            CurrentUser.Store(item.Address, wanted);
            Check(Equal(Actual(item.Address), wanted), "Windows 未能保存登记。\n" + item.Address.Key);
            if (!reverse && item.RetireOwnerKey) DeleteEmptyKey(PortableOwner);
        }

        internal static bool MaintenanceEntry(ValueChange value, Installation old)
        {
            return old != null && Under(value.Address.Key, UninstallRoot) &&
                Expected(old).Any(e => e.Name == "UninstallString" && Same(e.Key, value.Address.Key));
        }

        internal static void Withdraw(ValueChange item)
        {
            if (item.After == null && Equal(Actual(item.Address), item.Before)) Write(item, false);
        }

        internal static void Release(Installation source, Installation kept, List<ValueChange> values)
        {
            if (source == null || (source.Portable && !PortableFolder.BoundWeb(source))) return;
            // A switch leaves the old receipt untouched. Its historical list of
            // keys alone no longer proves ownership of today's empty USH keys.
            bool touched = values.Any(c => Shared(c.Address));
            bool inactive = touched && WebInactive(kept);
            var live = Parents(Expected(kept).Where(e => !inactive || !Shared(e)));
            foreach (var path in source.RegistryKeys.Where(k => !live.Contains(k)).OrderByDescending(k => k.Length))
            {
                if (!touched && (Under(path, Ush) || Same(path, PortableOwner))) continue;
                CurrentUser.DeleteEmptyKey(path);
            }
        }
    }
}
