using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI
    {
        private Button _watchButton;
        private GameObject _watchPage;
        private ScrollRect _watchScroll;
        private RectTransform _watchContent;
        private Text _watchMeta;
        private sealed class WatchRow
        {
            internal GameObject Root, Eye;
            internal RectTransform Fill;
            internal Text Name, Status, Progress, Accuracy;
            internal readonly ProgressMotion Motion = new ProgressMotion();
        }
        private readonly Dictionary<string, WatchRow> _watchRows = new Dictionary<string, WatchRow>();
        private readonly Dictionary<string, float> _watchProgress = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, AccuracySnapshot> _watchAccuracy = new Dictionary<string, AccuracySnapshot>(StringComparer.Ordinal);
        private string _watchRoom;
        private bool _resetWatchRows;
        private bool _watchSubscribed;

        private GameObject _transferGroup, _transferMenu;
        private Button _transferDropdown, _transferSubmit;
        private readonly List<GameObject> _transferMenuItems = new List<GameObject>();
        private string _selectedTransferName, _transferMenuKey;
        private bool _menuOpen;
        private Sprite _eye;
        private Texture2D _eyeTexture;

        private void BuildWatchPage()
        {
            _watchPage = new GameObject("WatchPage", typeof(RectTransform));
            _watchPage.transform.SetParent(_secondaryPage, false);
            Fill(_watchPage.GetComponent<RectTransform>(), 42, 128, 42, 64);
            Surface("WatchCard", _watchPage.transform, CardColor, 0, 0, 1296, 640);
            _watchMeta = Copy("", _watchPage.transform, 28, 18, 1240, 36, 22, Ink, TextAnchor.MiddleLeft, true);
            Copy("实时数据观战 · 不参与判定与排名", _watchPage.transform, 28, 58, 700, 26, 14, Muted);
            Copy("玩家", _watchPage.transform, 44, 94, 240, 28, 15, Muted, TextAnchor.MiddleLeft, true);
            Copy("状态", _watchPage.transform, 296, 94, 180, 28, 15, Muted, TextAnchor.MiddleLeft, true);
            Copy("谱面进度", _watchPage.transform, 488, 94, 360, 28, 15, Muted, TextAnchor.MiddleLeft, true);
            Copy("X 准确率", _watchPage.transform, 900, 94, 240, 28, 15, Muted, TextAnchor.MiddleLeft, true);
            _watchScroll = Scroller("WatchList", _watchPage.GetComponent<RectTransform>(), 24, 132, 1248, 478);
            _watchContent = _watchScroll.content;
            _watchPage.SetActive(false);
            EnsureWatchSubscriptions();
        }

        private void EnsureWatchSubscriptions()
        {
            if (_watchSubscribed) return;
            var service = RoomService.Instance;
            if (service == null) return;
            service.WatchStarted += OnWatchStarted;
            service.ProgressReceived += OnWatchProgress;
            service.AccuracyReceived += OnWatchAccuracy;
            _watchSubscribed = true;
        }

        private void UnsubscribeWatchEvents()
        {
            if (!_watchSubscribed) return;
            var service = RoomService.Instance;
            if (service != null)
            {
                service.WatchStarted -= OnWatchStarted;
                service.ProgressReceived -= OnWatchProgress;
                service.AccuracyReceived -= OnWatchAccuracy;
            }
            _watchSubscribed = false;
        }

        private void OnWatchStarted()
        {
            _watchProgress.Clear();
            _watchAccuracy.Clear();
            _resetWatchRows = true;
        }

        private void OnWatchProgress(string player, float progress)
        {
            _watchProgress[player] = Mathf.Clamp01(progress);
        }

        private void OnWatchAccuracy(string player, AccuracySnapshot sample)
        {
            _watchAccuracy[player] = sample;
        }

        private static string WatchAccuracy(AccuracySnapshot sample)
        {
            if (sample == null) return "--";
            return RDUtils.XAccuracyToString(sample.XAccuracy / 100d);
        }

        private static string WatchProgressText(float progress)
        {
            return Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f) + "%";
        }

        private void RefreshWatchPage(RoomService service, RoomSnapshot room)
        {
            if (_watchPage == null || room == null) return;
            Display(_watchMeta, Preview(room.Name, 36) + "  ·  " + Preview(room.ChartTitle, 44) +
                (string.IsNullOrWhiteSpace(room.ChartArtist) ? "" : "  ·  " + Preview(room.ChartArtist, 32)));
            if (_resetWatchRows || _watchRoom != room.Endpoint)
            {
                _resetWatchRows = false;
                _watchRoom = room.Endpoint;
                foreach (var old in _watchRows.Values) ShowPanel(old.Root, false, retire: true);
                _watchRows.Clear();
            }
            _watchContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(478f, room.Players.Count * 66f));
            float y = 0f;
            foreach (var player in room.Players)
            {
                if (!_watchRows.TryGetValue(player.Name, out var row))
                {
                    var root = Surface("WatchRow", _watchContent, ControlColor, 0, y, 1248, 58).transform;
                    var track = MeterPart("Track", root, 25, FieldColor);
                    Place(track, 460, 25, 360, MeterHeight);
                    row = new WatchRow
                    {
                        Root = root.gameObject,
                        Name = Copy(Preview(player.Name, 34), root, 20, 0, 230, 58, 17, Ink),
                        Status = Copy("", root, 272, 0, 170, 58, 15, Muted),
                        Fill = MeterPart("Fill", track, 0, ActionInk),
                        Progress = Copy("", root, 832, 0, 72, 58, 14, Muted, TextAnchor.MiddleLeft, true),
                        Accuracy = Copy("", root, 908, 0, 220, 58, 18, Accent, TextAnchor.MiddleLeft, true)
                    };
                    row.Fill.gameObject.SetActive(false);
                    _watchRows[player.Name] = row;
                    ShowPanel(row.Root, true, entering: true);
                }
                else MoveRow(row.Root, y);
                if (player.Spectator && row.Eye == null)
                {
                    row.Eye = AddEye(row.Name);
                    ShowPanel(row.Eye, true, entering: true);
                }
                else ShowPanel(row.Eye, player.Spectator);
                string status = player.Spectator ? "观战" : player.Finished ? "已完成" : player.Playing ? "游玩中" : "等待";
                ChangeLabel(row.Status, status, player.Spectator ? Accent : Muted);
                float progress;
                if (!_watchProgress.TryGetValue(player.Name, out progress))
                    progress = player.Finished ? 1f : 0f;
                progress = row.Motion.Sample(Mathf.Clamp01(progress));
                ShowPanel(row.Fill.gameObject, progress > 0f);
                row.Fill.sizeDelta = new Vector2(Mathf.Max(MeterHeight, 360f * progress), MeterHeight);
                Display(row.Progress, WatchProgressText(progress));
                AccuracySnapshot sample;
                _watchAccuracy.TryGetValue(player.Name, out sample);
                Display(row.Accuracy, WatchAccuracy(sample));
                y += 66f;
            }
            if (_watchRows.Count <= room.Players.Count) return;
            foreach (var name in new List<string>(_watchRows.Keys))
            {
                bool present = false;
                foreach (var player in room.Players)
                    if (player.Name == name) { present = true; break; }
                if (present) continue;
                ShowPanel(_watchRows[name].Root, false, retire: true);
                _watchRows.Remove(name);
            }
        }

        private void ToggleSpectator()
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy || service.CurrentRoom == null) return;
            service.SetSpectator(!service.IsSpectator);
            SetStatus(string.IsNullOrEmpty(service.Error) ? "" : service.Error, !string.IsNullOrEmpty(service.Error));
        }

        private void BuildRoomTools()
        {
            _transferGroup = Node("HostTransfer", _createForm.transform).gameObject;
            Place((RectTransform)_transferGroup.transform, 0, 630, 1296, 96);
            Surface("HostTransferCard", _transferGroup.transform, CardColor, 0, 0, 1296, 96);
            Copy("房主转让", _transferGroup.transform, 26, 10, 300, 28, 15, Accent, TextAnchor.MiddleLeft, true);
            _transferDropdown = ClickSurface("TransferDropdown", _transferGroup.transform, 140, 42, 520, 42, ToggleTransferMenu);
            _transferDropdown.transition = Selectable.Transition.None;
            var dropdownText = Copy("请选择房间成员", _transferDropdown.transform, 0, 0, 0, 0, 16, Ink, TextAnchor.MiddleLeft);
            Fill(dropdownText.rectTransform, 14, 0, 14, 0);
            _transferSubmit = Click("转让房主", _transferGroup.transform, 682, 42, 170, 42, ConfirmHostTransfer, true);
            Copy("选择成员后立即转让，所有成员将自动重连。", _transferGroup.transform, 880, 42, 390, 42, 13, Muted);
            _transferMenu = Node("TransferMenu", _createForm.transform).gameObject;
            _transferMenu.SetActive(false);
            _transferGroup.SetActive(false);
        }

        private void ResetTransferMenu(bool editing)
        {
            if (_transferGroup == null) return;
            _selectedTransferName = null;
            _transferMenuKey = null;
            ShowTransferMenu(false);
            ShowPanel(_transferGroup, editing);
            if (_transferDropdown != null)
                Display(_transferDropdown.GetComponentInChildren<Text>(true), "请选择房间成员");
        }

        private void ToggleTransferMenu()
        {
            if (_menuOpen) { ShowTransferMenu(false); return; }
            if (_page != Page.Settings || RoomService.Instance?.CurrentRoom?.IsHost != true) return;
            ShowTransferMenu(true);
        }

        private void ShowTransferMenu(bool show)
        {
            _menuOpen = show;
            if (_transferMenu == null) return;
            if (show) RebuildTransferMenu();
            ShowPanel(_transferMenu, show);
        }

        private void RebuildTransferMenu()
        {
            var service = RoomService.Instance;
            var room = service == null ? null : service.CurrentRoom;
            if (room == null || _transferMenu == null) return;
            string key = "";
            var candidates = new List<RoomPlayer>();
            foreach (var player in room.Players)
            {
                if (player.Name == service.LocalPlayerName) continue;
                candidates.Add(player);
                key += player.Name.Length + ":" + player.Name + (player.IsHost ? "H" : player.Spectator ? "S" : "P");
            }
            if (_selectedTransferName != null)
            {
                bool found = false;
                foreach (var player in candidates)
                    if (player.Name == _selectedTransferName) { found = true; break; }
                if (!found) _selectedTransferName = null;
            }
            if (_menuOpen && _transferMenuKey == key && _transferMenuItems.Count != 0) return;
            _transferMenuKey = key;
            var oldScroll = _transferMenu.GetComponentInChildren<ScrollRect>(true);
            float offset = oldScroll == null ? 0f : oldScroll.content.anchoredPosition.y;
            ClearRows(_transferMenuItems);
            float height = Mathf.Min(236f, Mathf.Max(46f, candidates.Count * 38f + 8f));
            Place((RectTransform)_transferMenu.transform, 140, 672f - height, 520, height);
            var background = Surface("TransferMenuBg", _transferMenu.transform, ControlColor, 0, 0, 520, height);
            _transferMenuItems.Add(background.gameObject);
            ShowPanel(background.gameObject, true, entering: true);
            if (candidates.Count == 0)
            {
                var empty = Copy("暂无其他成员", _transferMenu.transform, 16, 10, 488, 26, 14, Muted);
                _transferMenuItems.Add(empty.gameObject);
                ShowPanel(empty.gameObject, true, entering: true);
                return;
            }
            var scroll = Scroller("TransferOptions", (RectTransform)_transferMenu.transform, 4, 4, 512, height - 8f);
            _transferMenuItems.Add(scroll.gameObject);
            ShowPanel(scroll.gameObject, true, entering: true);
            var content = scroll.content;
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(height - 8f, candidates.Count * 38f));
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(offset, 0f, content.sizeDelta.y - height + 8f));
            float y = 0f;
            foreach (var player in candidates)
            {
                var playerName = player.Name;
                var row = ClickSurface("TransferOption", content, 0, y, 512, 36, () =>
                {
                    _selectedTransferName = playerName;
                    if (_transferDropdown != null)
                        Display(_transferDropdown.GetComponentInChildren<Text>(true), Preview(playerName, 28));
                    ShowTransferMenu(false);
                    RefreshRoomTools(RoomService.Instance, RoomService.Instance?.CurrentRoom);
                });
                var label = Copy(Preview(playerName, 32) +
                    (player.IsHost ? "  ·  房主" : player.Spectator ? "  ·  观战" : ""),
                    row.transform, 14, 0, 480, 36, 15, Ink, TextAnchor.MiddleLeft);
                Fill(label.rectTransform, 14, 0, 14, 0);
                y += 38f;
            }
        }

        private void ConfirmHostTransfer()
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy || service.CurrentRoom == null || !service.CurrentRoom.IsHost) return;
            if (string.IsNullOrEmpty(_selectedTransferName))
            {
                SetStatus("请先选择新的房主。", true);
                return;
            }
            string target = _selectedTransferName;
            if (!service.TransferHost(target))
            {
                SetStatus(string.IsNullOrEmpty(service.Error) ? "无法转让房主。" : service.Error, true);
                return;
            }
            ShowTransferMenu(false);
            SetStatus("");
        }

        private void RefreshRoomTools(RoomService service, RoomSnapshot room)
        {
            if (_transferGroup == null) return;
            bool editing = (_page == Page.Settings || _targetPage == Page.Settings) && room != null && room.IsHost;
            ShowPanel(_transferGroup, editing);
            if (!editing) { if (_menuOpen) ShowTransferMenu(false); return; }
            int candidates = 0;
            foreach (var player in room.Players)
                if (player.Name != service.LocalPlayerName) candidates++;
            bool canTransfer = !service.Busy && !room.RoundOccupied;
            if (_selectedTransferName != null)
            {
                bool found = false;
                foreach (var player in room.Players)
                    if (player.Name == _selectedTransferName && player.Name != service.LocalPlayerName)
                    { found = true; break; }
                if (!found) _selectedTransferName = null;
            }
            if (_transferDropdown != null) _transferDropdown.interactable = canTransfer && candidates > 0;
            if (_transferSubmit != null) _transferSubmit.interactable = canTransfer && _selectedTransferName != null;
            if (_menuOpen) RebuildTransferMenu();
        }

        private GameObject AddEye(Text nickname)
        {
            if (nickname == null) return null;
            if (_eye == null) BuildEyeSprite();
            if (_eye == null) return null;
            var parent = nickname.transform.parent;
            var rect = Node("SpectatorEye", parent);
            float width = Mathf.Clamp(nickname.preferredWidth, 18f, 420f);
            Place(rect, 18f + width + 10f, 16f, 26f, 26f);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = _eye;
            image.color = Accent;
            image.raycastTarget = false;
            image.preserveAspect = true;
            return rect.gameObject;
        }

        private void BuildEyeSprite()
        {
            const int size = 32;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size * 2f - 1f;
                float ny = (y + 0.5f) / size * 2f - 1f;
                float curve = 0.36f * (1f - nx * nx);
                float eye = Mathf.Abs(Mathf.Abs(ny) - curve);
                float pupil = Mathf.Sqrt(nx * nx + ny * ny);
                float alpha = Mathf.Clamp01((0.12f - eye) * 10f) +
                              Mathf.Clamp01((0.25f - pupil) * 8f);
                alpha = Mathf.Clamp01(alpha) * (Mathf.Abs(nx) < 0.96f ? 1f : 0f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
            _eyeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _eyeTexture.SetPixels32(pixels);
            _eyeTexture.Apply();
            _eye = Sprite.Create(_eyeTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
