namespace AdofaiLANOnline
{
    internal sealed partial class RoomService
    {
        // Prepare the replacement off-thread. Only Pump can commit it to the original room.
        public bool UpdateRoom(RoomSettings settings)
        {
            if (_server == null) { Error = "仅房主能修改房间设置。"; return false; }
            if (settings == null) return false;
            if (Busy) { Error = "房间正在处理其他操作，请稍候再保存。"; return false; }
            try
            {
                string name = Input(settings.Name?.Trim(), "房间名", 64);
                string description = Input(settings.Description, "房间简介", 256, true);
                // null keeps the current password; an empty string removes it.
                string password = settings.Password == null ? null : Input(settings.Password, "房间密码", 128, true);
                int capacity = settings.MaxPlayers;
                if (capacity < 2 || capacity > LanServer.MaxCapacity) throw new RoomException("人数上限须为 2–32。");
                var server = _server;
                var chart = settings.Chart;
                bool sync = settings.SyncMode;
                if (chart != null)
                {
                    if (CurrentRoom.RoundOccupied) throw new RoomException("请等待所有玩家返回房间后再换谱。");
                    var directory = ModSettings.ScoreDirectory;
                    Begin(cancel =>
                    {
                        string path = LocalPath(chart.Path);
                        ChartPackage package;
                        string hash, title, artist;
                        using (System.IO.File.OpenRead(path))
                        {
                            if (!ChartSelection.TryRead(path, out var details, out var error)) throw new RoomException(error);
                            title = Input(details.Title, "谱面标题", 128, true);
                            artist = Input(details.Artist, "谱面作者", 128, true);
                            hash = HashChart(path, cancel);
                            package = ChartPackage.Build(path, cancel, directory);
                        }
                        return () =>
                        {
                            try
                            {
                                if (cancel.IsCancellationRequested || server != _server) return;
                                server.UpdateSettings(name, description, password, capacity, sync, package, hash, title, artist);
                                package = null; // Server owns it now.
                                LocalChartPath = path;
                                CurrentRoom = server.Snapshot;
                            }
                            finally { package?.Dispose(); }
                        };
                    });
                    return true;
                }
                server.UpdateSettings(name, description, password, capacity, sync);
                CurrentRoom = server.Snapshot;
                Error = "";
                return true;
            }
            catch (RoomException e)
            {
                Error = e.Message;
                return false;
            }
        }
    }
}
