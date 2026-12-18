using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text;

namespace MpvNetKit.Setup
{
    // The current installer is pinned at build time. After undoing an update,
    // a newer maintenance engine can still read the previous verified payload.
    // A user-selected installer is only a source of ZIP bytes, never of executable code.
    internal sealed class PackageBundle : IDisposable
    {
        public static string SelfPath => typeof(PackageBundle).Assembly.Location;
        public static bool HasPayload => PackageIdentity.MaintenanceHash.Length != 0;
        public static string Version => PackageIdentity.Version;
        public static string PlayerVersion => PackageIdentity.PlayerVersion;
        public static string PayloadHash => PackageIdentity.PayloadHash;
        public static long PayloadBytes => PackageIdentity.PayloadBytes;
        public static string ManifestHash => PackageIdentity.ManifestHash;
        public static string PlayerHash => PackageIdentity.PlayerHash;
        public static string CoreHash => PackageIdentity.CoreHash;
        public static string LauncherHash => PackageIdentity.LauncherHash;
        public static long AddonBytes(SetupOptions o)
        {
            return EstimateBytes(o.Ffmpeg, o.Python, o.Online, o.Web) - PackageIdentity.BaseBytes +
                PackageIdentity.AddonBytes - (o.Register ? 0L : PayloadBytes);
        }
        public static long EstimateBytes(bool ffmpeg, bool python, bool online, bool web)
        {
            return PayloadBytes + PackageIdentity.BaseBytes +
                (ffmpeg ? PackageIdentity.FfmpegBytes : 0L) + (python ? PackageIdentity.PythonBytes : 0L) +
                (online ? PackageIdentity.OnlineBytes : 0L) + (web ? PackageIdentity.WebBytes : 0L);
        }

        private FileStream source;
        private MemoryMappedFile mapping;
        private MemoryMappedViewStream payload;
        private Dictionary<string, string> checksums;
        public ZipArchive Archive { get; private set; }
        internal string ManifestDigest => checksums["manifest.json"];

        // Expose entries only after the entire ZIP matches the expected digest.
        internal string EntryHash(string name) { return checksums[name]; }

        private PackageBundle() { }

        public static byte[] GetMaintenanceBytes()
        {
            if (!HasPayload) return File.ReadAllBytes(SelfPath);
            using (var input = typeof(PackageBundle).Assembly.GetManifestResourceStream("MpvNetKit.Maintenance"))
            using (var buffer = new MemoryStream())
            {
                if (input == null || Hash(input) != PackageIdentity.MaintenanceHash)
                    throw new InvalidDataException("维护程序缺失或损坏，请重新获取安装包。");
                input.Position = 0;
                input.CopyTo(buffer);
                return buffer.ToArray();
            }
        }

        internal static string Hash(Stream input)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }

        public static PackageBundle Open(string path, Installation target = null)
        {
            long bytes = target?.Size ?? PayloadBytes;
            string hash = target?.Payload ?? PayloadHash;
            string version = target?.Version ?? Version;
            bool builtIn = hash == PayloadHash;
            if (bytes <= 0 || bytes > long.MaxValue - 4096 ||
                (builtIn && (version != Version || bytes != PayloadBytes))) throw PackageMismatch();
            var result = new PackageBundle();
            try
            {
                // Hold one read-only file handle through verification, reads and cache creation.
                result.source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                long offset = result.source.Length == bytes ? 0 : LocatePayload(result.source, bytes);
                result.mapping = MemoryMappedFile.CreateFromFile(result.source, null, 0,
                    MemoryMappedFileAccess.Read, HandleInheritability.None, true);
                result.payload = result.mapping.CreateViewStream(offset, bytes, MemoryMappedFileAccess.Read);
                if (Hash(result.payload) != hash) throw PackageMismatch();
                result.payload.Position = 0;
                result.Archive = new ZipArchive(result.payload, ZipArchiveMode.Read, true);
                result.checksums = PackageExtraction.Validate(result.Archive, version, builtIn ? ManifestHash : null);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private static InvalidDataException PackageMismatch() =>
            new InvalidDataException("安装包不匹配或已损坏，请选择与本次安装一致的完整安装包。");

        // MPKZIP01: [PE32+][ZIP][0..7 zero bytes][8-byte tag, offset and length (LE64)].
        // An optional trailing PE certificate table is outside the bundle. We use its
        // declared boundary only to locate the footer. This does not authenticate the PE.
        private static long LocatePayload(Stream file, long bytes)
        {
            const int footerBytes = 24;
            const int securityDirectory = 112 + 4 * 8; // PE32+ data directory index 4
            if (file.Length < bytes + footerBytes + 64) throw PackageMismatch();
            using (var reader = new BinaryReader(file, Encoding.ASCII, true))
            {
                if (reader.ReadUInt16() != 0x5a4d) throw PackageMismatch();
                file.Position = 0x3c;
                long pe = reader.ReadUInt32();
                long optional = pe + 24;
                if (pe < 64 || optional + securityDirectory + 8 > file.Length) throw PackageMismatch();
                file.Position = pe;
                if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664) throw PackageMismatch();
                file.Position = pe + 20;
                int optionalSize = reader.ReadUInt16();
                file.Position = optional;
                if (optionalSize < securityDirectory + 8 || reader.ReadUInt16() != 0x20b) throw PackageMismatch();
                file.Position = optional + 108;
                if (reader.ReadUInt32() < 5) throw PackageMismatch();
                file.Position = optional + securityDirectory;
                long certificateOffset = reader.ReadUInt32(), certificateBytes = reader.ReadUInt32();
                long end = file.Length;
                if (certificateOffset != 0 || certificateBytes != 0)
                {
                    if (certificateBytes < 8 || (certificateBytes & 7) != 0 ||
                        certificateOffset + certificateBytes != file.Length) throw PackageMismatch();
                    end = certificateOffset;
                }

                long footer = end - footerBytes;
                if ((end & 7) != 0 || footer - optional - optionalSize < bytes) throw PackageMismatch();
                file.Position = footer;
                if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "MPKZIP01") throw PackageMismatch();
                long start = reader.ReadInt64();
                if (reader.ReadInt64() != bytes || start < optional + optionalSize ||
                    start > footer - bytes || footer - bytes - start > 7) throw PackageMismatch();
                file.Position = start + bytes;
                while (file.Position < footer)
                    if (reader.ReadByte() != 0) throw PackageMismatch();
                return start;
            }
        }

        public void CopyPayloadTo(Stream destination)
        {
            long position = payload.Position;
            try
            {
                payload.Position = 0;
                payload.CopyTo(destination);
            }
            finally { payload.Position = position; }
        }

        public void Extract(string destination) => PackageExtraction.Extract(Archive, checksums, destination);

        public void Dispose()
        {
            Archive?.Dispose();
            payload?.Dispose();
            mapping?.Dispose();
            source?.Dispose();
        }
    }
}
