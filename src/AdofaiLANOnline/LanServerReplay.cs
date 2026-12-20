using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class LanServer
    {
        private readonly Dictionary<string, ReplayFrame> _latestReplay =
            new Dictionary<string, ReplayFrame>(StringComparer.Ordinal);
        private string _hostWatchTarget = "";
        private int _hostReplaySequence;

        internal bool SetHostWatchTarget(string player)
        {
            lock (_gate)
            {
                if (_stopped || !_hostSpectator || Transferring || !TryCanonicalReplayTarget(player, out string target)) return false;
                _hostWatchTarget = target;
                Publish();
                if (target.Length != 0 && _latestReplay.TryGetValue(target, out var frame))
                    _progress.TryAdd(Wire.ReplayMessage(frame, target));
                return true;
            }
        }

        internal bool SendHostReplay(ReplayFrame frame)
        {
            if (!Wire.ValidReplayFrame(frame)) return false;
            lock (_gate)
            {
                if (_stopped || !_hostPlaying || _hostSpectator || _awaitingReady || frame.Round != _round
                    || frame.Sequence <= _hostReplaySequence) return false;
                _hostReplaySequence = frame.Sequence;
                PublishReplay(frame.WithPlayer(_hostName), _hostName);
                return true;
            }
        }

        private void SelectMemberWatchTarget(RoomConnection peer, string player)
        {
            lock (_gate)
            {
                if (_stopped || !_members.TryGetValue(peer, out var member) || !member.Spectator
                    || !TryCanonicalReplayTarget(player, out string target)) return;
                member.WatchTarget = target;
                Publish();
                if (target.Length != 0 && _latestReplay.TryGetValue(target, out var frame))
                    peer.QueueRealtime(Wire.Encode(Wire.ReplayMessage(frame, target)));
            }
        }

        private bool TryCanonicalReplayTarget(string player, out string target)
        {
            target = "";
            if (player == null || player.Length > 32) return false;
            if (player.Length == 0) return true;
            if (string.Equals(player, _hostName, StringComparison.Ordinal))
            {
                if (_hostSpectator) return false;
                target = _hostName;
                return true;
            }
            foreach (var member in _members.Values)
                if (string.Equals(member.Name, player, StringComparison.Ordinal))
                {
                    if (member.Spectator) return false;
                    target = member.Name;
                    return true;
                }
            return false;
        }

        // During handoff, the selected target may reconnect after its watcher. Keep the
        // stored choice, exposing it only when that participant is present in this roster.
        private string WatchTargetInRoster(string player) =>
            TryCanonicalReplayTarget(player, out string target) ? target : "";

        private void ReceiveMemberReplay(RoomConnection peer, JObject message)
        {
            string name;
            lock (_gate)
            {
                if (_stopped || !_members.TryGetValue(peer, out var member) || !_playing.Contains(peer)
                    || _awaitingReady) return;
                name = member.Name;
            }
            ReplayFrame frame = Wire.ReadReplay(message, name);
            lock (_gate)
            {
                if (_stopped || frame.Round != _round || _awaitingReady || !_playing.Contains(peer)
                    || !_members.TryGetValue(peer, out var member) || !string.Equals(member.Name, name, StringComparison.Ordinal)
                    || frame.Sequence <= member.ReplaySequence) return;
                member.ReplaySequence = frame.Sequence;
                PublishReplay(frame, name);
            }
        }

        private void PublishReplay(ReplayFrame frame, string player)
        {
            _latestReplay[player] = frame;
            byte[] encoded = Wire.Encode(Wire.ReplayMessage(frame, player));
            foreach (var member in _members.Values)
                if (member.Spectator && string.Equals(member.WatchTarget, player, StringComparison.Ordinal))
                    member.Control.QueueRealtime(encoded);
            if (_hostSpectator && string.Equals(_hostWatchTarget, player, StringComparison.Ordinal))
                _progress.TryAdd(Wire.ReplayMessage(frame, player));
        }

        private void ResetReplayRound()
        {
            _latestReplay.Clear();
            _hostReplaySequence = 0;
            foreach (var member in _members.Values) member.ReplaySequence = 0;
        }

        private void RemoveReplayPlayer(string player)
        {
            if (player == null) return;
            _latestReplay.Remove(player);
            if (string.Equals(_hostWatchTarget, player, StringComparison.Ordinal)) _hostWatchTarget = "";
            foreach (var member in _members.Values)
                if (string.Equals(member.WatchTarget, player, StringComparison.Ordinal)) member.WatchTarget = "";
        }
    }
}
