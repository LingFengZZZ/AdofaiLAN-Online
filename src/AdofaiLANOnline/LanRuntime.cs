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
        private const string ReturnScene = "scnLevelSelect";
        private bool _leavingChart, _enteringChart;
        private float? _returnRetryAt;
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
            // Keep ownership across attempts, including late scene changes during the retry delay.
            if (_leavingChart)
            {
                if (_returnRetryAt.HasValue && Time.realtimeSinceStartup >= _returnRetryAt.Value)
                {
                    _returnRetryAt = null;
                    StartCoroutine(ReturnToRoomScene());
                }
                return;
            }
            SpectatorPlayback.Tick();
            if (_gate != null && !_rooms.InRound && _rooms.Results == null)
                OnRoundEnded();
            if (_showingResults && _rooms.Results == null && !_rooms.InRound) ReturnResultsOverlayToRoom();
            if ((_waitingForResults || _showingResults) && _rooms.CurrentRoom == null)
            {
                // The room vanished under the result/waiting page: leave the chart and reopen the lobby.
                ReturnResultsOverlayToRoom();
            }
            if (_leavingChart) return;
            CheckFinish();
            TickResultCountdown();
            if (_waitingForResults || _showingResults || _leavingChart || _gate == null) return;
            _gate.ReportSlowLoad(_rooms.AwaitingReady);
            if (_gate.Failure != null || _gate.LoadTimedOut)
            {
                string reason = "联机谱面加载失败：" + (_gate.Failure ?? "等待原版谱面加载超时");
                Plugin.Log(reason);
                _rooms.FailChartStart(reason);
                if (_gate != null) BeginReturnToRoom();
                return;
            }
            var room = _rooms.CurrentRoom;
            if (room == null) { BeginReturnToRoom(); return; }
            if (!IsPlayingChart()) return;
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
            if (_gate != null && !_gate.ObserveScene(current) && !_leavingChart)
            {
                Plugin.Log("联机谱面加载或游玩中离开目标场景: " + current.name);
                if (current.name == "scnEditor" || current.name == "scnCLS" || current.name == ReturnScene)
                {
                    _gate.Fail("原版载谱转入 " + current.name);
                    return;
                }
                _rooms.Leave();
                EndChart(false);
            }
            else if (_leavingChart && _enteringChart && current.name != ReadyGate.GameScene)
            {
                // The start wipe fell back to a menu/editor scene. Stop waiting for scnGame;
                // the active return coroutine can now take the official path from here.
                _enteringChart = false;
                LobbyUI.Instance?.FinishChartTransition(false);
                Plugin.Log("进谱未到达游戏场景，结束待完成的入场等待并继续返回流程: " + current.name);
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
            _gate?.CancelStart();
            Plugin.Log("请求返回联机大厅：场景=" + SceneManager.GetActiveScene().name +
                ", 目标=" + GCS.sceneToLoad + ", 进入中=" + _enteringChart + ", 已就绪=" + _gate?.LoadedForLan);
            StartCoroutine(ReturnToRoomScene());
        }

        private void EndChart(bool restorePrompt, string returnScene = null)
        {
            SpectatorPlayback.End();
            ResetSpectatorControls();
            ClearResultsOverlay();
            if (_enteringChart) LobbyUI.Instance?.FinishChartTransition(false);
            _enteringChart = false;
            _returnRetryAt = null;
            _gate?.Clear(restorePrompt);
            _gate = null;
            _leaderboard.Clear();
            _lastAccuracy = null;
            _nextAccuracySample = 0f;
            ChartSync.Restore(returnScene);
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
            _pendingResults = null;
            if (_leavingChart) return;
            if (_waitingForResults || _showingResults)
            {
                ReturnResultsOverlayToRoom();
                return;
            }
            if (_gate != null) BeginReturnToRoom();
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
            if (room == null || _gate == null || !IsPlayingChart() || !_gate.OwnsScene(SceneManager.GetActiveScene())) return;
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
            bool returned = false;
            string stage = "等待进谱转场落地";
            try
            {
                // An end can arrive during the inbound wipe, while the OLD level select is still active.
                // Wait only for scene activation (bounded by the original load timeout), never audio.
                SpectatorPlayback.End();
                while (_enteringChart && _gate != null && _gate.Failure == null && !_gate.LoadTimedOut)
                    yield return null;
                // The portal deliberately disables the old select menu while the lobby is open.
                // If the inbound transition never ran, that menu cannot become responsive by itself.
                var origin = SceneManager.GetActiveScene();
                bool reuseLobby = _enteringChart && origin.name == ReturnScene && LobbyUI.Instance?.IsOpen == true;
                if (reuseLobby && WipeVisible(scrLoader.instance)) yield break;
                float deadline;
                if (origin.name != ReturnScene)
                {
                    if (IsPlayingChart()) ResumeOfficialPause();
                    stage = "等待原版加载器和转场";
                    var loader = scrLoader.instance;
                    if (loader == null) yield break;
                    deadline = Time.realtimeSinceStartup + 10f;
                    while (WipeVisible(loader) && Time.realtimeSinceStartup < deadline) yield return null;
                    if (WipeVisible(loader)) yield break;
                    var beforeLoad = SceneManager.GetActiveScene();
                    if (beforeLoad.name != ReturnScene)
                    {
                        stage = "请求原版加载选关场景";
                        if (!TryReturnScene(loader)) yield break;
                        stage = "等待选关场景激活";
                        deadline = Time.realtimeSinceStartup + 10f;
                        // A different destination (e.g. the editor) is a failed attempt, not a
                        // reason to wait ten more seconds for an already completed scene change.
                        while (SceneManager.GetActiveScene() == beforeLoad && Time.realtimeSinceStartup < deadline)
                            yield return null;
                        if (SceneManager.GetActiveScene().name != ReturnScene) yield break;
                    }
                }

                stage = "等待选关 UI 响应";
                deadline = Time.realtimeSinceStartup + 10f;
                Component menu;
                while (!reuseLobby && ((menu = LobbyPortal.CurrentLevelSelect) == null || !(LobbyPortal.Responsive?.GetValue(menu) is true)))
                {
                    if (SceneManager.GetActiveScene().name != ReturnScene) yield break;
                    if (Time.realtimeSinceStartup >= deadline)
                    {
                        Plugin.Log("选关 UI 未就绪；存在=" + (menu != null) + ", responsive=" +
                            (menu == null ? "unknown" : LobbyPortal.Responsive?.GetValue(menu)?.ToString()));
                        yield break;
                    }
                    yield return null;
                }
                stage = "重新打开大厅 UI";
                if (SceneManager.GetActiveScene().name != ReturnScene) yield break;
                var lobby = LobbyUI.Instance;
                if (lobby == null) { Plugin.Log("大厅 UI 已销毁。"); yield break; }
                lobby.OpenBehindWipe();
                lobby.EndTransition();
                returned = true;
            }
            finally
            {
                if (returned)
                {
                    _leavingChart = false;
                    EndChart(false, ReturnScene);
                    Plugin.Log("成功返回联机房间大厅。");
                }
                else
                {
                    _returnRetryAt = Time.realtimeSinceStartup + 2f;
                    Plugin.Log("返回联机大厅未完成，2 秒后重试：" + stage + ", 场景=" + SceneManager.GetActiveScene().name);
                }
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
                loader.LoadSceneWithTransition(WipeDirection.StartsFromLeft, ReturnScene);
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
            if (!IsPlayingChart() || _gate == null || _leavingChart || _rooms.CurrentRoom == null ||
                _waitingForResults || _showingResults) return;
            DrawInChartExitControls();
            if (_leavingChart || _gate == null) return;
            if (_rooms.IsSpectator) DrawSpectatorControls();
            else _gate.DrawButton(_rooms.MarkReady, _rooms.AwaitingReady);
            _leaderboard.Draw();
        }
    }
}
