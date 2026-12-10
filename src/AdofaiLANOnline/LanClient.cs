using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed class LanClient
    {
        private readonly RoomConnection _connection;
        private readonly string _ticket, _chartEntry;
        private readonly int _packageLength;
        internal int PackageLength => _packageLength;
        internal string PackageHash { get; }
        private readonly BlockingCollection<JObject> _inbox = new BlockingCollection<JObject>(128);
        private System.Threading.Timer _keepalive;
        internal RoomSnapshot InitialRoom { get; }
        internal string AssignedName { get; }
        internal bool Closed => _connection.Closed;
        internal bool TryTake(out JObject msg) => _inbox.TryTake(out msg);
        internal bool Send(JObject msg) => _connection.Queue(msg);

        private LanClient(RoomConnection connection, RoomSnapshot initialRoom, string assignedName, string ticket, string packageHash, string chartEntry, int packageLength)
        {
            _connection = connection;
            InitialRoom = initialRoom;
            AssignedName = assignedName;
            _ticket = ticket;
            PackageHash = packageHash;
            _chartEntry = chartEntry;
            _packageLength = packageLength;
            connection.StartWriter();
            _keepalive = new System.Threading.Timer(_ => { if (!connection.Queue(Wire.Make("ping"))) Close(); }, null, 2000, 2000);
            new Thread(ReadLoop) { IsBackground = true }.Start();
        }

        internal static RoomSnapshot Discover(IPAddress ip, int port, CancellationToken cancel)
        {
            using (var tcp = new TcpClient(ip.AddressFamily))
            using (cancel.Register(tcp.Close))
            {
                var stream = Connect(tcp, ip, port, cancel);
                Wire.Write(stream, Wire.Encode(Wire.Make("discover")));
                var info = Wire.Read(stream, Wire.HandshakeTimeout);
                if (Wire.Text(info, "t", 16) != "discovered") throw Wire.Bad();
                return Parse(info, ip.ToString(), port, out _);
            }
        }

        internal static LanClient Join(IPAddress ip, int port, string name, string password, CancellationToken cancel)
        {
            var tcp = new TcpClient(ip.AddressFamily);
            try
            {
                RoomSnapshot initial;
                string ticket, packageHash, chartEntry, assignedName;
                int packageLength;
                using (cancel.Register(tcp.Close))
                {
                    var stream = Connect(tcp, ip, port, cancel);
                    var request = Wire.Make("join");
                    request["name"] = name;
                    Wire.Write(stream, Wire.Encode(request));
                    var msg = Wire.Read(stream, Wire.HandshakeTimeout);
                    string type = Wire.Text(msg, "t", 16);
                    if (type == "challenge")
                    {
                        if (password.Length == 0) throw new RoomException("此房间需要密码。");
                        var answer = Wire.Make("proof");
                        answer["proof"] = Wire.Proof(password, Wire.HexField(msg, "nonce", 64));
                        Wire.Write(stream, Wire.Encode(answer));
                        msg = Wire.Read(stream, Wire.HandshakeTimeout);
                        type = Wire.Text(msg, "t", 16);
                    }
                    if (type == "error") throw Reject(msg);
                    if (type != "joined") throw Wire.Bad();
                    initial = Parse(msg, ip.ToString(), port, out int round);
                    if (round != 0) throw Wire.Bad();
                    string assigned = Wire.Text(msg, "self", 32);
                    assignedName = assigned;
                    bool found = false;
                    foreach (var player in initial.Players)
                        if (!player.IsHost && player.Name == assigned) found = true;
                    if (!found) throw Wire.Bad();
                    ticket = Wire.HexField(msg, "ticket", 64);
                    packageHash = Wire.HexField(msg, "packageHash", 64);
                    chartEntry = Wire.Text(msg, "chartEntry", 240);
                    packageLength = Wire.Number(msg, "packageLength", 1, (int)ChartPackage.MaxCompressedBytes);
                }
                cancel.ThrowIfCancellationRequested();
                return new LanClient(new RoomConnection(tcp), initial, assignedName, ticket, packageHash, chartEntry, packageLength);
            }
            catch { tcp.Close(); throw; }
        }

        internal string DownloadChart(string scoreDirectory, CancellationToken cancel, Action<string> statusChanged = null)
        {
            if (string.IsNullOrWhiteSpace(scoreDirectory)) throw new RoomException("请先设置本机谱面目录。");
            string zipPath = Path.Combine(Path.GetTempPath(), "adofai-lan-" + Guid.NewGuid().ToString("N") + ".zip");
            bool created = false;
            try
            {
                using (var tcp = new TcpClient(IPAddress.Parse(InitialRoom.Ip).AddressFamily))
                using (cancel.Register(tcp.Close))
                {
                    var stream = Connect(tcp, IPAddress.Parse(InitialRoom.Ip), InitialRoom.Port, cancel);
                    var request = Wire.Make("chart");
                    request["ticket"] = _ticket;
                    Wire.Write(stream, Wire.Encode(request));
                    var manifest = Wire.Read(stream, Wire.HandshakeTimeout);
                    if (Wire.Text(manifest, "t", 16) != "chartData"
                        || Wire.Number(manifest, "length", 1, (int)ChartPackage.MaxCompressedBytes) != _packageLength)
                        throw Wire.Bad();
                    using (var file = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        statusChanged?.Invoke("downloading");
                        var buffer = new byte[Wire.ChunkSize];
                        var deadline = Stopwatch.StartNew();
                        long remaining = _packageLength;
                        while (true)
                        {
                            cancel.ThrowIfCancellationRequested();
                            int size = Wire.ReadChunk(stream, buffer, remaining, deadline);
                            if (size == 0) break;
                            file.Write(buffer, 0, size);
                            remaining -= size;
                        }
                    }
                }
                cancel.ThrowIfCancellationRequested();
                statusChanged?.Invoke("installing");
                return ChartPackage.Install(zipPath, PackageHash, _chartEntry, scoreDirectory, cancel);
            }
            finally
            {
                if (created)
                {
                    try { File.Delete(zipPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static NetworkStream Connect(TcpClient tcp, IPAddress ip, int port, CancellationToken cancel)
        {
            var pending = tcp.BeginConnect(ip, port, null, null);
            using (var signal = pending.AsyncWaitHandle)
            {
                if (WaitHandle.WaitAny(new[] { signal, cancel.WaitHandle }, Wire.HandshakeTimeout) != 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new RoomException("连接房间超时。");
                }
                cancel.ThrowIfCancellationRequested();
                tcp.EndConnect(pending);
            }
            tcp.NoDelay = true;
            return tcp.GetStream();
        }

        private static RoomException Reject(JObject msg)
        {
            switch (Wire.Text(msg, "code", 16))
            {
                case "password": return new RoomException("房间密码错误。");
                case "full": return new RoomException("房间人数已满。");
                case "started": return new RoomException("房间已开始游戏。");
                default: return Wire.Bad();
            }
        }

        internal static RoomSnapshot Parse(JObject info, string ip, int port, out int round)
        {
            int capacity = Wire.Number(info, "capacity", 2, LanServer.MaxCapacity);
            round = Wire.Number(info, "round", 0, int.MaxValue);
            bool awaitingReady = Wire.Flag(info, "awaitingReady");
            if (round == 0 && awaitingReady) throw Wire.Bad();
            string judgment = Wire.Text(info, "judgment", 8);
            if (!Wire.ValidJudgment(judgment) || !(info["players"] is JArray list) || list.Count < 1 || list.Count > capacity) throw Wire.Bad();
            var players = new RoomPlayer[list.Count];
            int hosts = 0;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < players.Length; i++)
            {
                if (!(list[i] is JObject player)) throw Wire.Bad();
                string name = Wire.Text(player, "name", 32);
                bool host = Wire.Flag(player, "host");
                if (host) hosts++;
                if (!names.Add(name)) throw Wire.Bad();
                var download = player["download"];
                float? downloadProgress = null;
                if (download == null) throw Wire.Bad();
                if (download.Type != JTokenType.Null)
                {
                    if (!Wire.TryProgress(download, out float progress)) throw Wire.Bad();
                    downloadProgress = progress;
                }
                if (round != 0 && downloadProgress.HasValue && downloadProgress.Value != 1f) throw Wire.Bad();
                var statusToken = player["downloadStatus"];
                var errorToken = player["downloadError"];
                if (statusToken != null && statusToken.Type != JTokenType.String) throw Wire.Bad();
                if (errorToken != null && errorToken.Type != JTokenType.String) throw Wire.Bad();
                string downloadStatus = statusToken == null ? null : (string)statusToken;
                string downloadError = errorToken == null ? null : Wire.Text(player, "downloadError", 128, true);
                if (downloadStatus != null && downloadStatus != "pending" && downloadStatus != "downloading"
                    && downloadStatus != "installing" && downloadStatus != "ready" && downloadStatus != "failed") throw Wire.Bad();
                if ((downloadStatus == "failed") != (downloadError != null)) throw Wire.Bad();
                players[i] = new RoomPlayer(name, host, downloadProgress, downloadStatus, downloadError);
            }
            if (hosts != 1) throw Wire.Bad();
            return new RoomSnapshot(ip, port, Wire.Text(info, "name", 64), Wire.Text(info, "description", 256, true),
                Wire.Text(info, "title", 128, true), Wire.Text(info, "artist", 128, true), Wire.HexField(info, "hash", 64),
                judgment, Wire.Flag(info, "password"), false, capacity, round != 0, players, awaitingReady,
                Wire.Flag(info, "roundOccupied"), info["syncMode"] == null || Wire.Flag(info, "syncMode"));
        }

        internal void Close()
        {
            Interlocked.Exchange(ref _keepalive, null)?.Dispose();
            _connection.Close();
        }

        private void ReadLoop()
        {
            try
            {
                while (!Closed)
                {
                    var msg = Wire.Read(_connection.Stream, Wire.FrameTimeout);
                    if (Wire.Text(msg, "t", 16) != "pong" && !_inbox.TryAdd(msg)) return;
                }
            }
            catch (Exception) { }
            finally { Close(); }
        }
    }
}
