using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed class ChartPackage : IDisposable
    {
        internal const long MaxCompressedBytes = 128L * 1024 * 1024;
        internal const long MaxExpandedBytes = 512L * 1024 * 1024;
        private const long MaxChartBytes = ChartSelection.MaxChartBytes;
        private const int MaxEntries = 2048;
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        private static readonly HashSet<string> AssetKeys = new HashSet<string>(Names)
        {
            "songFilename", "bgImage", "bgVideo", "backgroundImage", "backgroundVideo", "image",
            "decorationImage", "imageFile", "imageFilename", "video", "videoFilename", "audioFile",
            "audioFilename", "soundFile", "soundFilename", "hitsoundFile", "customSound", "planetImage",
            "floorImage", "trackTexture", "texture", "textureFilename"
        };
        private static readonly HashSet<string> AssetExtensions = new HashSet<string>(Names)
        {
            ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tga", ".mp3", ".ogg", ".wav",
            ".flac", ".aif", ".aiff", ".m4a", ".mp4", ".webm", ".mov", ".avi", ".ogv"
        };

        private ChartPackage(string path, string hash, long length, string entry)
        {
            FilePath = path;
            Hash = hash;
            Length = length;
            ChartEntry = entry;
        }
        internal string FilePath { get; }
        internal string Hash { get; }
        internal long Length { get; }
        internal string ChartEntry { get; }

        internal static ChartPackage Build(string chartPath, CancellationToken token) => Build(chartPath, token, null);

        internal static ChartPackage Build(string chartPath, CancellationToken token, string cacheDirectory)
        {
            token.ThrowIfCancellationRequested();
            if (!ChartSelection.TryGetLocalPath(chartPath, out chartPath))
                throw new InvalidDataException("Invalid local chart path.");
            CheckPath(chartPath);
            var root = Path.GetDirectoryName(chartPath);
            var entry = SafeName(Path.GetFileName(chartPath));
            var work = EnsureDirectory(Path.Combine(cacheDirectory ?? root, ".lan-package-tmp"));
            var zipPath = Path.Combine(work, Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                var chart = ReadChart(chartPath, token);
                var assets = References(chart, root, token);
                using (var file = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
                    {
                        long expanded = chart.Length;
                        using (var output = zip.CreateEntry(entry).Open()) output.Write(chart, 0, chart.Length);
                        foreach (var asset in assets)
                        {
                            token.ThrowIfCancellationRequested();
                            var path = Under(root, asset);
                            CheckPath(path);
                            using (var input = File.OpenRead(path))
                            using (var output = zip.CreateEntry(asset).Open())
                                expanded += Copy(input, output, MaxExpandedBytes - expanded, token, file);
                        }
                    }
                    if (file.Length == 0 || file.Length > MaxCompressedBytes) throw new InvalidDataException("ZIP size limit exceeded.");
                    file.Position = 0;
                    return new ChartPackage(zipPath, Digest(file, token), file.Length, entry);
                }
            }
            catch { TryDeleteFile(zipPath); throw; }
        }

        internal static string Install(string zipPath, string hash, string chartEntry, string scoreDirectory, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (hash == null || hash.Length != 64) throw new InvalidDataException("Invalid SHA-256.");
            foreach (char c in hash) if (!Uri.IsHexDigit(c)) throw new InvalidDataException("Invalid SHA-256.");
            hash = hash.ToLowerInvariant();
            chartEntry = SafeName(chartEntry);
            if (!Names.Equals(Path.GetExtension(chartEntry), ".adofai")) throw new InvalidDataException("Invalid chart entry.");
            CheckPath(zipPath);
            var cache = EnsureDirectory(scoreDirectory);
            var destination = Path.Combine(cache, hash);
            var stage = EnsureDirectory(Path.Combine(cache, ".stage-" + Guid.NewGuid().ToString("N")));
            try
            {
                var files = new HashSet<string>(Names);
                var directories = new Dictionary<string, string>(Names);
                using (var input = File.OpenRead(zipPath))
                {
                    if (input.Length == 0 || input.Length > MaxCompressedBytes || !Names.Equals(Digest(input, token), hash))
                        throw new InvalidDataException("ZIP size or SHA-256 mismatch.");
                    input.Position = 0;
                    using (var zip = new ZipArchive(input, ZipArchiveMode.Read, true))
                    {
                        if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries) throw new InvalidDataException("ZIP entry limit exceeded.");
                        long expanded = 0;
                        foreach (var item in zip.Entries)
                        {
                            token.ThrowIfCancellationRequested();
                            var name = SafeName(item.FullName);
                            var unixType = (item.ExternalAttributes >> 16) & 0xf000;
                            if ((item.ExternalAttributes & (int)(FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 ||
                                (unixType != 0 && unixType != 0x8000) || !files.Add(name) || directories.ContainsKey(name))
                                throw new InvalidDataException("Unsafe or duplicate ZIP entry.");
                            if (name != chartEntry && !AssetExtensions.Contains(Path.GetExtension(name)))
                                throw new InvalidDataException("Unsupported ZIP entry.");
                            var parent = name;
                            while (parent.LastIndexOf('/') >= 0)
                            {
                                parent = parent.Substring(0, parent.LastIndexOf('/'));
                                if (files.Contains(parent) || (directories.TryGetValue(parent, out var spelling) && spelling != parent))
                                    throw new InvalidDataException("ZIP path conflict.");
                                directories[parent] = parent;
                            }
                            if (item.Length < 0 || item.Length > MaxExpandedBytes - expanded || (name == chartEntry && item.Length > MaxChartBytes))
                                throw new InvalidDataException("Expanded size limit exceeded.");
                            var target = Under(stage, name);
                            EnsureDirectory(Path.GetDirectoryName(target));
                            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            using (var content = item.Open())
                            {
                                var copied = Copy(content, output, item.Length, token);
                                if (copied != item.Length) throw new InvalidDataException("Entry length mismatch.");
                                expanded += copied;
                            }
                        }
                    }
                }
                if (!files.Contains(chartEntry)) throw new InvalidDataException("Missing chart.");
                var chart = Under(stage, chartEntry);
                var expected = References(ReadChart(chart, token), Path.GetDirectoryName(chart), token);
                var prefix = chartEntry.LastIndexOf('/') < 0 ? "" : chartEntry.Substring(0, chartEntry.LastIndexOf('/') + 1);
                var expectedFiles = new HashSet<string>(Names) { chartEntry };
                foreach (var asset in expected) expectedFiles.Add(prefix + asset);
                if (!files.SetEquals(expectedFiles)) throw new InvalidDataException("Unexpected ZIP entries.");
                token.ThrowIfCancellationRequested();
                try { Directory.Move(stage, destination); }
                catch (IOException) when (Directory.Exists(destination)) { VerifyCache(stage, destination, files, directories.Keys, token); }
                return Under(destination, chartEntry);
            }
            finally
            {
                if (Directory.Exists(stage))
                    try { Directory.Delete(stage, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static void VerifyCache(string stage, string existing, HashSet<string> files, IEnumerable<string> directories, CancellationToken token)
        {
            CheckPath(existing);
            var expectedDirs = new HashSet<string>(directories, Names);
            var expectedFiles = new HashSet<string>(files, Names);
            var pending = new Stack<string>();
            pending.Push("");
            while (pending.Count != 0)
            {
                token.ThrowIfCancellationRequested();
                var parent = pending.Pop();
                foreach (var path in Directory.EnumerateFileSystemEntries(parent.Length == 0 ? existing : Under(existing, parent)))
                {
                    CheckPath(path);
                    var name = parent.Length == 0 ? Path.GetFileName(path) : parent + "/" + Path.GetFileName(path);
                    if (Directory.Exists(path))
                    {
                        if (!expectedDirs.Remove(name)) throw new InvalidDataException("Cache path conflict.");
                        pending.Push(name);
                    }
                    else
                    {
                        if (!expectedFiles.Remove(name)) throw new InvalidDataException("Cache path conflict.");
                        using (var a = File.OpenRead(path))
                        using (var b = File.OpenRead(Under(stage, name)))
                            if (a.Length != b.Length || Digest(a, token) != Digest(b, token)) throw new InvalidDataException("Corrupt cache.");
                    }
                }
            }
            if (expectedFiles.Count != 0 || expectedDirs.Count != 0) throw new InvalidDataException("Incomplete cache.");
        }

        private static byte[] ReadChart(string path, CancellationToken token)
        {
            CheckPath(path);
            using (var input = File.OpenRead(path))
            using (var output = new MemoryStream())
            {
                if (input.Length == 0 || input.Length > MaxChartBytes) throw new InvalidDataException("Chart size limit exceeded.");
                Copy(input, output, MaxChartBytes, token);
                return output.ToArray();
            }
        }

        private static SortedSet<string> References(byte[] bytes, string root, CancellationToken token)
        {
            // Both sender and receiver use the same chart-only fallback. Keep file and ZIP checks outside it.
            token.ThrowIfCancellationRequested();
            var assets = new SortedSet<string>(Names);
            JObject chart;
            try
            {
                using (var reader = new JsonTextReader(new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true)))
                    { MaxDepth = 64, DateParseHandling = DateParseHandling.None })
                {
                    chart = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    while (reader.Read()) if (reader.TokenType != JsonToken.Comment) return assets;
                    if (!(chart["settings"] is JObject)) return assets;
                }
            }
            catch (JsonException) { return assets; }
            catch (DecoderFallbackException) { return assets; }
            foreach (var node in chart.Descendants())
            {
                token.ThrowIfCancellationRequested();
                if (!(node is JProperty property) || property.Value.Type != JTokenType.String || !AssetKeys.Contains(property.Name)) continue;
                var value = (string)property.Value;
                if (string.IsNullOrWhiteSpace(value)) continue;
                var extension = Path.GetExtension(value);
                // Plain built-in resource identifiers are resolved by the game itself.
                if (value.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && string.IsNullOrEmpty(extension)) continue;
                var name = SafeName(value.Replace('\\', '/'));
                if (!AssetExtensions.Contains(extension)) throw new InvalidDataException("Unsupported local asset.");
                var path = Under(root, name);
                // Missing media is optional. Still reject linked paths and unsafe archive entries.
                try { CheckPath(path); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                assets.Add(name);
                if (assets.Count >= MaxEntries) throw new InvalidDataException("Asset count limit exceeded.");
            }
            return assets;
        }

        private static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 240 || name.IndexOf('\\') >= 0) throw new InvalidDataException("Invalid ZIP path.");
            foreach (var segment in name.Split('/'))
            {
                if (segment.Length == 0 || segment == "." || segment == ".." || segment.EndsWith(".") || segment.EndsWith(" ") ||
                    segment.IndexOfAny(new[] { ':', '<', '>', '"', '|', '?', '*' }) >= 0) throw new InvalidDataException("Unsafe ZIP path.");
                foreach (var c in segment) if (char.IsControl(c)) throw new InvalidDataException("Invalid ZIP path.");
                var stem = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
                if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem == "CONIN$" || stem == "CONOUT$" ||
                    (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "123456789¹²³".IndexOf(stem[3]) >= 0))
                    throw new InvalidDataException("Invalid ZIP filename.");
            }
            return name;
        }

        private static string Under(string root, string name)
        {
            var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(prefix, SafeName(name).Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Path outside chart folder.");
            return path;
        }

        private static string EnsureDirectory(string path)
        {
            path = Path.GetFullPath(path);
            var parent = Path.GetDirectoryName(path);
            if (parent != null && !Directory.Exists(parent)) EnsureDirectory(parent);
            if (parent != null) CheckPath(parent);
            Directory.CreateDirectory(path);
            CheckPath(path);
            return path;
        }

        private static void CheckPath(string path)
        {
            path = Path.GetFullPath(path);
            const FileAttributes forbidden = FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)(0x40000 | 0x400000);
            if (path.StartsWith("\\\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
                throw new InvalidDataException("Only local paths are supported.");
            var ancestors = new Stack<string>();
            for (var current = path; current != null; current = Path.GetDirectoryName(current)) ancestors.Push(current);
            foreach (var current in ancestors)
                if ((File.GetAttributes(current) & forbidden) != 0) throw new InvalidDataException("Linked or offline path.");
        }

        private static long Copy(Stream input, Stream output, long limit, CancellationToken token, Stream zip = null)
        {
            var buffer = new byte[64 * 1024];
            long total = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                token.ThrowIfCancellationRequested();
                if (read > limit - total) throw new InvalidDataException("Size limit exceeded.");
                output.Write(buffer, 0, read);
                total += read;
                if (zip != null && zip.Length > MaxCompressedBytes) throw new InvalidDataException("ZIP size limit exceeded.");
            }
            token.ThrowIfCancellationRequested();
            return total;
        }

        private static string Digest(Stream input, CancellationToken token)
        {
            using (var sha = SHA256.Create())
            {
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, read, buffer, 0);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                token.ThrowIfCancellationRequested();
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static void TryDeleteFile(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public void Dispose() => TryDeleteFile(FilePath);
    }
}
