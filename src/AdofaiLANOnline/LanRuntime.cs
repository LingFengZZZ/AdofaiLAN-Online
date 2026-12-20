using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdofaiLANOnline
{
    internal sealed partial class LanRuntime : MonoBehaviour
    {
        private readonly AccuracyLeaderboard _leaderboard = new AccuracyLeaderboard();
        private AccuracySnapshot _lastAccuracy;
        private float _nextAccuracySample;
        private RoomService _rooms;
        internal static LanRuntime Instance { get; private set; }
        private ReadyGate _gate;
        private Harmony _readyPatches;
        private bool _leavingChart, _enteringChart, _returnAfterLoad;
        private bool _spectatorInputReady;

        private void Awake()
        {
            Instance = this;
            try { _readyPatches = ReadyGate.Install(); }
            catch (Exception e) { Plugin.Log("准备闸门安装失败: " + e); }
            try { LanPauseMenu.Install(); }
            catch (Exception e) { Plugin.Log("暂停菜单两项限制安装失败: " + e); }
            try { SpectatorPlayback.Install(); _spectatorInputReady = true; }
            catch (Exception e) { Plugin.Log("观战演播输入补丁安装失败: " + e); }
            _rooms = RoomService.Instance;
            _rooms.GameStarted += StartChart;
            _rooms.RoundReleased += ReleaseChart;
            _rooms.AccuracyReceived += OnAccuracy;
            _rooms.RoundEnded += OnRoundEnded;
            _rooms.ResultsReady += OpenRoundResults;
            SceneManager.activeSceneChanged += OnSceneChanged;
        }

        private void Update()
        {
            LobbyPortal.Tick();
            _rooms.Pump();
            SpectatorPlayback.Tick();
            if (_gate != null && !_leavingChart && !_returnAfterLoad && !_rooms.InRound && _rooms.Results == null)
                OnRoundEnded();
            if (_showingResults && _rooms.Results == null && !_rooms.InRound) ReturnResultsOverlayToRoom();
            if ((_waitingForResults || _showingResults) && _rooms.CurrentRoom == null)
            {
                // The room vanished under the result/waiting page: leave the chart and reopen the lobby.
                ReturnResultsOverlayToRoom();
            }
            CheckFinish();
            TickResultCountdown();
            if (_waitingForResults || _showingResults) return;
            if (_gate != null && !_leavingChart)
            {
                if (_gate.Failure != null || _gate.LoadTimedOut)
                {
                    Plugin.Log("LAN 谱面加载失败: " + (_gate.Failure ?? "等待原版谱面加载超时"));
                    _rooms.Leave();
                    if (_enteringChart) EndChart(false);
                    else BeginReturnToRoom();
                }
                else if (_returnAfterLoad || _rooms.CurrentRoom == null)
                {
                    // Let the original loader finish its wipe before requesting another scene.
                    _returnAfterLoad = true;
                    if (_gate.LoadedForLan) BeginReturnToRoom();
                }
            }
            var room = _rooms.CurrentRoom;
            if (_gate == null || _leavingChart || _returnAfterLoad || room == null || !IsPlayingChart()) return;
            _leaderboard.SetRoster(room.Players);
            _leaderboard.Tick();
            if (_gate.Started && !_rooms.IsSpectator) { ProgressSync.Tick(); PublishAccuracy(); }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SceneManager.activeSceneChanged -= OnSceneChanged;
            EndChart(true);
            SpectatorPlayback.Uninstall();
            LanPauseMenu.Uninstall();
            _readyPatches?.UnpatchAll(_readyPatches.Id);
            if (_rooms == null) return;
            _rooms.GameStarted -= StartChart;
            _rooms.RoundReleased -= ReleaseChart;
            _rooms.AccuracyReceived -= OnAccuracy;
            _rooms.RoundEnded -= OnRoundEnded;
            _rooms.ResultsReady -= OpenRoundResults;
            _rooms.Leave();
            ChartSelection.SetDropEnabled(false);
        }

        private void OnSceneChanged(Scene previous, Scene current)
        {
            LanPauseMenu.RestoreCurrent();
            _leaderboard.Clear();
            _lastAccuracy = null;
            _nextAccuracySample = 0f;
            if (_enteringChart && current.name == ReadyGate.GameScene)
            {
                _enteringChart = false;
                LobbyUI.Instance?.FinishChartTransition(true);
                Plugin.Log("联机谱面场景已激活。");
            }
            if (_gate != null && !_gate.ObserveScene(current))
            {
                if (!_leavingChart)
                {
                    Plugin.Log("联机谱面加载或游玩中离开目标场景: " + current.name);
                    _rooms.Leave();
                }
                EndChart(false);
            }
        }

        private void StartChart(string localPath, string judgment)
        {
            if (_rooms.IsSpectator && !_spectatorInputReady)
            {
                _rooms.FailChartStart("观战输入隔离补丁未就绪，无法安全进入观战谱面，详情见游戏日志。");
                return;
            }
            if (_leavingChart || _enteringChart)
            {
                _rooms.ReturnToRoom();
                return;
            }
            EndChart(false);
            _pendingResults = null;
            _lobbyReady = false;
            var lobby = LobbyUI.Instance;
            if (_readyPatches == null || string.IsNullOrWhiteSpace(localPath) || lobby == null || !lobby.BeginChartTransition())
            {
                _rooms.FailChartStart("联机谱面入口未就绪，无法开始本局。");
                return;
            }
            _enteringChart = true;
            ProgressSync.Reset();
            _gate = ReadyGate.Arm();
            SpectatorPlayback.Begin();
            if (!ChartSync.Load(localPath, judgment))
            {
                EndChart(false);
                _rooms.FailChartStart("无法载入联机谱面，详情见游戏日志。");
            }
        }

        private void ReleaseChart() => _gate?.Permit();

        private void BeginReturnToRoom()
        {
            if (_leavingChart) return;
            _leavingChart = true;
            _returnAfterLoad = false;
            // A stalled/paused replay can own a zero time scale. Release it before the stock wipe.
            SpectatorPlayback.End();
            ResumeOfficialPause();
            StartCoroutine(ReturnToRoomScene());
        }

        private void EndChart(bool restorePrompt)
        {
            SpectatorPlayback.End();
            ResetSpectatorControls();
            ClearResultsOverlay();
            if (_enteringChart) LobbyUI.Instance?.FinishChartTransition(false);
            _enteringChart = _returnAfterLoad = false;
            _gate?.Clear(restorePrompt);
            _gate = null;
            _leaderboard.Clear();
            _lastAccuracy = null;
            _nextAccuracySample = 0f;
            ChartSync.Restore();
        }

        private void PublishAccuracy()
        {
            if (Time.unscaledTime < _nextAccuracySample) return;
            _nextAccuracySample = Time.unscaledTime + 0.2f;
            if (!AccuracySampler.TryRead(out var sample)) return;

            _leaderboard.SetSample(_rooms.LocalPlayerName, sample);
            if (SameAccuracy(_lastAccuracy, sample)) return;
            _rooms.SendAccuracy(sample);
            _lastAccuracy = sample;
        }

        private static bool SameAccuracy(AccuracySnapshot last, AccuracySnapshot next)
        {
            if (last == null || last.XAccuracy != next.XAccuracy) return false;
            for (int i = 0; i < next.Counts.Count; i++)
                if (last.Counts[i] != next.Counts[i]) return false;
            return true;
        }

        private void OnAccuracy(string player, AccuracySnapshot value)
        {
            if (_gate != null && IsPlayingChart()) _leaderboard.SetSample(player, value);
        }

        private void OnRoundEnded()
        {
            if (_waitingForResults || _showingResults)
            {
                ReturnResultsOverlayToRoom();
                return;
            }
            if (_gate == null || _leavingChart) return;
            if (_enteringChart || !_gate.LoadedForLan) _returnAfterLoad = true;
            else BeginReturnToRoom();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) _leaderboard.CancelDrag();
        }

        internal void ExitToRoomFromPause()
        {
            if (_gate == null || !ReadyGate.IsLanSceneActive || _leavingChart) return;
            ResumeOfficialPause();
            if (_rooms.InRound) _rooms.ReturnToRoom();
            BeginReturnToRoom();
        }

        private void ResumeOfficialPause()
        {
            var type = HarmonyLib.AccessTools.TypeByName("scrController");
            var controller = type == null ? null : HarmonyLib.AccessTools.Property(type, "instance")?.GetValue(null, null);
            if (controller == null) return;
            if (HarmonyLib.AccessTools.Property(type, "paused")?.GetValue(controller, null) is bool paused && paused)
                HarmonyLib.AccessTools.Method(type, "TogglePauseGame")?.Invoke(controller, null);
        }

        private void DrawInChartExitControls()
        {
            var room = _rooms.CurrentRoom;
            if (room == null || _gate?.LoadedForLan != true) return;
            float scale = Mathf.Clamp(Screen.height / 1080f, .75f, 2f);
            float bottom = Screen.height - 82f * scale;
            if (room.IsHost)
            {
                var rect = new Rect(24f * scale, bottom, 194f * scale, 50f * scale);
                if (LobbyUI.Instance?.GameplayButton(rect, "结束游戏", true) ?? GUI.Button(rect, "结束游戏"))
                    _rooms.EndRound();
            }
            else
            {
                var leaveRect = new Rect(24f * scale, bottom, 194f * scale, 50f * scale);
                var returnRect = new Rect(232f * scale, bottom, 194f * scale, 50f * scale);
                if (LobbyUI.Instance?.GameplayButton(leaveRect, "退出房间") ?? GUI.Button(leaveRect, "退出房间"))
                {
                    _rooms.Leave();
                    BeginReturnToRoom();
                }
                if (LobbyUI.Instance?.GameplayButton(returnRect, "退出到房间") ?? GUI.Button(returnRect, "退出到房间"))
                {
                    _rooms.ReturnToRoom();
                    BeginReturnToRoom();
                }
            }
        }

        private System.Collections.IEnumerator ReturnToRoomScene()
        {
            var loader = scrLoader.instance;
            if (loader == null)
            {
                _leavingChart = false;
                EndChart(true);
                Plugin.Log("原版加载器不可用，无法返回房间。");
                yield break;
            }

            bool returned = false;
            string stage = "等待原版转场完成";
            try
            {
                float deadline = Time.realtimeSinceStartup + 10f;
                while (WipeVisible(loader) && Time.realtimeSinceStartup < deadline) yield return null;
                if (WipeVisible(loader)) { Plugin.Log("返回大厅停止：原版遮罩持续可见。"); yield break; }
                stage = "请求原版加载选关场景";
                if (!TryReturnScene(loader)) yield break;
                stage = "等待选关场景激活";
                deadline = Time.realtimeSinceStartup + 10f;
                while (SceneManager.GetActiveScene().name != "scnLevelSelect" && Time.realtimeSinceStartup < deadline)
                    yield return null;
                if (SceneManager.GetActiveScene().name != "scnLevelSelect")
                {
                    Plugin.Log("返回大厅未切换场景，当前: " + SceneManager.GetActiveScene().name);
                    yield break;
                }

                stage = "等待选关 UI 响应";
                deadline = Time.realtimeSinceStartup + 10f;
                Component menu;
                while ((menu = LobbyPortal.CurrentLevelSelect) == null || !(LobbyPortal.Responsive?.GetValue(menu) is true))
                {
                    if (Time.realtimeSinceStartup >= deadline)
                    {
                        Plugin.Log("选关 UI 未就绪；存在=" + (menu != null) + ", responsive=" +
                            (menu == null ? "unknown" : LobbyPortal.Responsive?.GetValue(menu)?.ToString()));
                        yield break;
                    }
                    yield return null;
                }
                stage = "重新打开大厅 UI";
                var lobby = LobbyUI.Instance;
                if (lobby == null) { Plugin.Log("大厅 UI 已销毁。"); yield break; }
                lobby.OpenBehindWipe();
                lobby.EndTransition();
                returned = true;
            }
            finally
            {
                _leavingChart = false;
                EndChart(!returned);
                Plugin.Log(returned ? "成功返回联机房间大厅。" : "未能返回联机房间大厅，阶段: " + stage);
            }
            OnReturnedToLobby(returned);
        }

        private static readonly System.Reflection.PropertyInfo LoaderWipeActive =
            AccessTools.Property(typeof(scrLoader), "isWipingToBlack");

        private static bool WipeVisible(scrLoader loader) =>
            loader != null && LoaderWipeActive?.GetValue(loader) is true;

        private static bool TryReturnScene(scrLoader loader)
        {
            if (loader == null) return false;
            try
            {
                loader.LoadSceneWithTransition(WipeDirection.StartsFromLeft, "scnLevelSelect");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log("返回联机大厅失败: " + e.Message);
                return false;
            }
        }

        private static bool IsPlayingChart() => SceneManager.GetActiveScene().name == "scnGame";

        private void OnGUI()
        {
            if (!IsPlayingChart() || _gate == null || _leavingChart || _returnAfterLoad || _rooms.CurrentRoom == null ||
                _waitingForResults || _showingResults) return;
            DrawInChartExitControls();
            if (_rooms.IsSpectator) DrawSpectatorControls();
            else _gate.DrawButton(_rooms.MarkReady, _rooms.AwaitingReady);
            _leaderboard.Draw();
        }
    }
}
