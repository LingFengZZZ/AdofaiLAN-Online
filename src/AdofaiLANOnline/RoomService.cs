using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    // Owned by the game thread. Network/file workers return data; only Pump publishes UI state and events.
    internal sealed partial class RoomService
    {
        public static RoomService Instance { get; } = new RoomService();
        private readonly List<RoomSnapshot> _saved = new List<RoomSnapshot>();
        private Task<Action> _pending;
        private CancellationTokenSource _cancel;
        private Task _cleanup;
        private Task<string> _download;
        private string _downloadHash;
        private CancellationTokenSource _downloadCancel;
        private LanServer _server;
        private LanClient _client;
        private int _round, _lastStart, _lastRelease, _withdrawnRound;
        private bool _startPending, _readySent;

        public RoomService() { SavedRooms = _saved.AsReadOnly(); }
        public bool Busy => Transferring || _pending != null || _startPending || (_cleanup != null && !_cleanup.IsCompleted);
        public string Error { get; private set; } = "";
        public string Nickname { get; set; } = "玩家";
        public string LocalPlayerName => _client != null ? _client.AssignedName : HostName(CurrentRoom) ?? Nickname;
        public string LocalChartPath { get; private set; }
        public RoomSnapshot CurrentRoom { get; private set; }
        public IReadOnlyList<RoomSnapshot> SavedRooms { get; }
        public bool AwaitingReady => _lastStart != _lastRelease;
        public bool InRound => _round > 0 && _lastStart == _round && _withdrawnRound != _round;
        public event Action<string, string> GameStarted;
        public event Action RoundReleased;
        public event Action<string, float> ProgressReceived;
        public event Action<string, AccuracySnapshot> AccuracyReceived;
        public event Action RoundEnded;

        public void Create(RoomCreateRequest request)
        {
            if (!CanEnter()) return;
            try
            {
                if (request == null) throw new RoomException("缺少房间设置。");
                int port = request.Port == 0 ? LanServer.DefaultPort : Port(request.Port);
                int capacity = request.MaxPlayers;
                if (capacity < 2 || capacity > LanServer.MaxCapacity) throw new RoomException("人数上限须为 2–32。");
                string name = Input(request.Name?.Trim(), "房间名", 64);
                string nickname = PlayerName(string.IsNullOrWhiteSpace(request.Nickname) ? Nickname : request.Nickname);
                string desc = Input(request.Description, "房间简介", 256, true);
                string title = Input(request.ChartTitle, "谱面标题", 128, true);
                string artist = Input(request.ChartArtist, "谱面作者", 128, true);
                string password = Input(request.Password, "房间密码", 128, true);
                string path = request.ChartPath;
                string scoreDirectory = ModSettings.ScoreDirectory;
                Begin(cancel =>
                {
                    string fullPath = LocalPath(path);
                    string hash = HashChart(fullPath, cancel);
                    var package = ChartPackage.Build(fullPath, cancel, scoreDirectory);
                    LanServer server;
                    try
                    {
                        string ip = AdvertisedAddress();
                        cancel.ThrowIfCancellationRequested();
                        server = new LanServer(ip, port, capacity, nickname, name, desc, title, artist, hash, password, package);
                    }
                    catch { package.Dispose(); throw; }
                    return () =>
                    {
                        if (cancel.IsCancellationRequested) { server.Stop(); return; }
                        _server = server;
                        Nickname = nickname;
                        LocalChartPath = fullPath;
                        CurrentRoom = server.Snapshot;
                    };
                });
            }
            catch (RoomException e) { Error = e.Message; }
        }

        public void Add(string ip, int port)
        {
            if (Busy) return;
            try
            {
                IPAddress address = Address(ip);
                port = Port(port);
                Begin(cancel =>
                {
                    var room = LanClient.Discover(address, port, cancel);
                    return () => { if (!cancel.IsCancellationRequested) Save(room); };
                });
            }
            catch (RoomException e) { Error = e.Message; }
        }

        public void Join(RoomSnapshot room, string password)
        {
            if (!CanEnter()) return;
            try
            {
                if (room == null) throw new RoomException("请先添加房间。");
                IPAddress address = Address(room.Ip);
                int port = Port(room.Port);
                string name = PlayerName(Nickname);
                password = Input(password, "房间密码", 128, true);
                string scoreDirectory = ModSettings.ScoreDirectory;
                if (string.IsNullOrWhiteSpace(scoreDirectory)) throw new RoomException("请先设置本机谱面目录。");
                Begin(cancel =>
                {
                    var client = LanClient.Join(address, port, name, password, cancel);
                    return () =>
                    {
                        if (cancel.IsCancellationRequested) { client.Close(); return; }
                        _client = client;
                        Nickname = name;
                        CurrentRoom = client.InitialRoom;
                        SyncSelectedWatchPlayer(CurrentRoom);
                        Save(CurrentRoom);
                        _round = client.InitialRound;
                        BeginDownload(client, client.InitialOffer, CurrentRoom.ChartHash, scoreDirectory);
                    };
                });
            }
            catch (RoomException e) { Error = e.Message; }
        }

        public void Leave()
        {
            var pending = _pending;
            var cancel = _cancel;
            _pending = null;
            _cancel = null;
            if (pending != null)
            {
                // Discard the result but run its cleanup branch even if this is the final frame.
                _cleanup = Task.Run(async () =>
                {
                    try
                    {
                        cancel.Cancel();
                        var complete = await pending.ConfigureAwait(false);
                        complete();
                    }
                    catch (Exception) { }
                    finally { cancel.Dispose(); }
                });
            }
            Disconnect();
            Error = "";
        }

        private void Disconnect()
        {
            CancelMigration();
            var server = _server;
            var client = _client;
            _server = null;
            _client = null;
            CurrentRoom = null;
            LocalChartPath = null;
            _round = _lastStart = _lastRelease = _withdrawnRound = 0;
            _startPending = _readySent = false;
            ResetLocalResults();
            ResetReplayState();
            _selectedWatchPlayer = "";
            CancelDownload();
            if (server != null) server.Stop(); // No network reads/writes or thread joins; closes sockets to interrupt workers.
            if (client != null) client.Close(); // EOF is a normal, authoritative leave on the server.
        }

        public void SetJudgment(string judgment)
        {
            if (_server == null) { Error = "仅房主能设置判定。"; return; }
            if (!Wire.ValidJudgment(judgment)) { Error = "判定设置无效。"; return; }
            if (Busy) return;
            Error = "";
            _server.SetJudgment(judgment);
            CurrentRoom = _server.Snapshot;
        }

        public void SetLocalChart(string path)
        {
            if (Busy) return;
            if (_client == null || CurrentRoom == null) { Error = "加入房间后才能选择本机谱面。"; return; }
            if (CurrentRoom.Started) return;
            if (LocalChartPath == null) { Error = "正在自动下载谱面，请等待安装完成。"; return; }
            var room = CurrentRoom;
            Begin(cancel =>
            {
                string fullPath = LocalPath(path);
                if (HashChart(fullPath, cancel) != room.ChartHash) throw new RoomException("本机谱面与房主谱面不一致。");
                return () => { if (!cancel.IsCancellationRequested && CurrentRoom?.Started == false && _download == null && LocalChartPath != null && CurrentRoom.ChartHash == room.ChartHash) LocalChartPath = fullPath; };
            });
        }

        public void StartGame()
        {
            if (_server == null) { Error = "仅房主能开始游戏。"; return; }
            if (Busy) return;
            Error = "";
            _startPending = true;
        }

        public bool EndRound()
        {
            if (_server == null) { Error = "仅房主能结束当前谱面。"; return false; }
            if (!InRound || ! _server.EndRound()) return false;
            _withdrawnRound = _round;
            ResetWithdrawnRound();
            CurrentRoom = _server.Snapshot;
            Error = "";
            RoundEnded?.Invoke();
            return true;
        }

        internal void FailChartStart(string reason)
        {
            if (IsSpectator) ReturnToRoom();
            else if (_server != null) EndRound();
            else ReturnToRoom();
            Error = reason;
        }

        public void ReturnToRoom()
        {
            if (!InRound || CurrentRoom == null) return;
            if (IsSpectator) { FinishWatching(); return; }
            Error = "";
            if (_server != null)
            {
                if (_server.ReturnHostToRoom())
                {
                    _withdrawnRound = _round;
                    ResetWithdrawnRound();
                }
                CurrentRoom = _server.Snapshot;
                return;
            }
            if (_client != null)
            {
                var message = Wire.Make("withdraw");
                message["round"] = _round;
                if (_client.Send(message))
                {
                    _withdrawnRound = _round;
                    ResetWithdrawnRound();
                }
                else Error = "无法返回房间，请检查连接。";
            }
        }

        // Backwards-compatible alias; semantics are deliberately local-only.
        public void CancelRound() => ReturnToRoom();

        private void ResetWithdrawnRound()
        {
            _lastStart = 0;
            _lastRelease = 0;
            _readySent = false;
            ResetLocalResults();
            ResetReplayState();
        }

        public bool MarkReady()
        {
            if (IsSpectator || !AwaitingReady || _readySent) return false;
            if (_server != null)
            {
                _readySent = true;
                _server.MarkReady();
            }
            else if (_client != null)
            {
                var message = Wire.Make("ready");
                message["round"] = _round;
                _readySent = _client.Send(message);
            }
            return _readySent;
        }

        public void SendProgress(float progress)
        {
            if (IsSpectator || !Wire.ValidProgress(progress) || _lastRelease == 0 || AwaitingReady) return;
            if (_server != null) { _server.SendProgress(progress); return; }
            if (_client == null || _lastStart != _round) return;
            var message = Wire.Make("progress");
            message["round"] = _round;
            message["p"] = progress;
            _client.Send(message);
        }

        public void SendAccuracy(AccuracySnapshot sample)
        {
            if (IsSpectator || !Wire.ValidAccuracy(sample) || _lastRelease == 0 || AwaitingReady) return;
            if (_server != null) { _server.SendAccuracy(sample); return; }
            if (_client == null || _lastStart != _round) return;
            var message = Wire.AccuracyMessage(_client.AssignedName, _round, sample);
            _client.Send(message);
        }

        public void Pump()
        {
            if (_cleanup?.IsCompleted == true) _cleanup = null;
            FinishOperation();
            FinishDownload();
            PumpMigration();
            if (_server != null)
            {
                if (_server.Stopped) { Disconnect(); Error = "房间监听已关闭。"; return; }
                CurrentRoom = _server.Snapshot;
                if (Watching && !CurrentRoom.RoundOccupied && _server.Results == null) FinishWatching();
                if (Watching && AwaitingReady && !CurrentRoom.AwaitingReady) ReleaseRound(_round);
                for (int i = 0; i < 32 && _server != null && _server.TryProgress(out var msg); i++)
                {
                    string type = Wire.Text(msg, "t", 16);
                    if (type == "progress") AcceptProgress(msg, _lastRelease);
                    else if (type == "accuracy") AcceptAccuracy(msg, _lastRelease);
                    else if (type == "replay") AcceptReplay(msg, _lastRelease);
                    else if (type == "moveRoom" || type == "moveFail") HandleHostMigration(msg);
                    else throw Wire.Bad();
                }
                if (_startPending && _server != null)
                {
                    _startPending = false;
                    try { _round = _server.StartGame(); }
                    catch (RoomException e) { Error = e.Message; return; }
                    CurrentRoom = _server.Snapshot;
                    PreloadRound(_round, CurrentRoom.Judgment);
                }
                if (_server != null && InRound && AwaitingReady && _readySent && !CurrentRoom.AwaitingReady)
                    ReleaseRound(_round);
                if (_server != null) PublishResults(_server.Results);
            }
            var client = _client;
            if (client == null) return;
            for (int i = 0; i < 32 && _client == client && client.TryTake(out var message); i++)
            {
                try { HandleClient(message); }
                catch (RoomException e) { Disconnect(); Error = e.Message; return; }
                catch (JsonException) { Disconnect(); Error = Wire.Bad().Message; return; }
            }
            if (_client == client && client.Closed) { Disconnect(); Error = "已与房主断开连接。"; }
        }

        private void HandleClient(JObject message)
        {
            var room = CurrentRoom;
            switch (Wire.Text(message, "t", 16))
            {
                case "prepareHost": case "moveRoom": case "abortMove": case "commitMove":
                    HandleMigration(message);
                    break;
                case "chartChanged":
                    var next = LanClient.Parse(message, room.Ip, room.Port, out int sequence);
                    if (sequence != _round || next.RoundOccupied || room.RoundOccupied || InRound || _download != null)
                        throw Wire.Bad();
                    var offer = new LanClient.ChartOffer(message);
                    CurrentRoom = next;
                    Save(next);
                    ResetLocalResults();
                    BeginDownload(_client, offer, next.ChartHash, ModSettings.ScoreDirectory);
                    break;
                case "room":
                    var state = LanClient.Parse(message, room.Ip, room.Port, out int round);
                    if (state.ChartHash != room.ChartHash || round < _round) throw Wire.Bad();
                    // The host publishes a room-state snapshot just before the results frame.
                    // A non-occupied round alone is not proof that the watcher may leave yet.
                    if (Watching && round != _round && Results == null) FinishWatching();
                    _round = round;
                    CurrentRoom = state;
                    SyncSelectedWatchPlayer(state);
                    Save(state);
                    break;
                case "start":
                    int start = Wire.Number(message, "round", 1, int.MaxValue);
                    if (start != _round || start <= _lastStart || !room.AwaitingReady
                        || Wire.Text(message, "judgment", 8) != room.Judgment
                        || Wire.HexField(message, "hash", 64) != room.ChartHash || LocalChartPath == null) throw Wire.Bad();
                    PreloadRound(start, room.Judgment);
                    break;
                case "end":
                    int ended = Wire.Number(message, "round", 1, int.MaxValue);
                    if (ended != _round || (_lastStart != ended && _withdrawnRound != ended)) throw Wire.Bad();
                    _withdrawnRound = ended;
                    ResetWithdrawnRound();
                    RoundEnded?.Invoke();
                    break;
                case "withdrawn":
                    int withdrawn = Wire.Number(message, "round", 1, int.MaxValue);
                    if (withdrawn != _withdrawnRound) throw Wire.Bad();
                    break;
                case "release":
                    int release = Wire.Number(message, "round", 1, int.MaxValue);
                    if (release == _withdrawnRound) return;
                    if (release != _round || release != _lastStart || !AwaitingReady ||
                        (!_readySent && !IsSpectator) || room.AwaitingReady) throw Wire.Bad();
                    ReleaseRound(release);
                    break;
                case "results": AcceptResults(message); break;
                case "progress": AcceptProgress(message, _lastRelease); break;
                case "accuracy": AcceptAccuracy(message, _lastRelease); break;
                case "replay": AcceptReplay(message, _lastRelease); break;
                default: throw Wire.Bad();
            }
        }

        private void PreloadRound(int round, string judgment)
        {
            _lastStart = round;
            _withdrawnRound = 0;
            _readySent = false;
            ResetLocalResults();
            ResetReplayState();
            Error = "";
            if (IsSpectator) WatchStarted?.Invoke();
            GameStarted?.Invoke(LocalChartPath, judgment);
        }

        private void ReleaseRound(int round)
        {
            _lastRelease = round;
            RoundReleased?.Invoke();
        }

        // Joining and changing charts share one download, verification and installation path.
        private void BeginDownload(LanClient client, LanClient.ChartOffer offer, string chartHash, string directory)
        {
            LocalChartPath = null;
            Error = "";
            _downloadHash = offer.Hash;
            _downloadCancel = new CancellationTokenSource();
            var token = _downloadCancel.Token;
            _download = Task.Run(() =>
            {
                Plugin.Log("开始下载联机谱面包。文件长度: " + offer.Length);
                string path = client.DownloadChart(offer, directory, token, status =>
                {
                    if (status == "installing") Plugin.Log("谱面包传输完成，开始校验并安装。");
                });
                if (HashChart(path, token) != chartHash) throw Wire.Bad();
                return path;
            });
        }

        private void FinishDownload()
        {
            if (_download?.IsCompleted != true) return;
            var download = _download;
            _download = null;
            _downloadCancel.Dispose();
            _downloadCancel = null;
            try
            {
                string path = download.GetAwaiter().GetResult();
                var installed = Wire.Make("installed");
                installed["hash"] = _downloadHash;
                LocalChartPath = path;
                if (!_client.Send(installed)) throw new RoomException("无法确认谱面安装，请重新加入房间。");
                Plugin.Log("谱面下载、校验、安装和服务端确认均已完成。");
                Error = "";
            }
            catch (Exception e)
            {
                LocalChartPath = null;
                string reason = Failure(e);
                Plugin.Log("谱面下载/安装失败: " + e);
                try
                {
                    if (_client != null && !_client.Closed)
                    {
                        var failed = Wire.Make("installFailed");
                        failed["hash"] = _downloadHash;
                        failed["reason"] = reason.Length > 128 ? reason.Substring(0, 128) : reason;
                        _client.Send(failed);
                    }
                }
                catch (Exception reportError) { Plugin.Log("无法回报谱面安装失败: " + reportError.Message); }
                Error = "自动下载或安装谱面失败，请退出房间后重新加入。" + reason;
            }
        }

        private void CancelDownload()
        {
            if (_download == null) return;
            var task = _download;
            var cancel = _downloadCancel;
            _download = null;
            _downloadCancel = null;
            var previous = _cleanup;
            var cleanup = Task.Run(async () =>
            {
                try { cancel.Cancel(); await task.ConfigureAwait(false); }
                catch (Exception) { }
                finally { cancel.Dispose(); }
            });
            _cleanup = previous == null ? cleanup : Task.WhenAll(previous, cleanup);
        }

        private void AcceptProgress(JObject message, int round)
        {
            if (!Wire.TryProgress(message, out float progress)) throw Wire.Bad();
            if (Wire.Number(message, "round", 1, int.MaxValue) != round) return;
            string from = Wire.Text(message, "name", 32);
            foreach (var player in CurrentRoom.Players)
            {
                if (player.Name != from) continue;
                ProgressReceived?.Invoke(from, progress);
                return;
            }
        }

        private void AcceptAccuracy(JObject message, int round)
        {
            if (!Wire.TryAccuracy(message, out AccuracySnapshot sample)) throw Wire.Bad();
            if (round == 0 || CurrentRoom == null || _lastRelease != round || AwaitingReady || Wire.Number(message, "round", 1, int.MaxValue) != round) return;
            string from = Wire.Text(message, "name", 32);
            foreach (var player in CurrentRoom.Players)
            {
                if (player.Name != from) continue;
                if (CurrentRoom == null || _server == null && _client == null) return;
                AccuracyReceived?.Invoke(from, sample);
                return;
            }
        }

        private static string HostName(RoomSnapshot room)
        {
            if (room?.Players == null) return null;
            foreach (var player in room.Players) if (player.IsHost) return player.Name;
            return null;
        }

        private bool CanEnter()
        {
            if (Busy) return false;
            if (CurrentRoom == null) return true;
            Error = "请先离开当前房间。";
            return false;
        }

        private void Begin(Func<CancellationToken, Action> work)
        {
            Error = "";
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            _pending = Task.Run(() => work(token));
        }

        private void FinishOperation()
        {
            if (_pending == null || !_pending.IsCompleted) return;
            var task = _pending;
            var cancel = _cancel;
            _pending = null;
            _cancel = null;
            try { task.GetAwaiter().GetResult()(); }
            catch (Exception e) { Error = Failure(e); }
            finally { cancel.Dispose(); }
        }

        private static string Failure(Exception ex)
        {
            if (ex is RoomException) return ex.Message;
            if (ex is SocketException socket && socket.SocketErrorCode == SocketError.AddressAlreadyInUse) return "端口已被使用，请更换端口。";
            if (ex is JsonException || ex is System.Text.DecoderFallbackException) return Wire.Bad().Message;
            if (ex is InvalidDataException) return "谱面包无效或超过大小限制。";
            if (ex is UnauthorizedAccessException) return "无权访问谱面文件、安装目录或监听该端口。";
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return "本机谱面文件不存在。";
            if (ex is TimeoutException || ex is IOException || ex is SocketException) return "房间连接失败：请确认本机谱面可读，或房主已开房且地址、端口及防火墙设置正确。";
            return "房间操作失败，请检查设置后重试。";
        }

        private void Save(RoomSnapshot room)
        {
            for (int i = 0; i < _saved.Count; i++)
                if (_saved[i].Endpoint == room.Endpoint) { _saved[i] = room; return; }
            if (_saved.Count == 64) _saved.RemoveAt(0);
            _saved.Add(room);
        }

        private static string Input(string value, string label, int max, bool allowEmpty = false)
        {
            try { return Wire.CheckText(value ?? "", max, allowEmpty); }
            catch (Exception e) when (e is RoomException || e is System.Text.EncoderFallbackException)
            { throw new RoomException(label + "无效（最多 " + max + " 个字符，且不得含控制字符）。"); }
        }

        private static string PlayerName(string name) => Input(string.IsNullOrWhiteSpace(name) ? "玩家" : name.Trim(), "昵称", 32);
        private static int Port(int port) => port > 0 && port <= 65535 ? port : throw new RoomException("请输入 1–65535 的端口号。");
        private static IPAddress Address(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length == 0 || value.Length > 64 || !IPAddress.TryParse(value, out var address))
                throw new RoomException("请输入有效的单播 IP 地址（不含端口）。");
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.Broadcast)
                || address.IsIPv6Multicast || (address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes()[0] >= 224))
                throw new RoomException("请输入有效的单播 IP 地址（不含端口）。");
            return address;
        }

        private static string AdvertisedAddress()
        {
            try
            {
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                    {
                        var address = unicast.Address;
                        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address) || address.GetAddressBytes()[0] == 169) continue;
                        return address.ToString();
                    }
                }
            }
            catch (NetworkInformationException) { }
            return IPAddress.Loopback.ToString();
        }

        private static string LocalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || path.StartsWith("\\\\", StringComparison.Ordinal)
                || path.StartsWith("//", StringComparison.Ordinal) || !string.Equals(Path.GetExtension(path), ".adofai", StringComparison.OrdinalIgnoreCase))
                throw new RoomException("请选择本机的 .adofai 谱面文件。");
            return Path.GetFullPath(path);
        }

        private static string HashChart(string path, CancellationToken token)
        {
            const int maxChartBytes = 32 * 1024 * 1024;
            token.ThrowIfCancellationRequested();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                if (stream.Length <= 0 || stream.Length > maxChartBytes) throw new RoomException("谱面文件为空或大于 32 MiB。");
                var buffer = new byte[65536];
                int total = 0;
                int size;
                do
                {
                    token.ThrowIfCancellationRequested();
                    size = stream.Read(buffer, 0, buffer.Length);
                    if ((total += size) > maxChartBytes) throw new RoomException("谱面文件大于 32 MiB。");
                    if (size > 0) sha.TransformBlock(buffer, 0, size, buffer, 0);
                } while (size > 0);
                sha.TransformFinalBlock(buffer, 0, 0);
                return Wire.Hex(sha.Hash);
            }
        }
    }
}
