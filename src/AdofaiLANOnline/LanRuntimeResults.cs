using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed partial class LanRuntime
    {
        // Confirmed rules: a finish is only a real clear; everyone else keeps waiting, and a host
        // "end game" discards the round for all participants.
        private const float ResultCountdownSeconds = 5f;

        private bool _waitingForResults, _showingResults, _returningFromResults, _lobbyReady, _finishLogged;
        private float _countdownEndsAt;
        private Text _countdownText;
        private IReadOnlyList<RoundResult> _pendingResults;

        internal bool ReplacingFinishedChart => _enteringChart || _returningFromResults;

        private void CheckFinish()
        {
            if (_waitingForResults || _rooms.IsSpectator || !_rooms.InRound || _gate?.Started != true || !ReadyGate.IsLanSceneActive) return;
            var controller = scrController.instance;
            if (controller == null || controller.currentState != States.Won) return;

            // Temporary diagnostic for the "last tile is skipped" report: compare the tile the
            // win was raised from with the loaded floor count. Log once per round, because a
            // failed submit would otherwise re-enter this branch every frame.
            if (!_finishLogged)
            {
                _finishLogged = true;
                var floors = ADOBase.lm?.listFloors;
                Plugin.Log("完赛诊断: currFloor=" + (controller.currFloor == null ? "null" : controller.currFloor.seqID.ToString()) +
                    ", floors=" + (floors == null ? "null" : floors.Count.ToString()) +
                    ", seqID=" + controller.currentSeqID + ", noFail=" + GCS.useNoFail);
            }

            bool sampled = AccuracySampler.TryRead(out var sample, out int xPerfect);
            if (!_rooms.ReportFinish(sampled ? sample : null, sampled ? (int?)xPerfect : null)) return;
            _waitingForResults = true;
            _leaderboard.CancelDrag();
            BeginResultCountdown();
            Plugin.Log("本机完赛，准备进入结算。");
        }

        private void BeginResultCountdown()
        {
            _countdownEndsAt = Time.unscaledTime + ResultCountdownSeconds;
            EnsureCountdownText();
            if (_countdownText != null) _countdownText.gameObject.SetActive(true);
        }

        private void TickResultCountdown()
        {
            if (!_waitingForResults) return;
            float remaining = _countdownEndsAt - Time.unscaledTime;
            if (remaining > 0f)
            {
                if (_countdownText != null)
                    _countdownText.text = Mathf.CeilToInt(remaining) + " 秒后进入结算";
                return;
            }
            // Countdown finished: hand the chart exit back to the stock loader so the finished
            // scene is unloaded properly (this also stops any music that outlasted the chart).
            _waitingForResults = false;
            HideCountdownText();
            StopChartAudio();
            BeginReturnToRoom();
        }

        private void EnsureCountdownText()
        {
            if (_countdownText != null)
            {
                _countdownText.gameObject.SetActive(true);
                return;
            }
            var ui = scrUIController.instance;
            var canvas = ui == null ? null : ui.canvas;
            var source = ui == null ? null : ui.txtCongrats;
            if (canvas == null || source == null) return;

            var host = new GameObject("AdofaiLANOnline_ResultCountdown", typeof(RectTransform));
            host.transform.SetParent(canvas.transform, false);
            var rect = (RectTransform)host.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, Mathf.Max(120f, Screen.height * 0.16f));
            rect.sizeDelta = new Vector2(1200f, 90f);

            _countdownText = host.AddComponent<Text>();
            _countdownText.font = source.font;
            _countdownText.fontSize = Mathf.RoundToInt(Mathf.Clamp(Screen.height / 1080f, 0.75f, 2f) * 44f);
            _countdownText.color = Color.white;
            _countdownText.alignment = TextAnchor.MiddleCenter;
            _countdownText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _countdownText.verticalOverflow = VerticalWrapMode.Overflow;
            _countdownText.raycastTarget = false;
            _countdownText.text = Mathf.CeilToInt(ResultCountdownSeconds) + " 秒后进入结算";
        }

        private void HideCountdownText()
        {
            if (_countdownText != null) _countdownText.gameObject.SetActive(false);
        }

        private void StopChartAudio()
        {
            try
            {
                var conductor = ADOBase.conductor;
                var song = conductor == null ? null : conductor.song;
                if (song != null && song.isPlaying) song.Stop();
            }
            catch (System.Exception e) { Plugin.Log("停止谱面音乐失败: " + e.Message); }
        }

        /// <summary>Called after the stock loader finished leaving the chart and the lobby is open again.</summary>
        private void OnReturnedToLobby(bool returned)
        {
            _lobbyReady = returned;
            if (!returned) return;
            if (_pendingResults != null) ShowResults(_pendingResults);
            else if (_rooms.InRound) LobbyUI.Instance?.ShowWaitingForResults();
        }

        private void OpenRoundResults(IReadOnlyList<RoundResult> results)
        {
            // Keep the settlement even if it lands while the countdown or the chart exit is running.
            _pendingResults = results;
            if (_rooms.IsSpectator && _gate != null)
            {
                // Spectators now own a real game scene too. Never place a lobby over live chart audio.
                if (!_waitingForResults && !_leavingChart)
                {
                    _waitingForResults = true;
                    BeginResultCountdown();
                }
                return;
            }
            if (!_lobbyReady) return;
            ShowResults(results);
        }

        private void ShowResults(IReadOnlyList<RoundResult> results)
        {
            if (_showingResults) return;
            _waitingForResults = false;
            _showingResults = true;
            HideCountdownText();
            LobbyUI.Instance?.OpenResults(results, ReturnFromResults);
            Plugin.Log("已打开本局结算。");
        }

        private void ReturnFromResults()
        {
            if (!_showingResults || _returningFromResults) return;
            _returningFromResults = true;
            bool left = _rooms.ReturnLocalResultsToRoom();
            _returningFromResults = false;
            if (!left)
            {
                Plugin.Log("返回房间失败，结算页保持打开。");
                return;
            }
            _showingResults = false;
            _pendingResults = null;
            LobbyUI.Instance?.ShowRoomAfterResults();
        }

        /// <summary>Fail-safe exit when the room disappears while a result or waiting page is open.</summary>
        private void ReturnResultsOverlayToRoom()
        {
            _waitingForResults = false;
            _showingResults = false;
            _returningFromResults = false;
            HideCountdownText();
            if (_lobbyReady || _leavingChart)
            {
                LobbyUI.Instance?.ShowRoomAfterResults();
                return;
            }
            StopChartAudio();
            BeginReturnToRoom();
        }

        /// <summary>The waiting page's only exit: drop the room and fall back to the lobby main page.</summary>
        internal void LeaveRoomFromWaiting()
        {
            if (!_waitingForResults || _showingResults) return;
            _rooms.Leave();
            _pendingResults = null;
            ReturnResultsOverlayToRoom();
        }

        private void ClearResultsOverlay()
        {
            if (_showingResults) LobbyUI.Instance?.ShowRoomAfterResults();
            HideCountdownText();
            _waitingForResults = _showingResults = _returningFromResults = false;
            _lobbyReady = _finishLogged = false;
        }
    }
}
