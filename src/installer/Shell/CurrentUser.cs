using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Security.Principal;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // Only this adapter accesses the user's registry and profile. The transaction
    // tests substitute an isolated directory and an in-memory key/value store.
    internal static class CurrentUser
    {
        internal static string InstallationMutex
        {
            get
            {
                using (var user = WindowsIdentity.GetCurrent()) return @"Global\mpvnet-kit.Standard." + user.User.Value;
            }
        }

        internal static string LocalData { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        internal static string RoamingData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        internal static IEnumerable<string> ConfigOverrides()
        {
            foreach (var scope in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine,
                                          EnvironmentVariableTarget.Process })
            {
                string path = Environment.GetEnvironmentVariable("MPVNET_HOME", scope);
                if (!String.IsNullOrEmpty(path)) yield return path;
            }
        }

        internal static bool Exists(string name)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(name)) return key != null;
        }

        internal static ShellEntry Actual(ShellEntry address)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(address.Key))
            {
                if (key == null || !key.GetValueNames().Contains(address.Name, Names)) return null;
                var kind = key.GetValueKind(address.Name);
                object value = key.GetValue(address.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                string text = kind == RegistryValueKind.None && value is byte[] && ((byte[])value).Length == 0
                    ? "" : (kind == RegistryValueKind.String ? value as string : null);
                return new ShellEntry(address.Key, address.Name, text, kind);
            }
        }

        internal static bool HasOtherWebHandler()
        {
            using (var key = Registry.ClassesRoot.OpenSubKey("ush")) return key != null;
        }

        internal static bool EffectiveWebCommand()
        {
            using (var key = Registry.ClassesRoot.OpenSubKey(@"ush\shell\open\command"))
                return key != null && (key.GetValueNames().Contains("", Names) ||
                    key.GetValueNames().Contains("DelegateExecute", Names));
        }

        // HKCU's command alone cannot prove that USH is ours. Reject overlapping
        // machine registrations, another selected app, alternate verbs and delegates.
        // The tree may be incomplete while undoing an interrupted registration.
        internal static bool WebProtocolExclusive()
        {
            using (var machine = Registry.LocalMachine.OpenSubKey(@"Software\Classes\ush"))
                if (machine != null) return false;
            using (var selected = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\ush\UserChoice"))
                if (selected != null && !Same(selected.GetValue("ProgId") as string, "ush")) return false;

            string path = "ush";
            foreach (string child in new[] { "shell", "open", "command", null })
            {
                using (var key = Registry.ClassesRoot.OpenSubKey(path))
                {
                    if (key == null) return true;
                    if (key.GetSubKeyNames().Any(name => !Same(name, child))) return false;
                    foreach (string value in key.GetValueNames())
                        if (key.GetValueKind(value) != RegistryValueKind.String ||
                            !(path == "ush" ? value == "" || Same(value, "URL Protocol") :
                              child == null && value == "")) return false;
                }
                path += "\\" + child;
            }
            return true;
        }

        internal static void Store(ShellEntry address, ShellEntry wanted)
        {
            if (wanted != null)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(wanted.Key))
                {
                    object data = wanted.Kind == RegistryValueKind.None ? (object)new byte[0] : wanted.Value;
                    key.SetValue(wanted.Name, data, wanted.Kind);
                }
            }
            else
            {
                using (var key = Registry.CurrentUser.OpenSubKey(address.Key, true))
                    if (key != null) key.DeleteValue(address.Name, false);
            }
        }

        internal static void DeleteEmptyKey(string path)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(path))
                if (k == null || k.ValueCount != 0 || k.SubKeyCount != 0) return;
            Registry.CurrentUser.DeleteSubKey(path, false);
        }
    }
}
