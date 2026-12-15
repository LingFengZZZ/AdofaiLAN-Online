using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    // AL28 (0.5.0): spectators and host transfer + unsigned 16-bit big-endian JSON byte count.
    internal static partial class Wire
    {
        internal const int FrameTimeout = 10000;
        internal const int HandshakeTimeout = 5000;
        internal const int TransferTimeout = 180000;
        internal const int ChunkSize = 48 * 1024;
        private const int MaxPayload = 16384;
        private static readonly byte[] Magic = { 0x41, 0x4c, 0x32, 0x38 };
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static JObject Make(string type) => new JObject { ["t"] = type };

        internal static byte[] Encode(JObject message)
        {
            byte[] body = Utf8.GetBytes(message.ToString(Formatting.None));
            if (body.Length < 1 || body.Length > MaxPayload) throw Bad();
            byte[] frame = new byte[6 + body.Length];
            Buffer.BlockCopy(Magic, 0, frame, 0, Magic.Length);
            frame[4] = (byte)(body.Length >> 8);
            frame[5] = (byte)body.Length;
            Buffer.BlockCopy(body, 0, frame, 6, body.Length);
            return frame;
        }

        internal static void Write(NetworkStream stream, byte[] frame)
        {
            stream.WriteTimeout = HandshakeTimeout;
            stream.Write(frame, 0, frame.Length);
        }

        internal static JObject Read(NetworkStream stream, int timeout)
        {
            var elapsed = Stopwatch.StartNew();
            byte[] header = new byte[6];
            ReadExact(stream, header, header.Length, elapsed, timeout);
            for (int i = 0; i < Magic.Length; i++)
                if (header[i] != Magic[i]) throw Bad();
            int size = (header[4] << 8) | header[5];
            if (size < 1 || size > MaxPayload) throw Bad();
            byte[] body = new byte[size];
            ReadExact(stream, body, body.Length, elapsed, timeout);
            using (var text = new StringReader(Utf8.GetString(body)))
            using (var reader = new JsonTextReader(text) { MaxDepth = 6, DateParseHandling = DateParseHandling.None })
            {
                if (!reader.Read() || reader.TokenType != JsonToken.StartObject) throw Bad();
                var obj = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw Bad();
                return obj;
            }
        }

        // After the JSON manifest, the dedicated chart socket carries bounded raw chunks and a zero-length trailer.
        internal static void WriteChunk(NetworkStream stream, byte[] bytes, int count, Stopwatch deadline)
        {
            if (count < 0 || count > ChunkSize) throw Bad();
            stream.WriteTimeout = ChunkTimeout(deadline);
            stream.WriteByte((byte)(count >> 8));
            stream.WriteByte((byte)count);
            if (count != 0) stream.Write(bytes, 0, count);
        }

        internal static int ReadChunk(NetworkStream stream, byte[] bytes, long remaining, Stopwatch deadline)
        {
            int timeout = ChunkTimeout(deadline);
            var elapsed = Stopwatch.StartNew();
            ReadExact(stream, bytes, 2, elapsed, timeout);
            int count = (bytes[0] << 8) | bytes[1];
            if (count > ChunkSize || count > remaining || (count == 0 && remaining != 0)) throw Bad();
            ReadExact(stream, bytes, count, elapsed, timeout);
            return count;
        }

        private static int ChunkTimeout(Stopwatch deadline)
        {
            int remaining = TransferTimeout - (int)deadline.ElapsedMilliseconds;
            if (remaining <= 0) throw new TimeoutException();
            return Math.Min(FrameTimeout, remaining);
        }

        private static void ReadExact(NetworkStream stream, byte[] buffer, int size, Stopwatch elapsed, int timeout)
        {
            for (int offset = 0; offset < size;)
            {
                int remaining = timeout - (int)elapsed.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException();
                stream.ReadTimeout = remaining;
                int count = stream.Read(buffer, offset, size - offset);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
        }

        internal static RoomException Bad() => new RoomException("收到不兼容或无效的 0.2.8 房间消息。");

        internal static string Text(JObject obj, string key, int max, bool allowEmpty = false)
        {
            var token = obj[key];
            if (token == null || token.Type != JTokenType.String) throw Bad();
            return CheckText((string)token, max, allowEmpty);
        }

        internal static string CheckText(string value, int max, bool allowEmpty)
        {
            if (value == null || value.Length > max || (!allowEmpty && string.IsNullOrWhiteSpace(value))) throw Bad();
            foreach (char c in value)
                if (char.IsControl(c)) throw Bad();
            // Also reject malformed Unicode (including unmatched surrogate escapes).
            Utf8.GetByteCount(value);
            return value;
        }

        internal static bool Flag(JObject obj, string key)
        {
            var token = obj[key];
            if (token == null || token.Type != JTokenType.Boolean) throw Bad();
            return (bool)token;
        }

        internal static int Number(JObject obj, string key, int min, int max)
        {
            var token = obj[key];
            if (token == null || token.Type != JTokenType.Integer || !int.TryParse(token.ToString(Formatting.None), out int value) || value < min || value > max) throw Bad();
            return value;
        }

        internal static bool TryProgress(JObject obj, out float progress) => TryProgress(obj["p"], out progress);

        internal static bool TryProgress(JToken token, out float progress)
        {
            progress = 0;
            if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer)) return false;
            if (!double.TryParse(token.ToString(Formatting.None), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
                || !(value >= 0d && value <= 1d)) return false;
            progress = (float)value;
            return true;
        }

        internal static bool ValidAccuracy(AccuracySnapshot sample)
        {
            if (sample == null || double.IsNaN(sample.XAccuracy) || double.IsInfinity(sample.XAccuracy)
                || sample.XAccuracy < 0d || sample.XAccuracy > 100d || sample.Counts == null || sample.Counts.Count != 7) return false;
            for (int i = 0; i < 7; i++)
                if (sample.Counts[i] < -1000000000 || sample.Counts[i] > 1000000000) return false;
            return true;
        }

        internal static bool TryAccuracy(JObject obj, out AccuracySnapshot sample)
        {
            sample = null;
            JToken accuracyToken = obj["x"];
            if (accuracyToken == null || (accuracyToken.Type != JTokenType.Float && accuracyToken.Type != JTokenType.Integer)) return false;
            if (!double.TryParse(accuracyToken.ToString(Formatting.None), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double accuracy)
                || double.IsNaN(accuracy) || double.IsInfinity(accuracy) || accuracy < 0d || accuracy > 100d) return false;
            JToken countsToken = obj["counts"];
            if (!(countsToken is JArray counts) || counts.Count != 7) return false;
            var values = new int[7];
            for (int i = 0; i < values.Length; i++)
            {
                JToken token = counts[i];
                if (token == null || token.Type != JTokenType.Integer
                    || !int.TryParse(token.ToString(Formatting.None), out values[i])
                    || values[i] < -1000000000 || values[i] > 1000000000) return false;
            }
            sample = new AccuracySnapshot(accuracy, values);
            return true;
        }

        internal static JObject AccuracyMessage(string name, int round, AccuracySnapshot sample)
        {
            var message = Make("accuracy");
            message["name"] = name;
            message["round"] = round;
            message["x"] = sample.XAccuracy;
            var counts = new JArray();
            for (int i = 0; i < 7; i++) counts.Add(sample.Counts[i]);
            message["counts"] = counts;
            return message;
        }

        internal static bool ValidProgress(float value) => value >= 0f && value <= 1f;
        internal static bool ValidJudgment(string value) => value == "wide" || value == "standard" || value == "strict";

        internal static string Hex(byte[] data) => BitConverter.ToString(data).Replace("-", "").ToLowerInvariant();
        internal static string HexField(JObject obj, string key, int length)
        {
            string value = Text(obj, key, length);
            if (value.Length != length) throw Bad();
            foreach (char c in value)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) throw Bad();
            return value;
        }

        internal static string RoomKey(string password)
        {
            if (string.IsNullOrEmpty(password)) return "";
            using (var hash = SHA256.Create()) return Hex(hash.ComputeHash(Utf8.GetBytes("AL28 room " + password)));
        }

        internal static string Proof(string password, string nonce)
        {
            using (var mac = new HMACSHA256(Utf8.GetBytes(password)))
                return Hex(mac.ComputeHash(Utf8.GetBytes("ADOFAI LAN 0.2 join " + nonce)));
        }

        internal static bool SameProof(string actual, string expected)
        {
            int diff = 0;
            for (int i = 0; i < expected.Length; i++) diff |= actual[i] ^ expected[i];
            return diff == 0;
        }
    }
}
