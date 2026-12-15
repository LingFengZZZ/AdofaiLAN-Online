using System.Threading;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    internal sealed partial class LanServer
    {
        // Encode the candidate snapshot before committing any part of the edit.
        internal void UpdateSettings(string name, string description, string password, int capacity,
            bool syncMode, ChartPackage package = null, string hash = null, string title = null, string artist = null)
        {
            ChartPackage retired = null;
            lock (_gate)
            {
                if (Transferring) throw new RoomException("房主转让中，请稍后再试。");
                if (_stopped) throw new RoomException("房间已关闭。");
                if (capacity < 2 || capacity > MaxCapacity || capacity < _members.Count + 1)
                    throw new RoomException("人数上限不能小于当前房间人数。");
                if (package != null)
                {
                    if (RoundActive) throw new RoomException("请等待所有玩家返回房间后再换谱。");
                    foreach (var member in _members.Values)
                        if (member.Transfer != null || (!member.Installed && member.DownloadStatus != "failed"))
                            throw new RoomException("请等待当前谱面同步完成后再换谱。");
                }

                var state = State(package == null ? "room" : "chartChanged");
                state["name"] = name;
                state["description"] = description;
                state["password"] = (password ?? _password).Length != 0;
                state["capacity"] = capacity;
                state["syncMode"] = syncMode;
                if (package != null)
                {
                    state["title"] = title;
                    state["artist"] = artist;
                    state["hash"] = hash;
                    DescribePackage(state, package);
                    foreach (JObject player in (JArray)state["players"])
                    {
                        if ((bool)player["host"]) continue;
                        player["download"] = 0f;
                        player["downloadStatus"] = "pending";
                        player.Remove("downloadError");
                    }
                }
                var frame = Wire.Encode(state);
                _name = name;
                _description = description;
                if (password != null) _password = Wire.RoomKey(password);
                _capacity = capacity;
                _syncMode = syncMode;
                if (package != null)
                {
                    retired = _package;
                    _package = package;
                    _hash = hash;
                    _title = title;
                    _artist = artist;
                    ResetResults();
                    foreach (var member in _members.Values)
                    {
                        member.Delivered = member.Installed = false;
                        member.DownloadProgress = 0f;
                        member.DownloadStatus = "pending";
                        member.DownloadError = null;
                    }
                }
                _downloadDirty = false;
                Volatile.Write(ref _snapshot, MakeSnapshot(true));
                Broadcast(frame, null);
            }
            retired?.Dispose();
        }
    }
}
