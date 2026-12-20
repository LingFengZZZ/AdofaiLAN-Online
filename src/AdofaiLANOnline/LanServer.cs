using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class LanServer
    {
        internal const int DefaultPort = 1145;
        internal const int MaxCapacity = 32;
        private const int MaxConnections = (MaxCapacity - 1) * 2 + 12;
        private readonly object _gate = new object();
        private readonly TcpListener _listener;
        private readonly HashSet<RoomConnection> _connections = new HashSet<RoomConnection>();
        private readonly Dictionary<RoomConnection, Member> _members = new Dictionary<RoomConnection, Member>();
        private readonly Dictionary<string, Member> _tickets = new Dictionary<string, Member>(StringComparer.Ordinal);
        private readonly HashSet<RoomConnection> _unready = new HashSet<RoomConnection>();
        private readonly HashSet<RoomConnection> _playing = new HashSet<RoomConnection>();
        private bool _hostPlaying, _hostSpectator;
        private ChartPackage _package;
        private readonly System.Threading.Timer _downloadUpdates;
        private bool _hostReady, _awaitingReady, _downloadDirty, _packageDisposed;
        private bool _syncMode = true;

        private sealed class Member
        {
            internal RoomConnection Control, Transfer;
            internal string Name, Ticket, WatchTarget = "";
            internal float DownloadProgress;
            internal string DownloadStatus, DownloadError;
            internal bool Delivered, Installed, Spectator;
            internal int ReplaySequence;
        }
        private readonly BlockingCollection<JObject> _progress = new BlockingCollection<JObject>(64);
        private string _name, _description, _title, _artist, _password, _hostName, _ip;
        private string _hash;
        private readonly int _port;
        private int _capacity;
        private string _judgment = "standard";
        private int _round;
        private volatile bool _stopped;
        private RoomSnapshot _snapshot;
        // Round numbers remain monotonic even after everyone has returned.
        private bool RoundActive => _awaitingReady || _hostPlaying || _playing.Count != 0;
        internal bool Stopped => _stopped;
        internal RoomSnapshot Snapshot => Volatile.Read(ref _snapshot);
        internal bool TryProgress(out JObject message) => _progress.TryTake(out message);

        internal LanServer(string ip, int port, int capacity, string hostName, string name, string description,
            string title, string artist, string hash, string password, ChartPackage package,
            RoomSnapshot predecessor = null, string migrationId = null, string storedPasswordKey = null)
        {
            _ip = ip;
            _port = port;
            _capacity = capacity;
            _hostName = hostName;
            _name = name;
            _description = description;
            _title = title;
            _artist = artist;
            _hash = hash;
            _password = storedPasswordKey ?? Wire.RoomKey(password);
            if (predecessor != null) StageSuccessor(predecessor, migrationId);
            _package = package;
            _snapshot = MakeSnapshot(true);
            _listener = Socket.OSSupportsIPv6 ? new TcpListener(IPAddress.IPv6Any, port) : new TcpListener(IPAddress.Any, port);
            try
            {
                if (_listener.Server.AddressFamily == AddressFamily.InterNetworkV6) _listener.Server.DualMode = true;
                _listener.Server.ExclusiveAddressUse = true;
                _listener.Start(MaxConnections);
                _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _snapshot = MakeSnapshot(true);
                _downloadUpdates = new System.Threading.Timer(_ => PublishDownloads(), null, 250, 250);
                new Thread(AcceptLoop) { IsBackground = true }.Start();
            }
            catch { _downloadUpdates?.Dispose(); _listener.Stop(); throw; }
        }

        internal void Stop()
        {
            RoomConnection[] peers;
            lock (_gate)
            {
                if (_stopped) return;
                _stopped = true;
                peers = new RoomConnection[_connections.Count];
                _connections.CopyTo(peers);
            }
            _downloadUpdates.Dispose();
            _listener.Stop();
            foreach (var peer in peers) peer.Close();
            CleanupPackage();
        }

        internal void SetJudgment(string judgment)
        {
            lock (_gate)
            {
                if (_stopped || Transferring || _awaitingReady || !Wire.ValidJudgment(judgment)) return;
                _judgment = judgment;
                Publish();
            }
        }

        internal void SetSpectator(bool enabled, RoomConnection peer = null)
        {
            lock (_gate)
            {
                if (_stopped || RoundActive || Transferring) return;
                if (peer == null)
                {
                    if (enabled) RemoveReplayPlayer(_hostName);
                    _hostSpectator = enabled;
                    if (!enabled) _hostWatchTarget = "";
                }
                else if (_members.TryGetValue(peer, out var member))
                {
                    if (enabled) RemoveReplayPlayer(member.Name);
                    member.Spectator = enabled;
                    if (!enabled) member.WatchTarget = "";
                }
                else return;
                Publish();
            }
        }

        internal int StartGame()
        {
            lock (_gate)
            {
                if (_stopped || Transferring || RoundActive || _round == int.MaxValue)
                    throw new RoomException("请先等待所有玩家返回房间。");
                foreach (var member in _members.Values)
                    if (member.Control.Closed || !member.Installed)
                        throw new RoomException("请等待所有玩家安装完谱面。");
                _playing.Clear();
                ResetReplayRound();
                foreach (var member in _members.Values)
                    if (!member.Spectator) _playing.Add(member.Control);
                if (_hostSpectator && _playing.Count == 0) throw new RoomException("至少需要一名参赛玩家。");
                _round++;
                RecordStartingRoster();
                _hostPlaying = !_hostSpectator;
                _awaitingReady = true;
                _hostReady = _hostSpectator;
                _unready.Clear();
                _unready.UnionWith(_playing);
                Publish();
                var message = Wire.Make("start");
                message["round"] = _round;
                message["judgment"] = _judgment;
                message["hash"] = _hash;
                Broadcast(Wire.Encode(message), null);
                return _round;
            }
        }

        internal bool EndRound()
        {
            lock (_gate)
            {
                if (_stopped || _round == 0 || (!_awaitingReady && !_hostPlaying && _playing.Count == 0)) return false;
                int endedRound = _round;
                _awaitingReady = false;
                _hostReady = false;
                _hostPlaying = false;
                _unready.Clear();
                _playing.Clear();
                ResetResults();
                Publish();
                var message = Wire.Make("end");
                message["round"] = endedRound;
                Broadcast(Wire.Encode(message), null);
                return true;
            }
        }

        internal bool ReturnHostToRoom()
        {
            lock (_gate)
            {
                if (_stopped || _round == 0 || !_awaitingReady && !_hostPlaying) return false;
                return WithdrawRoundLocked(null);
            }
        }

        private bool ReturnMemberToRoom(RoomConnection requester, int round)
        {
            lock (_gate)
            {
                if (_stopped || round != _round || !_members.ContainsKey(requester)
                    || !_awaitingReady && !_playing.Contains(requester)) return false;
                return WithdrawRoundLocked(requester);
            }
        }

        private bool WithdrawRoundLocked(RoomConnection requester)
        {
            if (_stopped || _round == 0) return false;
            if (requester == null)
            {
                _hostPlaying = false;
                if (_awaitingReady) _hostReady = true;
            }
            else
            {
                _playing.Remove(requester);
                if (_awaitingReady) _unready.Remove(requester);
            }
            Publish();
            if (requester != null)
            {
                var acknowledgement = Wire.Make("withdrawn");
                acknowledgement["round"] = _round;
                requester.Queue(acknowledgement);
            }
            if (_awaitingReady) ReleaseIfReady();
            SettleIfFinished();
            return true;
        }

        internal void MarkReady()
        {
            lock (_gate)
            {
                if (_stopped || !_awaitingReady) return;
                _hostReady = true;
                ReleaseIfReady();
            }
        }

        private void ReleaseIfReady()
        {
            if (_stopped) return;
            if (!_hostPlaying && _playing.Count == 0)
            {
                _awaitingReady = false;
                _unready.Clear();
                Publish();
                return;
            }
            if (!_awaitingReady || !_hostReady || _unready.Count != 0) return;
            _awaitingReady = false;
            Publish();
            var message = Wire.Make("release");
            message["round"] = _round;
            Broadcast(Wire.Encode(message), null);
        }

        internal void SendProgress(float progress)
        {
            lock (_gate)
                if (!_stopped && _hostPlaying && !_awaitingReady && Wire.ValidProgress(progress))
                    PublishProgress(null, _hostName, progress);
        }

        internal void SendAccuracy(AccuracySnapshot sample)
        {
            lock (_gate)
                if (!_stopped && _hostPlaying && !_awaitingReady && Wire.ValidAccuracy(sample))
                    PublishAccuracy(null, _hostName, sample);
        }

        private void AcceptLoop()
        {
            try
            {
                while (!_stopped)
                {
                    var tcp = _listener.AcceptTcpClient();
                    RoomConnection peer = null;
                    try
                    {
                        lock (_gate)
                        {
                            if (!_stopped && _connections.Count < MaxConnections)
                            {
                                peer = new RoomConnection(tcp);
                                _connections.Add(peer);
                            }
                        }
                        if (peer == null) tcp.Close();
                        else new Thread(() => ReadPeer(peer)) { IsBackground = true }.Start();
                    }
                    catch (Exception) { tcp.Close(); if (peer != null) Remove(peer); }
                }
            }
            catch (Exception) { Stop(); }
        }

        private void ReadPeer(RoomConnection peer)
        {
            try
            {
                var request = Wire.Read(peer.Stream, Wire.HandshakeTimeout);
                switch (Wire.Text(request, "t", 16))
                {
                    case "discover":
                        JObject info;
                        lock (_gate) info = State("discovered");
                        Reply(peer, info);
                        return;
                    case "join":
                        Join(peer, Wire.Text(request, "name", 32).Trim(), request);
                        break;
                    case "chart":
                        TransferChart(peer, Wire.HexField(request, "ticket", 64));
                        return;
                    default: throw Wire.Bad();
                }
                if (peer.Closed) return;
                long lastProgress = -1000, lastAccuracy = -1000, lastReplay = 0;
                double replayTokens = 8;
                var elapsed = Stopwatch.StartNew();
                while (!peer.Closed && !_stopped)
                {
                    var message = Wire.Read(peer.Stream, Wire.FrameTimeout);
                    switch (Wire.Text(message, "t", 16))
                    {
                        case "ping": peer.Queue(Wire.Make("pong")); break;
                        case "leave": return;
                        case "installed":
                            lock (_gate)
                                if (!RoundActive && Wire.HexField(message, "hash", 64) == _package.Hash
                                    && _members.TryGetValue(peer, out var installed) && installed.Delivered && !installed.Installed)
                                {
                                    installed.Installed = true;
                                    installed.DownloadProgress = 1f;
                                    installed.DownloadStatus = "ready";
                                    installed.DownloadError = null;
                                    Publish();
                                }
                            break;
                        case "installFailed":
                            string installError = Wire.Text(message, "reason", 128, true);
                            lock (_gate)
                                if (!RoundActive && Wire.HexField(message, "hash", 64) == _package.Hash
                                    && _members.TryGetValue(peer, out var failed) && !failed.Installed)
                                {
                                    failed.DownloadProgress = 0f;
                                    failed.DownloadStatus = "failed";
                                    failed.DownloadError = string.IsNullOrEmpty(installError) ? "客户端安装谱面失败。" : installError;
                                    Publish();
                                }
                            break;
                        case "hostListening": case "moveReady": case "moveFail":
                            MigrationReply(peer, message);
                            break;
                        case "watch":
                            SetSpectator(Wire.Flag(message, "enabled"), peer);
                            break;
                        case "watchTarget":
                            SelectMemberWatchTarget(peer, Wire.Text(message, "name", 32, true));
                            break;
                        case "replay":
                            long replayNow = elapsed.ElapsedMilliseconds;
                            // A 20 Hz sender can arrive in bursts after scheduling or TCP jitter.
                            replayTokens = Math.Min(8, replayTokens + (replayNow - lastReplay) / 25d);
                            lastReplay = replayNow;
                            if (replayTokens < 1) break;
                            replayTokens -= 1;
                            ReceiveMemberReplay(peer, message);
                            break;
                        case "finish":
                            FinishMember(peer, message);
                            break;
                        case "withdraw":
                            int withdrawRound = Wire.Number(message, "round", 1, int.MaxValue);
                            ReturnMemberToRoom(peer, withdrawRound);
                            break;
                        case "ready":
                            int readyRound = Wire.Number(message, "round", 1, int.MaxValue);
                            lock (_gate)
                                if (_awaitingReady && _round == readyRound && !peer.Closed && _unready.Remove(peer))
                                    ReleaseIfReady();
                            break;
                        case "progress":
                        case "accuracy":
                            bool accuracyMessage = Wire.Text(message, "t", 16) == "accuracy";
                            AccuracySnapshot accuracy = null;
                            if (accuracyMessage)
                            {
                                if (!Wire.TryAccuracy(message, out accuracy)) throw Wire.Bad();
                            }
                            else if (!Wire.TryProgress(message, out _)) throw Wire.Bad();
                            int round = Wire.Number(message, "round", 1, int.MaxValue);
                            long now = elapsed.ElapsedMilliseconds;
                            if (now - (accuracyMessage ? lastAccuracy : lastProgress) < 100) break;
                            if (accuracyMessage) lastAccuracy = now;
                            else lastProgress = now;
                            lock (_gate)
                            {
                                if (_round != round || _awaitingReady || !_playing.Contains(peer) || !_members.TryGetValue(peer, out var sender)) break;
                                if (accuracyMessage) PublishAccuracy(peer, sender.Name, accuracy);
                                else if (Wire.TryProgress(message, out float progress)) PublishProgress(peer, sender.Name, progress);
                            }
                            break;
                        default: throw Wire.Bad(); // In particular, remote users cannot start or set judgment.
                    }
                }
            }
            catch (Exception) { /* Socket/protocol failure is scoped to this peer. */ }
            finally { peer.Close(); Remove(peer); }
        }

        private void TransferChart(RoomConnection peer, string ticket)
        {
            Member member;
            ChartPackage package;
            lock (_gate)
            {
                if (_stopped || RoundActive || Transferring || !_tickets.TryGetValue(ticket, out member)
                    || member.Control.Closed || !member.Control.Address.Equals(peer.Address)
                    || member.Transfer != null || member.Installed) throw Wire.Bad();
                package = _package;
                member.Transfer = peer;
                member.Delivered = false;
                member.DownloadProgress = 0;
                member.DownloadStatus = "downloading";
                member.DownloadError = null;
                _downloadDirty = true;
            }

            try
            {
                using (var archive = new FileStream(package.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (archive.Length != package.Length || archive.Length <= 0 || archive.Length > ChartPackage.MaxCompressedBytes)
                        throw Wire.Bad();
                    var manifest = Wire.Make("chartData");
                    manifest["length"] = archive.Length;
                    Reply(peer, manifest);
                    var deadline = Stopwatch.StartNew();
                    var buffer = new byte[Wire.ChunkSize];
                    long total = 0;
                    while (total < archive.Length)
                    {
                        if (_stopped || peer.Closed || member.Control.Closed) return;
                        int count = archive.Read(buffer, 0, (int)Math.Min(buffer.Length, archive.Length - total));
                        if (count == 0) throw new EndOfStreamException();
                        Wire.WriteChunk(peer.Stream, buffer, count, deadline);
                        total += count;
                        lock (_gate)
                        {
                            member.DownloadProgress = Math.Min(0.99f, (float)total / package.Length);
                            _downloadDirty = true;
                        }
                    }
                    // The client cannot acknowledge until it receives the end marker and verifies its installation.
                    lock (_gate)
                    {
                        member.Delivered = true;
                        member.DownloadStatus = "installing";
                        member.DownloadProgress = 0.99f;
                        _downloadDirty = true;
                    }
                    Wire.WriteChunk(peer.Stream, buffer, 0, deadline);
                }
            }
            finally
            {
                lock (_gate) member.Transfer = null;
            }
        }

        private void PublishDownloads()
        {
            lock (_gate)
                if (!_stopped && _downloadDirty) Publish();
        }

        private void Join(RoomConnection peer, string name, JObject request)
        {
            bool migrating = request["move"] != null;
            string key;
            lock (_gate) key = _password;
            if (!migrating && key.Length != 0)
            {
                byte[] random = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
                string nonce = Wire.Hex(random);
                var challenge = Wire.Make("challenge");
                challenge["nonce"] = nonce;
                Reply(peer, challenge);
                var response = Wire.Read(peer.Stream, Wire.HandshakeTimeout);
                if (Wire.Text(response, "t", 16) != "proof") throw Wire.Bad();
                string proof = Wire.HexField(response, "proof", 64);
                if (!Wire.SameProof(proof, Wire.Proof(key, nonce)))
                {
                    Reject(peer, "password");
                    peer.Close();
                    return;
                }
            }
            string reject;
            lock (_gate)
            {
                if (_stopped || peer.Closed) return;
                bool watch = false;
                string watchTarget = "";
                if (migrating ? !AdmitMover(request, name, out watch, out watchTarget) : Transferring || key != _password) reject = "moving";
                else if (_members.Count + 1 >= _capacity) reject = "full";
                else if (RoundActive) reject = "started";
                else
                {
                    string assigned = migrating ? name : UniqueName(name);
                    byte[] random = new byte[32];
                    using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
                    var member = new Member
                    {
                        Control = peer,
                        Name = assigned,
                        WatchTarget = watchTarget,
                        Ticket = Wire.Hex(random),
                        Installed = migrating, Delivered = migrating, Spectator = watch,
                        DownloadProgress = migrating ? 1f : 0f,
                        DownloadStatus = migrating ? "ready" : "pending"
                    };
                    _members.Add(peer, member);
                    _tickets.Add(member.Ticket, member);
                    var joined = State("joined");
                    joined["self"] = assigned;
                    joined["ticket"] = member.Ticket;
                    DescribePackage(joined, _package);
                    peer.Queue(joined);
                    peer.StartWriter();
                    Publish(peer);
                    if (migrating) AfterMoverJoinedLocked();
                    return;
                }
            }
            Reject(peer, reject);
            peer.Close();
        }

        private string UniqueName(string original)
        {
            if (!HasPlayer(original)) return original;
            for (int i = 2; ; i++)
            {
                string suffix = " #" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                int count = Math.Min(original.Length, 32 - suffix.Length);
                if (char.IsHighSurrogate(original[count - 1])) count--;
                string candidate = original.Substring(0, count) + suffix;
                if (!HasPlayer(candidate)) return candidate;
            }
        }

        private bool HasPlayer(string name)
        {
            if (string.Equals(name, _hostName, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var existing in _members.Values)
                if (string.Equals(name, existing.Name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void Reply(RoomConnection peer, JObject message) => Wire.Write(peer.Stream, Wire.Encode(message));
        private static void Reject(RoomConnection peer, string code)
        {
            var message = Wire.Make("error");
            message["code"] = code;
            Reply(peer, message);
        }

        private void Remove(RoomConnection peer)
        {
            RoomConnection transfer = null;
            lock (_gate)
            {
                _connections.Remove(peer);
                if (_members.TryGetValue(peer, out var member))
                {
                    _members.Remove(peer);
                    RemoveReplayPlayer(member.Name);
                    if (_outgoing != null && !_outgoing.Broadcast) AbortHandoff();
                    _tickets.Remove(member.Ticket);
                    transfer = member.Transfer;
                    // This roster is frozen at the start. Disconnect explicitly exits its barrier.
                    _unready.Remove(peer);
                    _playing.Remove(peer);
                    if (!_stopped)
                    {
                        Publish();
                        if (_awaitingReady) ReleaseIfReady();
                        SettleIfFinished();
                    }
                }
            }
            transfer?.Close();
            CleanupPackage();
        }

        private void CleanupPackage()
        {
            lock (_gate)
            {
                if (!_stopped || _connections.Count != 0 || _packageDisposed) return;
                _packageDisposed = true;
            }
            // Stop can be called on the game thread.
            ThreadPool.QueueUserWorkItem(_ => _package.Dispose());
        }

        private RoomSnapshot MakeSnapshot(bool host)
        {
            var players = new RoomPlayer[_members.Count + 1];
            players[0] = new RoomPlayer(_hostName, true, spectator: _hostSpectator, finished: _finished.ContainsKey(_hostName),
                playing: _hostPlaying, watchTarget: WatchTargetInRoster(_hostWatchTarget));
            int i = 1;
            foreach (var member in _members.Values) players[i++] = new RoomPlayer(member.Name, false,
                member.DownloadProgress, member.DownloadStatus, member.DownloadError, member.Spectator,
                _finished.ContainsKey(member.Name), _playing.Contains(member.Control), WatchTargetInRoster(member.WatchTarget));
            return new RoomSnapshot(_ip, _port, _name, _description, _title, _artist, _hash, _judgment,
                _password.Length != 0, host, _capacity, RoundActive, players, _awaitingReady,
                RoundActive, _syncMode);
        }

        private JObject State(string kind)
        {
            var state = Wire.Make(kind);
            state["name"] = _name;
            state["description"] = _description;
            state["title"] = _title;
            state["artist"] = _artist;
            state["hash"] = _hash;
            state["password"] = _password.Length != 0;
            state["judgment"] = _judgment;
            state["capacity"] = _capacity;
            state["round"] = _round;
            state["awaitingReady"] = _awaitingReady;
            state["roundOccupied"] = RoundActive;
            state["syncMode"] = _syncMode;
            var players = new JArray(new JObject { ["name"] = _hostName, ["host"] = true, ["watch"] = _hostSpectator,
                ["watchTarget"] = WatchTargetInRoster(_hostWatchTarget),
                ["done"] = _finished.ContainsKey(_hostName), ["playing"] = _hostPlaying, ["download"] = JValue.CreateNull() });
            foreach (var member in _members.Values)
            {
                var player = new JObject { ["name"] = member.Name, ["host"] = false,
                    ["watch"] = member.Spectator, ["watchTarget"] = WatchTargetInRoster(member.WatchTarget),
                    ["done"] = _finished.ContainsKey(member.Name), ["playing"] = _playing.Contains(member.Control),
                    ["download"] = member.DownloadProgress, ["downloadStatus"] = member.DownloadStatus };
                if (member.DownloadError != null) player["downloadError"] = member.DownloadError;
                players.Add(player);
            }
            state["players"] = players;
            return state;
        }

        private static void DescribePackage(JObject message, ChartPackage package)
        {
            message["packageHash"] = package.Hash;
            message["chartEntry"] = package.ChartEntry;
            message["packageLength"] = package.Length;
        }

        private void Publish(RoomConnection exclude = null)
        {
            _downloadDirty = false;
            Volatile.Write(ref _snapshot, MakeSnapshot(true));
            if (_members.Count != 0) Broadcast(Wire.Encode(State("room")), exclude);
        }

        private void PublishProgress(RoomConnection sender, string name, float progress)
        {
            var message = Wire.Make("progress");
            message["name"] = name;
            message["p"] = progress;
            message["round"] = _round;
            if (sender != null) _progress.TryAdd(message);
            if (_members.Count != 0) Broadcast(Wire.Encode(message), sender);
        }

        private void PublishAccuracy(RoomConnection sender, string name, AccuracySnapshot sample)
        {
            var message = Wire.AccuracyMessage(name, _round, sample);
            if (sender != null) _progress.TryAdd(message);
            if (_members.Count != 0) Broadcast(Wire.Encode(message), sender);
        }

        private void Broadcast(byte[] bytes, RoomConnection exclude)
        {
            foreach (var peer in _members.Keys)
                if (peer != exclude) peer.Queue(bytes);
        }
    }
}
