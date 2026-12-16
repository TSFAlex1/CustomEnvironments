// Reading environment files from a folder or a .bsenv (zip) package, without ever
// leaving the folder it was given. Nothing is extracted to disk.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace CustomEnvironments.Core
{
    public interface IAssetSource : IDisposable
    {
        bool Exists(string relativePath);
        /// <summary>Returns null when the file does not exist; throws InvalidDataException when too big.</summary>
        byte[] Read(string relativePath, long maxBytes);
    }

    public static class SafePath
    {
        /// <summary>Normalises a relative path; null if it could escape its root.</summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var p = path.Replace('\\', '/');
            if (p.StartsWith("/") || p.Contains(':') || p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            var parts = p.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToArray();
            // Windows drops trailing dots and spaces, so ".. " would otherwise slip through.
            if (parts.Length == 0 || parts.Any(s => s.TrimEnd(' ', '.').Length == 0)) return null;
            return string.Join("/", parts);
        }
    }

    public sealed class FolderSource : IAssetSource
    {
        readonly string root;
        public FolderSource(string folder) { root = Path.GetFullPath(folder); }

        string Full(string relativePath)
        {
            var p = SafePath.Normalize(relativePath);
            return p == null ? null : Path.Combine(root, p.Replace('/', Path.DirectorySeparatorChar));
        }

        public bool Exists(string relativePath)
        {
            var full = Full(relativePath);
            return full != null && File.Exists(full);
        }

        public byte[] Read(string relativePath, long maxBytes)
        {
            var full = Full(relativePath);
            if (full == null || !File.Exists(full)) return null;
            if (new FileInfo(full).Length > maxBytes) throw new InvalidDataException(relativePath + " is larger than " + maxBytes / 1024 / 1024 + " MB");
            return File.ReadAllBytes(full);
        }

        public void Dispose() { }
    }

    public sealed class ZipSource : IAssetSource
    {
        readonly ZipArchive zip;
        readonly Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        public ZipSource(string file)
        {
            var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try { zip = new ZipArchive(stream, ZipArchiveMode.Read); }
            catch { stream.Dispose(); throw; }
            foreach (var e in zip.Entries)
            {
                var p = SafePath.Normalize(e.FullName);
                if (p != null && !e.FullName.EndsWith("/") && !entries.ContainsKey(p)) entries.Add(p, e);
            }
        }

        public bool Exists(string relativePath)
        {
            var p = SafePath.Normalize(relativePath);
            return p != null && entries.ContainsKey(p);
        }

        public byte[] Read(string relativePath, long maxBytes)
        {
            var p = SafePath.Normalize(relativePath);
            if (p == null || !entries.TryGetValue(p, out var entry)) return null;
            // The declared length can lie, so count what actually comes out.
            using (var input = entry.Open())
            using (var output = new MemoryStream())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + read > maxBytes) throw new InvalidDataException(relativePath + " is larger than " + maxBytes / 1024 / 1024 + " MB");
                    output.Write(buffer, 0, read);
                }
                return output.ToArray();
            }
        }

        public void Dispose() => zip.Dispose();
    }
}
