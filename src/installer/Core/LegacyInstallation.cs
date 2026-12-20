using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // The old receipt describes config/ only. Never resolve a backup, tool, player
    // or registry path from it. The new add-on keeps the current bytes as originals.
    internal sealed class LegacyInstallation
    {
        // SHA-256 over the old runtime list, excluding examples. Git source revisions
        // 034b2a2 (public 0.7.0) and 0dddf26 (M5) match the installers byte for byte.
        const string Release = "789c28b6c6a6052685d86f762c332192824ad17e52e05484a88fc6d940731057";
        const string M5 = "bd45a124f0ee204a5beecced7504ea98d49a5f050b198cad1d0465305fa756da";
        const string Invalid = "无法核实旧版安装记录。请保留配置和备份，用原来的维护程序检查，或另选空目录进行标准安装。";
        readonly SortedDictionary<string, string> files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        readonly string version;
        internal readonly string ReceiptHash;
        internal string Notice => "检测到旧版套件 " + version + "。加装后使用新版配置，移除时恢复旧版。原播放器和旧备份会保留。";

        static string Field(IDictionary<string, object> data, string key)
        {
            Check(data.TryGetValue(key, out var value) && value is string, Invalid);
            return (string)value;
        }

        LegacyInstallation(byte[] bytes, string config)
        {
            ReceiptHash = Hash(bytes);
            var serializer = new JavaScriptSerializer { MaxJsonLength = 256 * 1024, RecursionLimit = 8 };
            var data = serializer.DeserializeObject(Utf8.GetString(bytes)) as IDictionary<string, object>;
            Check(data != null && data.Count == 10 && data.ContainsKey("schema") && Equals(data["schema"], 1) &&
                  Field(data, "owner") == "mpvnet-kit" && Field(data, "kind") == "receipt" &&
                  Same(Field(data, "target"), config) && Digest.IsMatch(Field(data, "packageManifestSha256")) &&
                  Digest.IsMatch(Field(data, "backupDataSha256")) && data.ContainsKey("files"), Invalid);
            string id = Field(data, "id");
            // Check only the lexical shape. The old backup can be offline or archived.
            string backup = LocalName(Field(data, "backupDirectory"));
            Check(Id.IsMatch(id) && Path.GetFileName(backup) == id &&
                  !Under(backup, config) && !Under(config, backup), Invalid);
            version = Field(data, "packageVersion");
            var entries = data["files"] as object[];
            Check(entries != null && entries.Length > 0 && entries.Length <= 128, Invalid);
            foreach (var entry in entries)
            {
                var item = entry as IDictionary<string, object>;
                Check(item != null && item.Count == 2, Invalid);
                string path = Field(item, "path");
                string digest = Field(item, "sha256");
                Check(path.IndexOfAny(new[] { '\0', '\n' }) < 0 && Digest.IsMatch(digest), Invalid);
                files.Add(path, digest);
            }
            // Authenticate the entire file set against the build before accessing any member.
            string fingerprint = Hash(Utf8.GetBytes(string.Concat(files.Select(f => f.Key + "\0" + f.Value + "\n"))));
            Check((version == "0.7.0" && fingerprint == Release) || (version == "0.7.1" && fingerprint == M5), Invalid);
        }

        static LegacyInstallation ReadReceipt(string path, string config)
        {
            NoLinks(path);
            try
            {
                using (var reader = new BinaryReader(File.OpenRead(path)))
                {
                    long size = reader.BaseStream.Length;
                    Check(size > 0 && size <= 256 * 1024, Invalid);
                    return new LegacyInstallation(reader.ReadBytes((int)size), config);
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException)
            {
                throw new SetupException(Invalid, ex);
            }
        }

        internal static LegacyInstallation Inspect(string config)
        {
            string path = Child(config, ".mpvnet-kit-install.json");
            Check(!Directory.Exists(path), Invalid);
            if (!File.Exists(path)) return null;
            var legacy = ReadReceipt(path, config);
            foreach (var file in legacy.files)
                Check(FileHash(Child(config, file.Key)) == file.Value,
                      "旧版配置文件已更改或缺失。请先另存改动并恢复原文件，再重新选择播放器。\n" + file.Key);
            return legacy;
        }

        internal static void Confirm(Operation op, LegacyInstallation legacy,
                                     IDictionary<string, Original> originals, IDictionary<string, Asset> selected)
        {
            if (op.Old != null && originals.ContainsKey(Identity))
                legacy = ReadReceipt(Original.PathFor(op.Store, Identity), op.Old.ConfigPath);
            if (legacy == null) return;
            Check(originals.TryGetValue(Identity, out var receipt) && receipt.Hash == legacy.ReceiptHash, Invalid);
            foreach (var file in legacy.files)
            {
                string name = Config + file.Key;
                // Releasing a retired script early would run the old copy alongside
                // the new kit. Keep all old paths covered until complete removal.
                Check(op.Next == null || selected.ContainsKey(name),
                      "这份安装包没有覆盖全部旧版配置。请保留原安装，或另选空目录进行标准安装。\n" + file.Key);
                Check(originals.TryGetValue(name, out var item) && item.Hash == file.Value, Invalid);
            }
            if (op.Old == null) op.Warnings.Add(legacy.Notice);
            if (op.Next == null) op.ChangeDescriptions.Add("恢复旧版套件 " + legacy.version + " 的配置和安装记录，保留原播放器和旧备份");
        }
    }
}
