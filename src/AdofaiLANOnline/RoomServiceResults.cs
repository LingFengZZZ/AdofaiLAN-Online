using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class RoomService
    {
        internal IReadOnlyList<RoundResult> Results { get; private set; }
        internal event Action<IReadOnlyList<RoundResult>> ResultsReady;
        private bool _finishSent;

        internal bool IsSpectator
        {
            get
            {
                if (CurrentRoom == null) return false;
                string name = LocalPlayerName;
                foreach (var player in CurrentRoom.Players) if (player.Name == name) return player.Spectator;
                return false;
            }
        }
        internal bool Watching => InRound && IsSpectator;
        internal event Action WatchStarted;

        internal void SetSpectator(bool enabled)
        {
            if (Busy || CurrentRoom == null || CurrentRoom.RoundOccupied || InRound) return;
            Error = "";
            if (_server != null)
            {
                _server.SetSpectator(enabled);
                CurrentRoom = _server.Snapshot;
                return;
            }
            var request = Wire.Make("watch");
            request["enabled"] = enabled;
            if (_client?.Send(request) != true) Error = "未能切换观战模式，请检查连接。";
        }

        private void FinishWatching()
        {
            _withdrawnRound = _round;
            ResetWithdrawnRound();
        }

        internal bool ReportFinish(AccuracySnapshot sample, int? xPerfect)
        {
            if (!InRound || IsSpectator || _lastRelease != _round || _finishSent) return false;
            if (!Wire.ValidAccuracy(sample)) { sample = null; xPerfect = null; }
            if (xPerfect < 0 || xPerfect > 1000000000) xPerfect = null;
            var result = new RoundResult(null, sample, xPerfect);
            if (_server != null) _finishSent = _server.FinishHost(_round, result);
            else if (_client != null)
            {
                var message = Wire.ResultFields(result);
                message["t"] = "finish";
                message["round"] = _round;
                _finishSent = _client.Send(message);
            }
            return _finishSent;
        }

        internal bool ReturnLocalResultsToRoom()
        {
            if (Results == null || !InRound) return false;
            ReturnToRoom();
            return !InRound;
        }

        private void AcceptResults(JObject message)
        {
            int round = Wire.Number(message, "round", 1, int.MaxValue);
            if (!InRound || round != _round || _lastRelease != round || (!_finishSent && !Watching) || Results != null) return;
            var rows = Wire.ReadResults(message);
            PublishResults(rows);
        }

        private void PublishResults(IReadOnlyList<RoundResult> rows)
        {
            if (rows == null || Results != null || (!_finishSent && !Watching) || !InRound) return;
            Results = rows;
            ResultsReady?.Invoke(rows);
        }

        private void ResetLocalResults()
        {
            Results = null;
            _finishSent = false;
        }
    }
}
