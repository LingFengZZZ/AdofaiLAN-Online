using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI
    {
        private static readonly string[] ResultJudgments = { "过早", "很早", "偏早完美", "完美", "偏晚完美", "很晚", "过晚" };
        private static readonly Color[] ResultColors = {
            new Color(0.62f, 0.55f, 1f), new Color(1f, 0.42f, 0.52f), new Color(0.74f, 0.92f, 0.44f),
            new Color(0.30f, 0.94f, 0.72f), new Color(0.74f, 0.92f, 0.44f), new Color(1f, 0.42f, 0.52f), new Color(0.62f, 0.55f, 1f)
        };
        private GameObject _resultsOverlay, _resultsBody, _waitingBody;
        private RectTransform _resultsPanel, _resultsContent;
        private ScrollRect _resultsScroll;
        private Text _resultsEmpty;
        private Button _resultsReturn, _resultsLeave;
        private Action _returnToRoom;
        private bool _resultsVisible, _resultsWaiting, _resultsReturning;

        internal void OpenResults(IReadOnlyList<RoundResult> results, Action returnToRoom)
        {
            ShowResultsOverlay(false);
            _returnToRoom = returnToRoom;
            Display(_resultsEmpty, results.Count == 0 ? "暂无完赛数据" : "");
            ClearRows(_resultsRows);

            const float rowHeight = 62f;
            int rank = 0;
            _resultsContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(490f, results.Count * rowHeight));
            for (int i = 0; i < results.Count; i++)
            {
                var result = results[i];
                if (i == 0 || result.Sample?.XAccuracy != results[i - 1].Sample?.XAccuracy || result.XPerfect != results[i - 1].XPerfect)
                    rank = i + 1;
                var row = Surface("ResultRow", _resultsContent, i % 2 == 0 ? CardColor : ControlColor, 0, i * rowHeight, 1084, rowHeight - 5f);
                _resultsRows.Add(row.gameObject);
                ShowPanel(row.gameObject, true, entering: true);
                string accuracy = result.Sample == null ? "--" : RDUtils.XAccuracyToString(result.Sample.XAccuracy / 100d);
                ResultCell(row.transform, result.Sample == null ? "--" : rank.ToString(), 8, 50, Ink);
                Copy(Preview(result.Name, 32), row.transform, 62, 0, 194, 58, 18, Ink);
                ResultCell(row.transform, accuracy, 260, 120, Accent);
                ResultCell(row.transform, CountText(result.XPerfect), 382, 98, Ink);
                for (int j = 0; j < ResultJudgments.Length; j++)
                    ResultCell(row.transform, CountText(result.Sample?.Counts[j]), 480 + 85 * j, 85, ResultColors[j]);
            }
        }

        private readonly List<GameObject> _resultsRows = new List<GameObject>();

        private static string CountText(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "--";

        private void ResultCell(Transform parent, string value, float x, float width, Color color) =>
            Copy(value, parent, x, 0, width, 54, 17, color, TextAnchor.MiddleCenter, true);

        internal void ShowRoomAfterResults()
        {
            _resultsVisible = _resultsWaiting = _resultsReturning = false;
            _returnToRoom = null;
            if (_resultsOverlay != null) ShowPanel(_resultsOverlay, false);
            if (_resultsLeave != null) _resultsLeave.interactable = true;
            if (_resultsReturn != null) _resultsReturn.interactable = true;
            if (_root == null) return;
            var target = RoomService.Instance.CurrentRoom != null ? Page.Room : Page.Main;
            SetOverlayLayout(target != Page.Main, _root.activeSelf);
            if (!_pageHost.gameObject.activeSelf || !_root.activeSelf) SetPageImmediate(target);
            else if (_page != target) Navigate(target);
            ShowPanel(_root, true);
            ShowPanel(_pageHost.gameObject, true);
            _lobbyInput.interactable = true;
            RefreshLobby();
        }

        internal void ShowWaitingForResults()
        {
            ShowResultsOverlay(true);
            _returnToRoom = null;
            ClearRows(_resultsRows);
        }

        private void ShowResultsOverlay(bool waiting)
        {
            EnsureResultsOverlay();
            // OpenBehindWipe can activate the lobby at zero opacity in this same frame.
            bool lobbyVisible = _root.activeInHierarchy && _lobbyInput.alpha > 0f;
            if (!_resultsVisible) SetOverlayLayout(true, lobbyVisible);
            _resultsWaiting = waiting;
            _resultsVisible = true;
            _resultsReturning = false;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            ChartSelection.SetDropEnabled(false);
            // A hidden lobby must not briefly reveal its stale page under the incoming overlay.
            if (lobbyVisible) ShowPanel(_pageHost.gameObject, false);
            else
            {
                _panelMotions.Remove(_pageHost.gameObject);
                _pageHost.gameObject.SetActive(false);
            }
            // Cross-fade only a visible body. A cached prior round must stay hidden on re-entry.
            if (!lobbyVisible || !_resultsOverlay.activeSelf)
            {
                var outgoing = waiting ? _resultsBody : _waitingBody;
                _panelMotions.Remove(outgoing);
                outgoing.SetActive(false);
                // Consecutive direct settlements reuse the same body; discard its hidden rows
                // before the overlay fades in, rather than fading last round's ranks back in.
                foreach (var row in _resultsRows)
                {
                    _panelMotions.Remove(row);
                    row.SetActive(false);
                    Destroy(row);
                }
                _resultsRows.Clear();
            }
            ShowPanel(_resultsOverlay, true);
            ShowPanel(_resultsBody, !waiting);
            ShowPanel(_waitingBody, waiting);
            _resultsReturn.interactable = !waiting;
            _resultsLeave.interactable = waiting;
            ShowPanel(_root, true);
            _lobbyInput.interactable = true;
            _resultsLayoutSize = Vector2.zero;
            LayoutResults();
        }

        private Vector2 _resultsLayoutSize;

        private void LayoutResults()
        {
            var size = ((RectTransform)_root.transform).rect.size;
            if (size.x < 1f || size.y < 1f || (!_shellMoving && size == _resultsLayoutSize)) return;
            _resultsLayoutSize = size;
            LayoutShell(1f);
            _resultsPanel.localScale = _shell.localScale;
        }

        private void RequestLeaveWaiting()
        {
            if (!_resultsVisible || !_resultsWaiting || _resultsReturning) return;
            _resultsReturning = true;
            _resultsLeave.interactable = false;
            try { LanRuntime.Instance?.LeaveRoomFromWaiting(); }
            finally
            {
                _resultsReturning = false;
                if (_resultsLeave != null) _resultsLeave.interactable = true;
            }
        }

        private void RequestResultsReturn()
        {
            if (!_resultsVisible || _resultsWaiting || _resultsReturning || _returnToRoom == null) return;
            _resultsReturning = true;
            _resultsReturn.interactable = false;
            try { _returnToRoom(); }
            finally
            {
                _resultsReturning = false;
                if (_resultsVisible && !_resultsWaiting) _resultsReturn.interactable = true;
            }
        }

        private void EnsureResultsOverlay()
        {
            if (_resultsOverlay != null) return;
            if (!_built) Build();
            var shade = Surface("RoundResultsShade", _root.transform, ScrimColor, 0, 0, PageWidth, PageHeight);
            Fill(shade.rectTransform);
            shade.raycastTarget = true;
            _resultsOverlay = shade.gameObject;
            _resultsPanel = Surface("RoundResultsPanel", shade.transform, ShellColor, 0, 0, 1220, 790).rectTransform;
            _resultsPanel.anchorMin = _resultsPanel.anchorMax = _resultsPanel.pivot = new Vector2(0.5f, 0.5f);
            _resultsPanel.anchoredPosition = Vector2.zero;
            Copy("RESULTS", _resultsPanel, 48, 24, 1124, 22, 12, Accent, TextAnchor.MiddleCenter, true);
            var waiting = Node("WaitingBody", _resultsPanel);
            Fill(waiting);
            _waitingBody = waiting.gameObject;
            Copy("等待其他玩家完成本局", waiting, 48, 45, 1124, 48, 27, Ink, TextAnchor.MiddleCenter, true);
            Copy("你的成绩已提交。全员完成后显示本局结算；若有人无法继续，可由房主结束本局。", waiting, 100, 350, 1020, 52, 18, Muted, TextAnchor.MiddleCenter);
            _resultsLeave = Click("离开房间", waiting, 820, 704, 332, 56, RequestLeaveWaiting);
            var results = Node("ResultsBody", _resultsPanel);
            Fill(results);
            _resultsBody = results.gameObject;
            Copy("本局结算", results, 48, 45, 1124, 48, 27, Ink, TextAnchor.MiddleCenter, true);
            var headers = Node("Headers", results);
            Place(headers, 68, 83, 1084, 54);
            ResultCell(headers, "排名", 8, 50, Muted);
            Copy("玩家", headers, 62, 0, 194, 54, 17, Muted);
            ResultCell(headers, "X 准确率", 260, 120, Muted);
            ResultCell(headers, "X 完美", 382, 98, Muted);
            for (int i = 0; i < ResultJudgments.Length; i++)
                ResultCell(headers, ResultJudgments[i], 480 + 85 * i, 85, ResultColors[i]);
            _resultsScroll = Scroller("RoundResultsList", results, 68, 150, 1084, 496);
            _resultsContent = _resultsScroll.content;
            _resultsEmpty = Copy("", results, 100, 350, 1020, 52, 18, Muted, TextAnchor.MiddleCenter);
            _resultsReturn = Click("返回房间", results, 820, 704, 332, 56, RequestResultsReturn, true);
            _waitingBody.SetActive(false);
            _resultsBody.SetActive(false);
            _resultsOverlay.SetActive(false);
        }
    }
}
