using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class LanServer
    {
        // Protected by _gate; keep the starting roster for rows without results.
        private readonly List<string> _roundPlayers = new List<string>();
        private readonly Dictionary<string, RoundResult> _finished = new Dictionary<string, RoundResult>(StringComparer.Ordinal);
        private IReadOnlyList<RoundResult> _results;
        internal IReadOnlyList<RoundResult> Results => Volatile.Read(ref _results);

        private void ResetResults()
        {
            _roundPlayers.Clear();
            _finished.Clear();
            Volatile.Write(ref _results, null);
        }

        private void RecordStartingRoster()
        {
            ResetResults();
            if (!_hostSpectator) _roundPlayers.Add(_hostName);
            foreach (var member in _members.Values) if (!member.Spectator) _roundPlayers.Add(member.Name);
        }

        internal bool FinishHost(int round, RoundResult result)
        {
            lock (_gate)
            {
                if (_stopped || round != _round || _awaitingReady || !_hostPlaying || _results != null) return false;
                RecordFinish(_hostName, result);
                return true;
            }
        }

        private void FinishMember(RoomConnection peer, JObject message)
        {
            int round = Wire.Number(message, "round", 1, int.MaxValue);
            lock (_gate)
            {
                if (_stopped || round != _round || _awaitingReady || _results != null ||
                    !_playing.Contains(peer) || !_members.TryGetValue(peer, out var member)) return;
                RecordFinish(member.Name, Wire.ReadResult(message, member.Name));
            }
        }

        private void RecordFinish(string name, RoundResult result)
        {
            if (_finished.ContainsKey(name)) return;
            _finished.Add(name, new RoundResult(name, result.Sample, result.XPerfect));
            if (result.Sample != null) PublishAccuracy(null, name, result.Sample);
            Publish();
            SettleIfFinished();
        }

        private void SettleIfFinished()
        {
            if (_stopped || _awaitingReady || _results != null || _finished.Count == 0) return;
            if (!_hostPlaying && _playing.Count == 0) return;
            if (_hostPlaying && !_finished.ContainsKey(_hostName)) return;
            foreach (var peer in _playing)
                if (_members.TryGetValue(peer, out var member) && !_finished.ContainsKey(member.Name)) return;

            var rows = new List<RoundResult>(_roundPlayers.Count);
            foreach (string name in _roundPlayers)
                rows.Add(_finished.TryGetValue(name, out var result) ? result : new RoundResult(name, null, null));
            var ranked = RoundResult.Rank(rows);
            var message = Wire.Make("results");
            message["round"] = _round;
            var payload = new JArray();
            foreach (var result in ranked) payload.Add(Wire.ResultFields(result));
            message["rows"] = payload;
            byte[] frame;
            try { frame = Wire.Encode(message); }
            catch (RoomException e)
            {
                // A room this large cannot fit the settlement frame; keep the round unsettled
                // instead of tearing down every member connection from inside the room lock.
                Plugin.Log("结算消息超过帧上限，已保持未结算状态: " + e.Message);
                return;
            }
            foreach (var member in _members.Values)
                if (member.Spectator || _playing.Contains(member.Control)) member.Control.Queue(frame);
            Volatile.Write(ref _results, ranked);
        }
    }
}
