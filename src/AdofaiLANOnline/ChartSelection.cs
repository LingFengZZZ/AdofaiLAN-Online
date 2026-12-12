using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json;

namespace AdofaiLANOnline
{
    internal sealed class ChartDetails
    {
        internal ChartDetails(string path, string title, string artist)
        {
            Path = path;
            Title = title;
            Artist = artist;
        }

        internal string Path { get; }
        internal string Title { get; }
        internal string Artist { get; }
    }

    internal static class ChartSelection
    {
        internal const long MaxChartBytes = 16 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(true, true);
        private static readonly char[] InvalidPathCharacters = { '\0', '"', '<', '>', '|', '*', '?' };

        internal static bool TryRead(string path, out ChartDetails details, out string error)
        {
            details = null;
            error = null;
            try
            {
                if (!TryGetLocalPath(path, out var fullPath))
                {
                    error = "请选择本地磁盘上的 .adofai 文件。";
                    return false;
                }

                if (!HasLocalAttributes(fullPath))
                {
                    error = "请选择已保存到本地的谱面文件，避免使用链接或云端占位文件。";
                    return false;
                }

                using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length == 0 || stream.Length > MaxChartBytes)
                    {
                        error = "谱面大小必须在 1 字节至 16 MiB 之间。";
                        return false;
                    }

                    // The game interprets the original bytes. Preview failures must not block sync.
                    var fallback = PreviewText(Path.GetFileNameWithoutExtension(fullPath));
                    try { details = ReadPreview(stream, fullPath, fallback); }
                    catch (Exception ex) when (ex is JsonException || ex is DecoderFallbackException)
                    {
                        details = new ChartDetails(fullPath, fallback, string.Empty);
                    }
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                error = "无法读取谱面。请确认文件存在且可访问。";
            }
            return false;
        }

        // Title and artist are optional display fields with a 128-character wire limit.
        private static string PreviewText(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            int length = Math.Min(value.Length, 128);
            if (char.IsHighSurrogate(value[length - 1])) length--;
            var result = new StringBuilder(length);
            for (int i = 0; i < length; i++) result.Append(char.IsControl(value[i]) ? ' ' : value[i]);
            return result.ToString().Trim();
        }

        private static ChartDetails ReadPreview(Stream stream, string fullPath, string fallback)
        {
            using (var text = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: false))
            using (var json = new JsonTextReader(text) { MaxDepth = 64, DateParseHandling = DateParseHandling.None })
            {
                if (!ReadContent(json) || json.TokenType != JsonToken.StartObject)
                    throw new JsonReaderException();

                string title = null, song = null, artist = null, author = null;
                while (ReadProperty(json, out var name))
                {
                    if (name != "settings")
                    {
                        json.Skip();
                        continue;
                    }

                    if (json.TokenType != JsonToken.StartObject)
                        throw new JsonReaderException();

                    while (ReadProperty(json, out var key))
                    {
                        if (json.TokenType != JsonToken.String)
                        {
                            json.Skip();
                            continue;
                        }

                        var value = ((string)json.Value).Trim();
                        if (value.Length == 0) continue;
                        switch (key)
                        {
                            case "title": title = value; break;
                            case "song": song = value; break;
                            case "artist": artist = value; break;
                            case "author": author = value; break;
                        }
                    }
                }

                if (ReadContent(json))
                    throw new JsonReaderException();
                return new ChartDetails(fullPath, PreviewText(title ?? song ?? fallback), PreviewText(artist ?? author));
            }
        }

        private static bool ReadProperty(JsonTextReader reader, out string name)
        {
            name = null;
            if (!ReadContent(reader)) throw new JsonReaderException();
            if (reader.TokenType == JsonToken.EndObject) return false;
            if (reader.TokenType != JsonToken.PropertyName) throw new JsonReaderException();
            name = (string)reader.Value;
            if (!ReadContent(reader)) throw new JsonReaderException();
            return true;
        }

        private static bool ReadContent(JsonTextReader reader)
        {
            while (reader.Read())
                if (reader.TokenType != JsonToken.Comment) return true;
            return false;
        }

        private static bool HasLocalAttributes(string path)
        {
            // An ancestor may redirect a local-looking path. Reject reparse points and
            // offline or recall-on-access files before opening the chart.
            const FileAttributes RecallOnOpenOrAccess = (FileAttributes)(0x40000 | 0x400000);
            const FileAttributes Unavailable = FileAttributes.ReparsePoint | FileAttributes.Offline | RecallOnOpenOrAccess;
            var ancestor = path.Substring(0, 3);
            foreach (var segment in path.Substring(3).Split('\\'))
            {
                ancestor = Path.Combine(ancestor, segment);
                if ((File.GetAttributes(ancestor) & Unavailable) != 0) return false;
            }
            return true;
        }

        internal static string Browse(string currentPath)
        {
            if (!ChartDrop.IsWindows) return null;
            string initialDirectory = null;
            try
            {
                if (TryGetLocalPath(currentPath, out var previousPath))
                {
                    var directory = Path.GetDirectoryName(previousPath);
                    if (directory.Length == 3 || HasLocalAttributes(directory)) initialDirectory = directory;
                }
            }
            catch (ArgumentException) { }
            catch (IOException) { }

            const int FileCapacity = 32768;
            const int DialogFlags = 0x00080000 /* EXPLORER */ | 0x02000000 /* DONTADDTORECENT */ |
                0x00100000 /* NODEREFERENCELINKS */ | 0x00001000 /* FILEMUSTEXIST */ |
                0x00000800 /* PATHMUSTEXIST */ | 0x00000008 /* NOCHANGEDIR */;
            var file = Marshal.AllocHGlobal(FileCapacity * sizeof(char));
            try
            {
                Marshal.WriteInt16(file, 0);
                var options = new OpenFileName
                {
                    Size = Marshal.SizeOf(typeof(OpenFileName)),
                    Owner = ChartDrop.FindGameWindow(false),
                    Filter = "ADOFAI 谱面 (*.adofai)\0*.adofai\0\0",
                    FilterIndex = 1,
                    File = file,
                    MaxFile = FileCapacity,
                    InitialDirectory = initialDirectory,
                    Title = "选择本地 ADOFAI 谱面",
                    Flags = DialogFlags,
                    DefaultExtension = "adofai"
                };

                if (!GetOpenFileName(ref options)) return null;
                return TryGetLocalPath(Marshal.PtrToStringUni(file), out var selectedPath) ? selectedPath : null;
            }
            finally
            {
                Marshal.FreeHGlobal(file);
            }
        }

        internal static bool TryTakeDrop(out string path) => ChartDrop.TryTake(out path);

        // Call on the Unity UI thread, and disable on leaving Create or unloading the UI.
        internal static void SetDropEnabled(bool enabled) => ChartDrop.SetEnabled(enabled);

        internal static bool TryGetLocalPath(string path, out string fullPath)
        {
            fullPath = null;
            if (!ChartDrop.IsWindows || string.IsNullOrEmpty(path) || path.Length < 4 ||
                !((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')) ||
                path[1] != ':' || (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0 ||
                path.IndexOfAny(InvalidPathCharacters) >= 0 ||
                !string.Equals(Path.GetExtension(path), ".adofai", StringComparison.OrdinalIgnoreCase))
                return false;

            var candidate = Path.GetFullPath(path);
            // Local fixed, removable, optical and RAM disks. Check the volume type
            // before any file access, including paths on mapped network drives.
            uint driveType = GetDriveType(candidate.Substring(0, 3));
            if (driveType != 2 && driveType != 3 && driveType != 5 && driveType != 6) return false;
            fullPath = candidate;
            return true;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public int Size;
            public IntPtr Owner;
            public IntPtr Instance;
            public string Filter;
            public IntPtr CustomFilter;
            public int MaxCustomFilter;
            public int FilterIndex;
            public IntPtr File;
            public int MaxFile;
            public IntPtr FileTitle;
            public int MaxFileTitle;
            public string InitialDirectory;
            public string Title;
            public int Flags;
            public short FileOffset;
            public short FileExtension;
            public string DefaultExtension;
            public IntPtr CustomData;
            public IntPtr Hook;
            public IntPtr TemplateName;
            public IntPtr Reserved;
            public int ReservedFlags;
            public int ExtendedFlags;
        }

        [DllImport("comdlg32.dll", EntryPoint = "GetOpenFileNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetOpenFileName([In, Out] ref OpenFileName options);

        [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetDriveType(string rootPath);
    }
}
