using System;
using System.Collections.Generic;

namespace AdofaiLANOnline
{
    internal sealed class RoomCreateRequest
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Password { get; set; }
        public string ChartPath { get; set; }
        public string ChartTitle { get; set; }
        public string ChartArtist { get; set; }
        public string Nickname { get; set; }
        public int Port { get; set; } = LanServer.DefaultPort;
        public int MaxPlayers { get; set; } = 8;
    }

    internal sealed class RoomSettings
    {
        // Null keeps the current chart. Local paths never go on the wire.
        internal ChartDetails Chart { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>null = 保持当前密码；"" = 取消密码；其他 = 设为该密码。</summary>
        public string Password { get; set; }
        public int MaxPlayers { get; set; }
        /// <summary>true = 同步模式（强制 No Fail），false = 竞速模式（使用玩家自己的设置）。</summary>
        public bool SyncMode { get; set; } = true;
    }

    internal sealed class RoomSnapshot
    {
        internal RoomSnapshot(string ip, int port, string name, string description, string chartTitle,
            string chartArtist, string chartHash, string judgment, bool hasPassword, bool isHost,
            int maxPlayers, bool started, RoomPlayer[] players, bool awaitingReady = false, bool roundOccupied = false,
            bool syncMode = true)
        {
            Ip = ip;
            Port = port;
            Name = name;
            Description = description;
            ChartTitle = chartTitle;
            ChartArtist = chartArtist;
            ChartHash = chartHash;
            Judgment = judgment;
            HasPassword = hasPassword;
            IsHost = isHost;
            MaxPlayers = maxPlayers;
            Started = started;
            AwaitingReady = awaitingReady;
            RoundOccupied = roundOccupied;
            SyncMode = syncMode;
            Players = Array.AsReadOnly(players);
        }

        public string Endpoint => Ip.IndexOf(':') < 0 ? Ip + ":" + Port : "[" + Ip + "]:" + Port;
        public string Ip { get; }
        public int Port { get; }
        public string Name { get; }
        public string Description { get; }
        public string ChartTitle { get; }
        public string ChartArtist { get; }
        public string ChartHash { get; }
        public string Judgment { get; }
        public bool HasPassword { get; }
        public bool IsHost { get; }
        public int MaxPlayers { get; }
        public bool Started { get; }
        public bool AwaitingReady { get; }
        public bool RoundOccupied { get; }
        public bool SyncMode { get; }
        public IReadOnlyList<RoomPlayer> Players { get; }
    }

    internal sealed class RoomPlayer
    {
        internal RoomPlayer(string name, bool isHost, float? downloadProgress = null,
            string downloadStatus = null, string downloadError = null, bool spectator = false, bool finished = false,
            bool playing = false, string watchTarget = null)
        {
            Name = name;
            IsHost = isHost;
            DownloadProgress = downloadProgress;
            DownloadStatus = downloadStatus;
            DownloadError = downloadError;
            Spectator = spectator;
            Finished = finished;
            Playing = playing;
            WatchTarget = watchTarget ?? "";
        }
        public string Name { get; }
        public bool IsHost { get; }
        public float? DownloadProgress { get; }
        public string DownloadStatus { get; }
        public string DownloadError { get; }
        public bool Spectator { get; }
        public bool Finished { get; }
        public bool Playing { get; }
        public string WatchTarget { get; }
    }

    internal sealed class RoomException : Exception
    {
        internal RoomException(string message) : base(message) { }
    }
}
