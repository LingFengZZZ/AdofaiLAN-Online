using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class LanServer
    {
        private sealed class OutgoingHandoff
        {
            internal string Id, TargetName;
            internal RoomConnection TargetPeer;
            internal bool Broadcast;
        }

        private OutgoingHandoff _outgoing;
        private string _incomingMove;
        private bool _incomingReady;
        private readonly HashSet<string> _incomingExpected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _incomingSpectators = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _incomingWatchTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal bool Transferring
        {
            get
            {
                lock (_gate)
                    return _outgoing != null || (_incomingMove != null && !_incomingReady);
            }
        }

        internal bool IncomingReady
        {
            get
            {
                lock (_gate)
                    return _incomingMove != null && _incomingReady;
            }
        }

        private void StageSuccessor(RoomSnapshot predecessor, string migrationId)
        {
            if (string.IsNullOrEmpty(migrationId) || migrationId.Length != 64)
                throw new RoomException("房主转让标识无效。");
            _incomingMove = migrationId;
            _judgment = predecessor.Judgment;
            _syncMode = predecessor.SyncMode;
            foreach (var player in predecessor.Players)
            {
                if (string.Equals(player.Name, _hostName, StringComparison.OrdinalIgnoreCase))
                {
                    _hostSpectator = player.Spectator;
                    _hostWatchTarget = player.WatchTarget;
                    continue;
                }
                _incomingExpected.Add(player.Name);
                _incomingSpectators[player.Name] = player.Spectator;
                _incomingWatchTargets[player.Name] = player.WatchTarget;
            }
            if (_incomingExpected.Count == 0) throw new RoomException("没有需要迁移的成员。");
        }

        internal string BeginHostTransfer(string targetName)
        {
            lock (_gate)
            {
                if (_stopped) throw new RoomException("房间已关闭。");
                if (RoundActive) throw new RoomException("请等待所有玩家返回房间后再转让房主。");
                if (_outgoing != null || _incomingMove != null) throw new RoomException("当前已有转让正在进行。");
                if (string.IsNullOrEmpty(targetName)) throw new RoomException("请选择新的房主。");
                Member target = null;
                foreach (var member in _members.Values)
                    if (string.Equals(member.Name, targetName, StringComparison.Ordinal))
                        target = member;
                if (target == null || target.Control.Closed) throw new RoomException("目标成员已离开房间。");
                foreach (var member in _members.Values)
                    if (member.Transfer != null || member.DownloadStatus == "pending" ||
                        member.DownloadStatus == "downloading" || member.DownloadStatus == "installing")
                        throw new RoomException("请等待所有成员完成谱面同步后再转让房主。");
                if (target.DownloadStatus == "failed") throw new RoomException("目标成员尚未完成谱面安装。");

                byte[] random = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
                string id = Wire.Hex(random);
                var outgoing = new OutgoingHandoff { Id = id, TargetName = target.Name, TargetPeer = target.Control };
                _outgoing = outgoing;
                var prepare = State("prepareHost");
                prepare["move"] = id;
                prepare["roomKey"] = _password;
                prepare["port"] = _port;
                if (!target.Control.Queue(Wire.Encode(prepare)))
                {
                    _outgoing = null;
                    throw new RoomException("无法联系目标成员，房间保持不变。");
                }
                return id;
            }
        }

        private bool AdmitMover(JObject request, string name, out bool watch, out string watchTarget)
        {
            watch = false;
            watchTarget = "";
            if (_incomingMove == null || _incomingReady || string.IsNullOrEmpty(name)) return false;
            string move = Wire.HexField(request, "move", 64);
            if (!string.Equals(move, _incomingMove, StringComparison.Ordinal)) return false;
            string invitation = Wire.HexField(request, "invitation", 64);
            if (!Wire.SameProof(invitation, Wire.Proof(_incomingMove, name))) return false;
            string match = null;
            foreach (var expected in _incomingExpected)
                if (string.Equals(expected, name, StringComparison.OrdinalIgnoreCase)) { match = expected; break; }
            if (match == null) return false;
            _incomingExpected.Remove(match);
            if (_incomingSpectators.TryGetValue(match, out watch)) _incomingSpectators.Remove(match);
            if (_incomingWatchTargets.TryGetValue(match, out watchTarget)) _incomingWatchTargets.Remove(match);
            return true;
        }

        private void AfterMoverJoinedLocked()
        {
            if (_incomingMove == null || _incomingReady || _incomingExpected.Count != 0) return;
            _incomingReady = true;
            var ready = Wire.Make("moveReady");
            ready["move"] = _incomingMove;
            byte[] frame;
            try { frame = Wire.Encode(ready); }
            catch (RoomException) { return; }
            Publish();
            foreach (var member in _members.Values) member.Control.Queue(frame);
        }

        private void MigrationReply(RoomConnection peer, JObject message)
        {
            string type = Wire.Text(message, "t", 16);
            lock (_gate)
            {
                var outgoing = _outgoing;
                if (outgoing == null || !ReferenceEquals(peer, outgoing.TargetPeer)) return;
                string move = Wire.HexField(message, "move", 64);
                if (move != outgoing.Id) return;
                if (type == "hostListening")
                {
                    if (outgoing.Broadcast) return;
                    int port = Wire.Number(message, "port", 1, 65535);
                    string hostIp = peer.Address.IsIPv4MappedToIPv6
                        ? peer.Address.MapToIPv4().ToString() : peer.Address.ToString();
                    outgoing.Broadcast = true;
                    var request = Wire.Make("moveRoom");
                    request["move"] = outgoing.Id;
                    request["hostIp"] = hostIp;
                    request["hostPort"] = port;
                    var frame = Wire.Encode(request);
                    _progress.TryAdd(request);
                    Broadcast(frame, peer);
                    return;
                }
                if (type == "moveFail")
                {
                    string reason = Wire.Text(message, "reason", 128, true);
                    if (string.IsNullOrEmpty(reason)) reason = "新房主无法启动房间服务。";
                    AbortHandoffLocked(reason);
                }
            }
        }

        internal void CancelHostTransfer(string reason)
        {
            lock (_gate)
            {
                if (_outgoing != null) AbortHandoffLocked(reason ?? "房主转让已取消。");
            }
        }

        private void AbortHandoff()
        {
            lock (_gate) AbortHandoffLocked("成员离开，房主转让已取消。");
        }

        private void AbortHandoffLocked(string reason)
        {
            var outgoing = _outgoing;
            if (outgoing == null) return;
            _outgoing = null;
            var failure = Wire.Make("moveFail");
            failure["move"] = outgoing.Id;
            failure["reason"] = reason;
            if (outgoing.Broadcast)
            {
                var abort = Wire.Make("abortMove");
                abort["move"] = outgoing.Id;
                abort["reason"] = reason;
                Broadcast(Wire.Encode(abort), null);
            }
            _progress.TryAdd(failure);
        }
    }
}
