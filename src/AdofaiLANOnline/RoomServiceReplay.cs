using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class RoomService
    {
        private readonly Dictionary<string, ReplayFrame> _latestReplays =
            new Dictionary<string, ReplayFrame>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _receivedReplaySequences =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private string _selectedWatchPlayer = "";
        private int _lastReplaySent;

        internal int CurrentRound => _round;
        internal string SelectedWatchPlayer => _selectedWatchPlayer;

        internal event Action<ReplayFrame> ReplayReceived;

        internal void SelectWatchPlayer(string player)
        {
            // Target selection is a room-level choice and must be available before Start.
            // Busy also covers migration/handoff and keeps routing stable while identities move.
            if (!IsSpectator || Busy || CurrentRoom == null)
            {
                Error = "仅空闲观战者可在房间中选择观战目标。";
                return;
            }
            string requested = player ?? "";
            string target = "";
            if (requested.Length != 0)
            {
                bool found = false;
                foreach (var candidate in CurrentRoom.Players)
                    if (string.Equals(candidate.Name, requested, StringComparison.Ordinal))
                    {
                        if (candidate.Spectator)
                        {
                            Error = "观战目标必须是参赛玩家。";
                            return;
                        }
                        target = candidate.Name;
                        found = true;
                        break;
                    }
                if (!found)
                {
                    Error = "观战目标已不在房间中。";
                    return;
                }
            }

            Error = "";
            bool changed = !string.Equals(_selectedWatchPlayer, target, StringComparison.Ordinal);
            _selectedWatchPlayer = target;
            if (changed)
            {
                _latestReplays.Clear();
                // A finished or paused target can resend the same cached terminal frame
                // when reselected. Its prior subscription must not reject that snapshot.
                _receivedReplaySequences.Remove(target);
            }
            if (_server != null)
            {
                if (!_server.SetHostWatchTarget(target)) Error = "无法切换观战目标，请刷新房间状态。";
            }
            else if (_client == null || !_client.Send(new JObject
                {
                    ["t"] = "watchTarget",
                    ["name"] = target
                })) Error = "无法切换观战目标，请检查连接。";
            if (Error.Length != 0) _selectedWatchPlayer = "";
        }

        internal ReplayFrame LatestReplay(string player)
        {
            if (string.IsNullOrEmpty(player)) return null;
            return _latestReplays.TryGetValue(player, out var frame) ? frame : null;
        }

        internal void SendReplay(ReplayFrame frame)
        {
            if (IsSpectator || !InRound || AwaitingReady || frame == null || !Wire.ValidReplayFrame(frame)
                || frame.Round != _round || frame.Sequence <= _lastReplaySent) return;
            bool sent;
            if (_server != null) sent = _server.SendHostReplay(frame);
            else sent = _client != null && _lastStart == _round && _client.SendReplay(frame);
            if (sent) _lastReplaySent = frame.Sequence;
        }

        private void AcceptReplay(JObject message, int round)
        {
            string player = Wire.Text(message, "name", 32);
            ReplayFrame frame = Wire.ReadReplay(message, player);
            if (frame.Round != round || round == 0 || !InRound || AwaitingReady || !IsSpectator
                || !string.Equals(player, SelectedWatchPlayer, StringComparison.Ordinal)) return;
            bool foundTarget = false;
            foreach (var member in CurrentRoom.Players)
                if (string.Equals(member.Name, player, StringComparison.Ordinal) && !member.Spectator)
                {
                    foundTarget = true;
                    break;
                }
            if (!foundTarget) return;
            if (_receivedReplaySequences.TryGetValue(player, out int previous) && frame.Sequence <= previous) return;
            _receivedReplaySequences[player] = frame.Sequence;
            _latestReplays[player] = frame;
            ReplayReceived?.Invoke(frame);
        }

        private void ResetReplayState()
        {
            _latestReplays.Clear();
            _receivedReplaySequences.Clear();
            _lastReplaySent = 0;
        }

        private void SyncSelectedWatchPlayer(RoomSnapshot room)
        {
            if (room == null) { _selectedWatchPlayer = ""; return; }
            string local = LocalPlayerName;
            foreach (var player in room.Players)
                if (player.Name == local)
                {
                    _selectedWatchPlayer = player.Spectator ? player.WatchTarget : "";
                    return;
                }
        }
    }
}
