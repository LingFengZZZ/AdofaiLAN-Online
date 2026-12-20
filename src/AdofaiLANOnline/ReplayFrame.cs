using System;
using System.Collections.Generic;

namespace AdofaiLANOnline
{
    internal sealed class ReplayKeyEvent
    {
        internal ReplayKeyEvent(int offsetMs, int key, bool down)
        {
            OffsetMs = offsetMs;
            Key = key;
            Down = down;
        }

        public int OffsetMs { get; }
        public int Key { get; }
        public bool Down { get; }
    }

    /// <summary>A bounded point-in-time gameplay snapshot plus input edges for one replay batch.</summary>
    internal sealed class ReplayFrame
    {
        private static readonly IReadOnlyList<int> EmptyInts = Array.AsReadOnly(new int[0]);
        private static readonly IReadOnlyList<ReplayKeyEvent> EmptyInputs = Array.AsReadOnly(new ReplayKeyEvent[0]);

        internal ReplayFrame(int round, int sequence, string player, int seqId, double songTime,
            bool paused, bool failed, float speed, IReadOnlyList<int> pressedKeys,
            IReadOnlyList<int> heldKeys, IReadOnlyList<ReplayKeyEvent> inputs)
            : this(round, sequence, player, seqId, songTime, paused, failed, speed,
                pressedKeys, heldKeys, inputs, null)
        {
        }

        internal ReplayFrame(int round, int sequence, string player, int seqId, double songTime,
            bool paused, bool failed, float speed, IReadOnlyList<int> pressedKeys,
            IReadOnlyList<int> heldKeys, IReadOnlyList<ReplayKeyEvent> inputs, IReadOnlyList<int> hitTiles)
        {
            Round = round;
            Sequence = sequence;
            Player = player;
            SeqId = seqId;
            SongTime = songTime;
            Paused = paused;
            Failed = failed;
            Speed = speed;
            PressedKeys = Copy(pressedKeys);
            HeldKeys = Copy(heldKeys);
            Inputs = Copy(inputs);
            HitTiles = Copy(hitTiles);
        }

        public int Round { get; }
        public int Sequence { get; }
        public string Player { get; }
        public int SeqId { get; }
        public double SongTime { get; }
        public bool Paused { get; }
        public bool Failed { get; }
        public float Speed { get; }
        public IReadOnlyList<int> PressedKeys { get; }
        public IReadOnlyList<int> HeldKeys { get; }
        public IReadOnlyList<ReplayKeyEvent> Inputs { get; }
        public IReadOnlyList<int> HitTiles { get; }

        internal ReplayFrame WithPlayer(string player) => new ReplayFrame(Round, Sequence, player,
            SeqId, SongTime, Paused, Failed, Speed, PressedKeys, HeldKeys, Inputs, HitTiles);

        private static IReadOnlyList<int> Copy(IReadOnlyList<int> source)
        {
            if (source == null || source.Count == 0) return EmptyInts;
            var copy = new int[source.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = source[i];
            return Array.AsReadOnly(copy);
        }

        private static IReadOnlyList<ReplayKeyEvent> Copy(IReadOnlyList<ReplayKeyEvent> source)
        {
            if (source == null || source.Count == 0) return EmptyInputs;
            var copy = new ReplayKeyEvent[source.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                var item = source[i];
                copy[i] = item == null ? null : new ReplayKeyEvent(item.OffsetMs, item.Key, item.Down);
            }
            return Array.AsReadOnly(copy);
        }
    }
}
