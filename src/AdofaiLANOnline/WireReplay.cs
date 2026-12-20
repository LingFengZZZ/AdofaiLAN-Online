using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal static partial class Wire
    {
        private const int MaxReplayKeys = 64;
        private const int MaxReplayInputs = 128;
        private const int MaxReplayHits = 64;
        private const int MaxReplayKeyCode = 509;
        private const int MaxReplayTile = 1000000;
        private const int MaxReplayOffsetMs = 50;
        private const double MaxReplaySongTime = 86400d;
        private const float MaxReplaySpeed = 20f;

        internal static JObject ReplayMessage(ReplayFrame frame, string player = null)
        {
            if (!ValidReplayFrame(frame)) throw Bad();
            var message = Make("replay");
            message["round"] = frame.Round;
            message["seq"] = frame.Sequence;
            if (!string.IsNullOrEmpty(player)) message["name"] = CheckText(player, 32, false);
            message["seqId"] = frame.SeqId;
            message["songTime"] = frame.SongTime;
            message["paused"] = frame.Paused;
            message["failed"] = frame.Failed;
            message["speed"] = frame.Speed;
            message["pressed"] = Ints(frame.PressedKeys);
            message["held"] = Ints(frame.HeldKeys);
            var inputs = new JArray();
            foreach (var input in frame.Inputs)
                inputs.Add(new JArray(input.OffsetMs, input.Key, input.Down));
            message["inputs"] = inputs;
            message["hits"] = Ints(frame.HitTiles);
            return message;
        }

        internal static ReplayFrame ReadReplay(JObject message, string player)
        {
            int round = Number(message, "round", 1, int.MaxValue);
            int sequence = Number(message, "seq", 1, int.MaxValue);
            int seqId = Number(message, "seqId", 0, MaxReplayTile);
            double songTime = Double(message, "songTime", 0d, MaxReplaySongTime);
            bool paused = Flag(message, "paused");
            bool failed = Flag(message, "failed");
            double speedValue = Double(message, "speed", 0.01d, MaxReplaySpeed);
            if (player == null) throw Bad();
            player = CheckText(player, 32, false);

            int[] pressed = ReadIntArray(message, "pressed", MaxReplayKeys, 0, MaxReplayKeyCode, true);
            int[] held = ReadIntArray(message, "held", MaxReplayKeys, 0, MaxReplayKeyCode, true);
            int[] hits = ReadIntArray(message, "hits", MaxReplayHits, 0, MaxReplayTile, false);
            if (!(message["inputs"] is JArray rawInputs) || rawInputs.Count > MaxReplayInputs) throw Bad();
            var inputs = new ReplayKeyEvent[rawInputs.Count];
            // Offset is the event's age before the frame's SongTime. In chronological order
            // (oldest edge first), those ages must be non-increasing.
            int previousOffset = MaxReplayOffsetMs;
            for (int i = 0; i < inputs.Length; i++)
            {
                if (!(rawInputs[i] is JArray row) || row.Count != 3) throw Bad();
                int offset = Integer(row[0], 0, MaxReplayOffsetMs);
                int key = Integer(row[1], 0, MaxReplayKeyCode);
                if (row[2].Type != JTokenType.Boolean || offset > previousOffset) throw Bad();
                previousOffset = offset;
                inputs[i] = new ReplayKeyEvent(offset, key, (bool)row[2]);
            }
            var frame = new ReplayFrame(round, sequence, player, seqId, songTime, paused, failed,
                (float)speedValue, pressed, held, inputs, hits);
            if (!ValidReplayFrame(frame)) throw Bad();
            return frame;
        }

        internal static bool ValidReplayFrame(ReplayFrame frame)
        {
            if (frame == null || frame.Round < 1 || frame.Sequence < 1 || frame.SeqId < 0 || frame.SeqId > MaxReplayTile
                || !Finite(frame.SongTime) || frame.SongTime < 0d || frame.SongTime > MaxReplaySongTime
                || float.IsNaN(frame.Speed) || float.IsInfinity(frame.Speed) || frame.Speed < 0.01f || frame.Speed > MaxReplaySpeed
                || !ValidKeyList(frame.PressedKeys, true) || !ValidKeyList(frame.HeldKeys, true)
                || frame.HitTiles == null || frame.HitTiles.Count > MaxReplayHits
                || frame.Inputs == null || frame.Inputs.Count > MaxReplayInputs) return false;
            foreach (int tile in frame.HitTiles) if (tile < 0 || tile > MaxReplayTile) return false;
            int previousOffset = MaxReplayOffsetMs;
            foreach (var input in frame.Inputs)
            {
                if (input == null || input.OffsetMs < 0 || input.OffsetMs > MaxReplayOffsetMs
                    || input.OffsetMs > previousOffset || input.Key < 0 || input.Key > MaxReplayKeyCode) return false;
                previousOffset = input.OffsetMs;
            }
            return true;
        }

        private static JArray Ints(IReadOnlyList<int> values)
        {
            var result = new JArray();
            foreach (int value in values) result.Add(value);
            return result;
        }

        private static int[] ReadIntArray(JObject message, string key, int maxCount, int min, int max, bool unique)
        {
            if (!(message[key] is JArray source) || source.Count > maxCount) throw Bad();
            var result = new int[source.Count];
            var seen = unique ? new HashSet<int>() : null;
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = Integer(source[i], min, max);
                if (unique && !seen.Add(result[i])) throw Bad();
            }
            return result;
        }

        private static int Integer(JToken token, int min, int max)
        {
            if (token == null || token.Type != JTokenType.Integer
                || !int.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int value) || value < min || value > max) throw Bad();
            return value;
        }

        private static double Double(JObject message, string key, double min, double max)
        {
            JToken token = message[key];
            if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer)
                || !double.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double value) || !Finite(value) || value < min || value > max) throw Bad();
            return value;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool ValidKeyList(IReadOnlyList<int> keys, bool unique)
        {
            if (keys == null || keys.Count > MaxReplayKeys) return false;
            var seen = unique ? new HashSet<int>() : null;
            foreach (int key in keys)
                if (key < 0 || key > MaxReplayKeyCode || unique && !seen.Add(key)) return false;
            return true;
        }
    }
}
