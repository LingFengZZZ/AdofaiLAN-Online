using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class RoomService
    {
        private sealed class HandoffState
        {
            internal bool Incoming;
            internal string Id, TargetName, SelfName, HostIp;
            internal int HostPort;
            internal CancellationTokenSource Cancel;
            internal Task<LanClient> JoinTask;
            internal Task<LanServer> BuildTask;
            internal LanClient OldClient, PendingClient;
            internal LanServer OldServer, PendingServer;
            internal DateTime StartedAtUtc;
        }

        private HandoffState _handoff;
        private const int HandoffTimeoutMilliseconds = 15000;
        internal bool Transferring => _handoff != null;

        public bool TransferHost(string targetName)
        {
            if (_server == null) { Error = "仅房主可以转让房主。"; return false; }
            if (Busy) { Error = "房间正在处理其他操作，请稍候。"; return false; }
            if (CurrentRoom == null || CurrentRoom.RoundOccupied || InRound)
            { Error = "请等待所有玩家返回房间后再转让房主。"; return false; }
            if (string.IsNullOrEmpty(targetName)) { Error = "请选择新的房主。"; return false; }
            if (string.Equals(targetName, HostName(CurrentRoom), StringComparison.Ordinal))
            { Error = "不能转让给自己。"; return false; }
            try
            {
                _handoff = new HandoffState
                {
                    OldServer = _server,
                    SelfName = HostName(CurrentRoom) ?? Nickname,
                    TargetName = targetName,
                    Cancel = new CancellationTokenSource(),
                    StartedAtUtc = DateTime.UtcNow
                };
                _handoff.Id = _server.BeginHostTransfer(targetName);
                Error = "";
                return true;
            }
            catch (RoomException e)
            {
                CancelAndDispose(_handoff);
                _handoff = null;
                Error = e.Message;
                return false;
            }
        }

        private void PumpMigration()
        {
            var handoff = _handoff;
            if (handoff == null) return;
            if ((DateTime.UtcNow - handoff.StartedAtUtc).TotalMilliseconds > HandoffTimeoutMilliseconds)
            {
                FailMigration(handoff, "房主转让超时，房间保持不变。");
                return;
            }
            if (handoff.Incoming) PumpIncomingHandoff(handoff);
            else PumpOutgoingHandoff(handoff);
        }

        private void PumpIncomingHandoff(HandoffState handoff)
        {
            if (handoff.BuildTask == null) return;
            if (!handoff.BuildTask.IsCompleted) return;
            if (handoff.PendingServer == null)
            {
                try { handoff.PendingServer = handoff.BuildTask.GetAwaiter().GetResult(); }
                catch (Exception e)
                {
                    SendMoveFailure(handoff, Failure(e));
                    FailMigration(handoff, Failure(e));
                    return;
                }
                var listening = Wire.Make("hostListening");
                listening["move"] = handoff.Id;
                listening["port"] = handoff.PendingServer.Snapshot.Port;
                if (handoff.OldClient == null || !handoff.OldClient.Send(listening))
                {
                    FailMigration(handoff, "无法通知原房主启动迁移。");
                    return;
                }
            }
            if (handoff.PendingServer.Stopped)
            {
                FailMigration(handoff, "新房主服务已停止。");
                return;
            }
            if (!handoff.PendingServer.IncomingReady) return;

            var server = handoff.PendingServer;
            var oldClient = handoff.OldClient;
            _server = server;
            _client = null;
            _round = _lastStart = _lastRelease = _withdrawnRound = 0;
            _startPending = _readySent = false;
            ResetLocalResults();
            CurrentRoom = server.Snapshot;
            SyncSelectedWatchPlayer(CurrentRoom);
            Save(CurrentRoom);
            CancelAndDispose(handoff);
            _handoff = null;
            oldClient?.Close();
            Error = "";
        }

        private void PumpOutgoingHandoff(HandoffState handoff)
        {
            if (handoff.JoinTask == null) return;
            if (!handoff.JoinTask.IsCompleted) return;
            if (handoff.PendingClient == null)
            {
                try { handoff.PendingClient = handoff.JoinTask.GetAwaiter().GetResult(); }
                catch (Exception e)
                {
                    FailMigration(handoff, "无法连接新房主：" + Failure(e));
                    return;
                }
            }
            var client = handoff.PendingClient;
            RoomSnapshot latest = client.InitialRoom;
            bool ready = false;
            while (client.TryTake(out var message))
            {
                string type = Wire.Text(message, "t", 16);
                if (type == "moveReady") { ready = true; break; }
                if (type == "room")
                    latest = LanClient.Parse(message, handoff.HostIp, handoff.HostPort, out _);
            }
            if (!ready)
            {
                if (client.Closed) FailMigration(handoff, "新房主连接已关闭，房间保持不变。");
                return;
            }

            var oldServer = handoff.OldServer;
            var oldClient = handoff.OldClient;
            _server = null;
            _client = client;
            _round = _lastStart = _lastRelease = _withdrawnRound = 0;
            _startPending = _readySent = false;
            ResetLocalResults();
            CurrentRoom = latest;
            SyncSelectedWatchPlayer(CurrentRoom);
            Save(CurrentRoom);
            CancelAndDispose(handoff);
            _handoff = null;
            if (oldServer != null) oldServer.Stop();
            else oldClient?.Close();
            Error = "";
        }

        private void HandleHostMigration(JObject message)
        {
            string type = Wire.Text(message, "t", 16);
            var handoff = _handoff;
            if (handoff == null || handoff.Incoming) return;
            if (type == "moveFail")
            {
                string reason = Wire.Text(message, "reason", 128, true);
                FailMigration(handoff, string.IsNullOrEmpty(reason) ? "房主转让失败，房间保持不变。" : reason);
                return;
            }
            if (type != "moveRoom") return;
            string move = Wire.HexField(message, "move", 64);
            if (move != handoff.Id || handoff.JoinTask != null) return;
            string ip = Wire.Text(message, "hostIp", 64);
            int port = Wire.Number(message, "hostPort", 1, 65535);
            StartJoiningNewHost(handoff, ip, port);
        }

        private void HandleMigration(JObject message)
        {
            string type = Wire.Text(message, "t", 16);
            if (type == "prepareHost")
            {
                if (_handoff != null || _client == null || CurrentRoom == null) return;
                BeginIncomingHandoff(message);
                return;
            }
            if (type == "moveRoom")
            {
                if (_handoff != null || _client == null || CurrentRoom == null) return;
                var handoff = new HandoffState
                {
                    OldClient = _client,
                    SelfName = _client.AssignedName,
                    Cancel = new CancellationTokenSource(),
                    StartedAtUtc = DateTime.UtcNow
                };
                handoff.Id = Wire.HexField(message, "move", 64);
                string ip = Wire.Text(message, "hostIp", 64);
                int port = Wire.Number(message, "hostPort", 1, 65535);
                _handoff = handoff;
                StartJoiningNewHost(handoff, ip, port);
                return;
            }
            if (type == "abortMove")
            {
                if (_handoff == null) return;
                string move = Wire.HexField(message, "move", 64);
                if (move != _handoff.Id) return;
                string reason = Wire.Text(message, "reason", 128, true);
                FailMigration(_handoff, string.IsNullOrEmpty(reason) ? "房主转让失败，房间保持不变。" : reason);
            }
        }

        private void BeginIncomingHandoff(JObject message)
        {
            string move = Wire.HexField(message, "move", 64);
            string roomKey = Wire.Text(message, "roomKey", 64, true);
            if (roomKey.Length != 0) roomKey = Wire.HexField(message, "roomKey", 64);
            int preferredPort = Wire.Number(message, "port", 1, 65535);
            var predecessor = LanClient.Parse(message, CurrentRoom.Ip, CurrentRoom.Port, out _);
            string hostName = _client.AssignedName;
            string chartPath = LocalChartPath;
            string scoreDirectory = ModSettings.ScoreDirectory;
            var handoff = new HandoffState
            {
                Incoming = true,
                Id = move,
                SelfName = hostName,
                OldClient = _client,
                Cancel = new CancellationTokenSource(),
                StartedAtUtc = DateTime.UtcNow
            };
            var token = handoff.Cancel.Token;
            handoff.BuildTask = Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(chartPath)) throw new RoomException("缺少本地联机谱面。");
                var package = ChartPackage.Build(chartPath, token, scoreDirectory);
                try
                {
                    token.ThrowIfCancellationRequested();
                    string ip = AdvertisedAddress();
                    try
                    {
                        return new LanServer(ip, preferredPort, predecessor.MaxPlayers, hostName,
                            predecessor.Name, predecessor.Description, predecessor.ChartTitle, predecessor.ChartArtist,
                            predecessor.ChartHash, "", package, predecessor, move, roomKey);
                    }
                    catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
                    {
                        return new LanServer(ip, 0, predecessor.MaxPlayers, hostName,
                            predecessor.Name, predecessor.Description, predecessor.ChartTitle, predecessor.ChartArtist,
                            predecessor.ChartHash, "", package, predecessor, move, roomKey);
                    }
                }
                catch
                {
                    package.Dispose();
                    throw;
                }
            });
            _handoff = handoff;
        }

        private void StartJoiningNewHost(HandoffState handoff, string ip, int port)
        {
            try
            {
                IPAddress address = IPAddress.Parse(ip);
                if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
                handoff.HostIp = address.ToString();
                handoff.HostPort = port;
                string invitation = Wire.Proof(handoff.Id, handoff.SelfName);
                handoff.JoinTask = Task.Run(() => LanClient.Join(address, port, handoff.SelfName, "",
                    handoff.Cancel.Token, handoff.Id, invitation));
            }
            catch (Exception e)
            {
                FailMigration(handoff, "新房主地址无效：" + Failure(e));
            }
        }

        private void FailMigration(HandoffState handoff, string reason)
        {
            if (!ReferenceEquals(_handoff, handoff)) return;
            _handoff = null;
            Error = reason;
            try
            {
                if (handoff.Incoming)
                {
                    SendMoveFailure(handoff, reason);
                }
                else if (handoff.OldServer != null)
                {
                    handoff.OldServer.CancelHostTransfer(reason);
                }
                handoff.Cancel.Cancel();
                handoff.PendingClient?.Close();
                if (handoff.PendingServer != null) handoff.PendingServer.Stop();
                else if (handoff.BuildTask != null)
                {
                    handoff.BuildTask.ContinueWith(task =>
                    {
                        if (task.Status == TaskStatus.RanToCompletion) task.Result.Stop();
                    }, TaskScheduler.Default);
                }
            }
            catch (Exception) { }
            finally
            {
                try { handoff.Cancel.Dispose(); } catch (ObjectDisposedException) { }
            }
        }

        private static void SendMoveFailure(HandoffState handoff, string reason)
        {
            if (handoff.OldClient == null || handoff.OldClient.Closed) return;
            try
            {
                var failure = Wire.Make("moveFail");
                failure["move"] = handoff.Id;
                failure["reason"] = string.IsNullOrEmpty(reason) ? "新房主无法启动房间服务。" : reason;
                handoff.OldClient.Send(failure);
            }
            catch (Exception) { }
        }

        private void CancelMigration()
        {
            var handoff = _handoff;
            _handoff = null;
            if (handoff == null) return;
            CancelAndDispose(handoff);
            try { handoff.PendingClient?.Close(); } catch (Exception) { }
            try { handoff.PendingServer?.Stop(); } catch (Exception) { }
            if (handoff.PendingServer == null && handoff.BuildTask != null)
            {
                handoff.BuildTask.ContinueWith(task =>
                {
                    if (task.Status == TaskStatus.RanToCompletion) task.Result.Stop();
                }, TaskScheduler.Default);
            }
        }

        private static void CancelAndDispose(HandoffState handoff)
        {
            if (handoff == null) return;
            try { handoff.Cancel?.Cancel(); } catch (Exception) { }
            try { handoff.Cancel?.Dispose(); } catch (Exception) { }
        }
    }
}
