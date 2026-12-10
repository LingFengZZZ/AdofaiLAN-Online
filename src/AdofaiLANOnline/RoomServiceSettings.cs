namespace AdofaiLANOnline
{
    internal sealed partial class RoomService
    {
        /// <summary>Host-only metadata edit. The chart itself is only settable while creating a room.</summary>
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
                if (!_server.UpdateSettings(name, description, password, capacity, settings.SyncMode))
                    throw new RoomException("人数上限不能小于当前房间人数。");
                CurrentRoom = _server.Snapshot;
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
