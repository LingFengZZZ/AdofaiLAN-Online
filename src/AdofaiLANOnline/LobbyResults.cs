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
            new Color(0.82f, 0.51f, 1f), new Color(1f, 0.39f, 0.45f), new Color(0.82f, 0.97f, 0.36f),
            new Color(0.40f, 1f, 0.54f), new Color(0.82f, 0.97f, 0.36f), new Color(1f, 0.39f, 0.45f), new Color(0.82f, 0.51f, 1f)
        };
        private GameObject _resultsOverlay, _resultsHeaders;
        private RectTransform _resultsPanel, _resultsContent;
        private ScrollRect _resultsScroll;
        private Text _resultsTitle, _resultsEmpty;
        private Button _resultsReturn, _resultsLeave;
        private Action _returnToRoom;
        private bool _resultsVisible, _resultsWaiting, _resultsReturning;

        internal void OpenResults(IReadOnlyList<RoundResult> results, Action returnToRoom)
        {
            ShowResultsOverlay(false);
            _returnToRoom = returnToRoom;
            Display(_resultsTitle, "本局结算");
            Display(_resultsEmpty, results.Count == 0 ? "暂无完赛数据" : "");
            ClearRows(_resultsRows);

            const float rowHeight = 58f;
            int rank = 0;
            _resultsContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(490f, results.Count * rowHeight));
            for (int i = 0; i < results.Count; i++)
            {
                var result = results[i];
                if (i == 0 || result.Sample?.XAccuracy != results[i - 1].Sample?.XAccuracy || result.XPerfect != results[i - 1].XPerfect)
                    rank = i + 1;
                var row = Surface("ResultRow", _resultsContent, i % 2 == 0 ? CardColor : ControlColor, 0, i * rowHeight, 1084, rowHeight - 4f);
                _resultsRows.Add(row.gameObject);
                string accuracy = result.Sample == null ? "--" : RDUtils.XAccuracyToString(result.Sample.XAccuracy / 100d);
                ResultCell(row.transform, result.Sample == null ? "--" : rank.ToString(), 8, 50, Ink);
                Copy(Preview(result.Name, 32), row.transform, 62, 0, 194, 54, 19, Ink);
                ResultCell(row.transform, accuracy, 260, 120, Accent);
                ResultCell(row.transform, CountText(result.XPerfect), 382, 98, Ink);
                for (int j = 0; j < ResultJudgments.Length; j++)
                    ResultCell(row.transform, CountText(result.Sample?.Counts[j]), 480 + 85 * j, 85, ResultColors[j]);
            }
            _resultsScroll.verticalNormalizedPosition = 1f;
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
            _pageHost.gameObject.SetActive(true);
            _root.SetActive(true);
            _lobbyInput.interactable = true;
            SetPageImmediate(RoomService.Instance.CurrentRoom != null ? Page.Room : Page.Main);
        }

        internal void ShowWaitingForResults()
        {
            ShowResultsOverlay(true);
            _returnToRoom = null;
            Display(_resultsTitle, "等待其他玩家完成本局");
            Display(_resultsEmpty, "你的成绩已提交。全员完成后显示本局结算；若有人无法继续，可由房主结束本局。");
            ClearRows(_resultsRows);
        }

        private void ShowResultsOverlay(bool waiting)
        {
            EnsureResultsOverlay();
            _resultsWaiting = waiting;
            _resultsVisible = true;
            _resultsReturning = false;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            // The settings overlay lives under _pageHost too; never let it resurface with the result page.
            if (_settingsPanel != null) ShowPanel(_settingsPanel, false);
            _pageHost.gameObject.SetActive(false);
            ShowPanel(_resultsOverlay, true);
            _resultsHeaders.SetActive(!waiting);
            _resultsScroll.gameObject.SetActive(!waiting);
            _resultsReturn.gameObject.SetActive(!waiting);
            _resultsReturn.interactable = !waiting;
            _resultsLeave.gameObject.SetActive(waiting);
            _root.SetActive(true);
            _lobbyInput.interactable = true;
            LayoutResults();
        }

        private Vector2 _resultsLayoutSize;

        private void LayoutResults()
        {
            var size = ((RectTransform)_root.transform).rect.size;
            if (size.x < 1f || size.y < 1f || size == _resultsLayoutSize) return;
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
            _resultsPanel = Surface("RoundResultsPanel", shade.transform, ShellColor, 0, 0, 1220, 770).rectTransform;
            _resultsPanel.anchorMin = _resultsPanel.anchorMax = _resultsPanel.pivot = new Vector2(0.5f, 0.5f);
            _resultsPanel.anchoredPosition = Vector2.zero;
            _resultsTitle = Copy("", _resultsPanel, 48, 25, 1124, 48, 28, Ink, TextAnchor.MiddleCenter, true);
            var headers = Node("Headers", _resultsPanel);
            _resultsHeaders = headers.gameObject;
            Place(headers, 68, 83, 1084, 54);
            ResultCell(headers, "排名", 8, 50, Muted);
            Copy("玩家", headers, 62, 0, 194, 54, 17, Muted);
            ResultCell(headers, "X 准确率", 260, 120, Muted);
            ResultCell(headers, "X 完美", 382, 98, Muted);
            for (int i = 0; i < ResultJudgments.Length; i++)
                ResultCell(headers, ResultJudgments[i], 480 + 85 * i, 85, ResultColors[i]);
            _resultsScroll = Scroller("RoundResultsList", _resultsPanel, 68, 145, 1084, 490);
            _resultsContent = _resultsScroll.content;
            _resultsEmpty = Copy("", _resultsPanel, 100, 340, 1020, 52, 18, Muted, TextAnchor.MiddleCenter);
            _resultsReturn = Click("返回房间", _resultsPanel, 820, 690, 332, 56, RequestResultsReturn, true);
            _resultsLeave = Click("离开房间", _resultsPanel, 820, 690, 332, 56, RequestLeaveWaiting);
            _resultsLeave.gameObject.SetActive(false);
            _resultsOverlay.SetActive(false);
        }
    }
}
