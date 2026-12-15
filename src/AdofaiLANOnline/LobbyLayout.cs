using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Color = UnityEngine.Color;
using Image = UnityEngine.UI.Image;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI
    {
        private enum Operation { None, Add, Create, Join, UpdateRoom }
        private Operation _operation;
        private RectTransform _layout;
        private CanvasGroup _mainMotion, _secondaryMotion;
        private Button _startButton;
        private readonly List<DownloadMeter> _downloadMeters = new List<DownloadMeter>();
        private Text _secondaryStatus, _passwordStatus;
        private string _localStatus = "", _roomListKey, _playerListKey;
        private bool _statusIsError;
        private bool _betweenForms;

        private const float PanelDuration = UiMotion.Duration;
        private sealed class PanelMotion
        {
            internal CanvasGroup Group;
            internal RectTransform Rect;
            internal Vector2 BasePosition;
            internal bool Visible;
            internal float Start;
            internal float From;
        }
        private readonly Dictionary<GameObject, PanelMotion> _panelMotions = new Dictionary<GameObject, PanelMotion>();

        /// <summary>统一的面板显隐动效：非线性缩放 + 淡入淡出，打开时置顶。</summary>
        private void ShowPanel(GameObject panel, bool show)
        {
            if (panel == null) return;
            var group = panel.GetComponent<CanvasGroup>();
            if (group == null) group = panel.AddComponent<CanvasGroup>();
            if (!_panelMotions.TryGetValue(panel, out var motion))
                _panelMotions[panel] = motion = new PanelMotion
                {
                    Rect = (RectTransform)panel.transform,
                    BasePosition = ((RectTransform)panel.transform).anchoredPosition,
                    Visible = panel.activeSelf
                };
            // 目标状态未变时不要重启动画：淡出过程中 activeSelf 仍为 true，
            // 每帧调用会把 Start 顶回当前时间，面板永远停在淡出起点。
            if (motion.Visible == show) return;
            motion.Group = group;
            motion.From = show && !panel.activeSelf ? 0f : group.alpha;
            motion.Visible = show;
            motion.Start = Time.unscaledTime;
            if (show) motion.Rect.anchoredPosition = motion.BasePosition + Vector2.up * 42f;
            if (!show) return;
            panel.SetActive(true);
            panel.transform.SetAsLastSibling();
        }

        private void TickPanelMotion()
        {
            foreach (var pair in _panelMotions)
            {
                var motion = pair.Value;
                if (motion.Group == null) continue;
                float elapsed = Mathf.Clamp01((Time.unscaledTime - motion.Start) / PanelDuration);
                float target = motion.Visible ? 1f : 0f;
                float value = Mathf.Lerp(motion.From, target, UiMotion.Ease(elapsed));
                motion.Group.alpha = value;
                motion.Rect.anchoredPosition = motion.BasePosition + Vector2.up * (42f * (1f - value));
                if (elapsed >= 1f)
                {
                    motion.Rect.anchoredPosition = motion.BasePosition;
                    if (!motion.Visible) pair.Key.SetActive(false);
                }
            }
        }

        private void Navigate(Page next)
        {
            if (_animating || next == _page || _transitioning) return;
            if (_menuOpen) ShowTransferMenu(false);
            _targetPage = next;
            _motionStart = Time.unscaledTime;
            _animating = true;
            _betweenForms = _page != Page.Main && next != Page.Main;
            if (_betweenForms)
            {
                Form(next).SetActive(true);
                Form(next).transform.SetAsLastSibling();
            }
            else if (next != Page.Main)
            {
                PrepareSecondary(next);
                _secondaryPage.SetAsLastSibling();
            }
            else
            {
                _mainPage.SetAsLastSibling();
            }
            _mainPage.gameObject.SetActive(!_betweenForms);
            _secondaryPage.gameObject.SetActive(true);
            _mainMotion.interactable = _mainMotion.blocksRaycasts = false;
            _secondaryMotion.interactable = _secondaryMotion.blocksRaycasts = false;
            ChartSelection.SetDropEnabled(false);
            AnimatePage();
        }

        private GameObject Form(Page page)
        {
            if (page == Page.Create || page == Page.Settings) return _createForm;
            if (page == Page.Add) return _addForm;
            if (page == Page.Watch) return _watchPage;
            return _roomView;
        }

        private void PrepareSecondary(Page page)
        {
            _createForm.SetActive(page == Page.Create || page == Page.Settings);
            _addForm.SetActive(page == Page.Add);
            _roomView.SetActive(page == Page.Room);
            _watchPage.SetActive(page == Page.Watch);
            _backButton.gameObject.SetActive(page != Page.Watch);
            Display(_backButton.GetComponentInChildren<Text>(true), page == Page.Settings ? "‹  返回房间" : "‹  返回大厅");
            Display(_formHint, page == Page.Watch ? "实时观战" : page == Page.Settings ? "高级设置" : page == Page.Create ? "创建房间" : page == Page.Add ? "添加房间" : "房间详情");
        }

        private void SetPageImmediate(Page page)
        {
            if (_page == Page.Settings && page != Page.Settings) _createPassword.text = "";
            _page = _targetPage = page;
            _animating = false;
            _betweenForms = false;
            ResetFormMotion(_createForm);
            ResetFormMotion(_addForm);
            ResetFormMotion(_roomView);
            ResetFormMotion(_watchPage);
            _mainPage.gameObject.SetActive(page == Page.Main);
            _secondaryPage.gameObject.SetActive(page != Page.Main);
            if (page != Page.Main) PrepareSecondary(page);
            _mainMotion.alpha = _secondaryMotion.alpha = 1f;
            _mainMotion.interactable = _mainMotion.blocksRaycasts = page == Page.Main;
            _secondaryMotion.interactable = _secondaryMotion.blocksRaycasts = page != Page.Main;
            _mainPage.anchoredPosition = _secondaryPage.anchoredPosition = Vector2.zero;
            _mainPage.localScale = _secondaryPage.localScale = Vector3.one;
            LayoutShell(page == Page.Main ? 0f : 1f);
        }

        private void AnimatePage()
        {
            float elapsed = Mathf.Clamp01((Time.unscaledTime - _motionStart) / MotionDuration);
            float blend = UiMotion.Ease(elapsed);
            if (_betweenForms)
            {
                SetFormMotion(Form(_page), -72f * blend, 1f - 0.04f * blend, 1f - blend);
                SetFormMotion(Form(_targetPage), 72f * (1f - blend), 0.96f + 0.04f * blend, blend);
                if (elapsed >= 1f) SetPageImmediate(_targetPage);
                return;
            }
            float secondary = _targetPage == Page.Main ? 1f - blend : blend;
            bool returningToMain = _targetPage == Page.Main;
            SetPageMotion(_mainPage, returningToMain ? 72f * secondary : -72f * secondary,
                returningToMain ? 0.96f + 0.04f * (1f - secondary) : 1f - 0.04f * secondary, 1f - secondary);
            SetPageMotion(_secondaryPage, returningToMain ? -72f * (1f - secondary) : 72f * (1f - secondary),
                returningToMain ? 0.96f + 0.04f * secondary : 0.96f + 0.04f * secondary, secondary);
            _mainMotion.alpha = 1f - secondary;
            _secondaryMotion.alpha = secondary;
            LayoutShell(secondary);
            if (elapsed >= 1f) SetPageImmediate(_targetPage);
        }

        private static void ResetFormMotion(GameObject form) => SetFormMotion(form, 0f, 1f, 1f);

        private static void SetPageMotion(RectTransform page, float y, float scale, float alpha)
        {
            page.anchoredPosition = new Vector2(0f, y);
            page.localScale = Vector3.one * scale;
        }

        private static void SetFormMotion(GameObject form, float y, float scale, float alpha)
        {
            var rect = (RectTransform)form.transform;
            Fill(rect, 42f, 136f, 42f, 72f);
            rect.anchoredPosition += new Vector2(0f, y);
            rect.localScale = new Vector3(scale, scale, 1f);
            form.GetComponent<CanvasGroup>().alpha = alpha;
        }

        private void LayoutShell(float secondary)
        {
            if (_layout == null) return;
            var root = (RectTransform)_root.transform;
            var available = root.rect.size;
            float scale = Mathf.Max(0.01f, Mathf.Min(1.12f, Mathf.Min(available.x / 1500f, available.y / 960f)));
            _layout.localScale = new Vector3(scale, scale, 1f);
            _shell.sizeDelta = new Vector2(Mathf.Lerp(1440f, 1480f, secondary), Mathf.Lerp(900f, 928f, secondary));
            _shell.anchoredPosition = new Vector2(Mathf.Lerp(-8f, 8f, secondary), 0f);
        }

        private void Back()
        {
            if (RoomService.Instance?.Busy == true) return;
            SetStatus("");
            if (_page == Page.Settings) Navigate(RoomService.Instance.CurrentRoom == null ? Page.Main : Page.Room);
            else if (_page == Page.Room) LeaveRoom();
            else Navigate(Page.Main);
        }

        private void SaveNickname()
        {
            string nickname = _nicknameField.text.Trim();
            if (nickname.Length == 0 || nickname == _nickname) { _nicknameField.text = _nickname; return; }
            if (!ModSettings.SaveNickname(nickname, out var error)) { _nicknameField.text = _nickname; SetStatus(error, true); return; }
            _nickname = nickname;
            _nicknameField.text = nickname;
            if (RoomService.Instance != null) RoomService.Instance.Nickname = nickname;
            SetStatus("");
        }

        private void BrowseChart()
        {
            var path = ChartSelection.Browse(_chartPath.text);
            if (!string.IsNullOrEmpty(path)) SelectChart(path);
        }

        private void SelectChart(string path)
        {
            if (!ChartSelection.TryRead(path, out var chart, out var error))
            {
                SetStatus(error, true);
                return;
            }
            _reselectChart = true;
            PreviewChart(chart);
            SetStatus("谱面已读取。");
        }

        private void PreviewChart(ChartDetails chart)
        {
            _chartPath.text = chart.Path;
            Display(_selectedChartText, Preview(chart.Title, 36) + "\n" + (string.IsNullOrEmpty(chart.Artist) ? "未知艺术家" : Preview(chart.Artist, 38)));
            Display(_pathText, "文件：" + Preview(Path.GetFileName(chart.Path), 62));
        }

        private void SubmitEditor()
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy) return;
            string name = _createName.text.Trim();
            if (name.Length == 0) { SetStatus("请输入房间名称。", true); return; }
            if (!TryPort(_createPort.text, out int port)) { SetStatus("请输入 1–65535 的端口号。", true); return; }
            if (!int.TryParse(_createCap.text, out int cap) || cap < 2 || cap > 32)
            { SetStatus("人数上限须为 2–32。", true); return; }
            bool editing = _page == Page.Settings;
            if (!EditingChart || _animating || _transitioning || (editing && service.CurrentRoom?.IsHost != true)) return;
            string password = _createIsPublic ? "" : _createPassword.text;
            if (!_createIsPublic && password.Length == 0)
            {
                if (!editing || !_hasExistingPassword) { SetStatus("请填写密码，或开启公开房间。", true); return; }
                password = null;
            }
            ChartDetails chart = null;
            if ((!editing || _reselectChart || _chartPath.text != service.LocalChartPath) &&
                !ChartSelection.TryRead(_chartPath.text, out chart, out var chartError))
            { SetStatus(chartError, true); return; }
            SetStatus("");
            if (editing)
            {
                if (!service.UpdateRoom(new RoomSettings
                {
                    Name = name, Description = _createDescription.text.Trim(), Password = password,
                    MaxPlayers = cap, SyncMode = _pendingSyncMode, Chart = chart
                })) { SetStatus(service.Error, true); return; }
                _operation = Operation.UpdateRoom;
                return;
            }
            _operation = Operation.Create;
            service.Create(new RoomCreateRequest
            {
                Name = name,
                Description = _createDescription.text.Trim(),
                Password = password,
                Port = port,
                MaxPlayers = cap,
                ChartPath = chart.Path,
                ChartTitle = chart.Title,
                ChartArtist = chart.Artist,
                Nickname = _nickname
            });
        }

        private void AddRoom()
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy) return;
            string ip = _addIp.text.Trim();
            if (ip.Length == 0) { SetStatus("请输入房主 IP 地址。", true); return; }
            if (!TryPort(_addPort.text, out int port)) { SetStatus("请输入 1–65535 的端口号。", true); return; }
            SetStatus("");
            _operation = Operation.Add;
            service.Add(ip, port);
        }

        private void ActivateRoom(RoomSnapshot room)
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy || _animating || _transitioning) return;
            SetStatus("");
            if (!room.HasPassword) { JoinRoom(room, ""); return; }
            _passwordRoom = room;
            _joinPassword.text = "";
            ShowPanel(_passwordDialog, true);
            _mainMotion.interactable = false;
            _joinPassword.Select();
            _joinPassword.ActivateInputField();
        }

        private void ClosePassword()
        {
            _passwordRoom = null;
            _joinPassword.text = "";
            ShowPanel(_passwordDialog, false);
            _mainMotion.interactable = _page == Page.Main && !_animating;
        }

        private void JoinPasswordRoom()
        {
            if (_passwordRoom == null) return;
            if (string.IsNullOrEmpty(_joinPassword.text)) { SetStatus("请输入房间密码。", true); return; }
            JoinRoom(_passwordRoom, _joinPassword.text);
        }

        private void JoinRoom(RoomSnapshot room, string password)
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy) return;
            SetStatus("");
            service.Nickname = _nickname;
            _operation = Operation.Join;
            service.Join(room, password);
        }

        private void LeaveRoom()
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy) return;
            SetStatus("");
            service.Leave();
        }

        private void StartGame()
        {
            var service = RoomService.Instance;
            if (service?.CurrentRoom?.IsHost != true || service.Busy) return;
            SetStatus("");
            service.StartGame();
        }

        private void SetJudgment(string judgment)
        {
            var service = RoomService.Instance;
            if (service?.CurrentRoom?.IsHost != true || service.Busy) return;
            SetStatus("");
            service.SetJudgment(judgment);
        }

        private void RefreshLobby()
        {
            var service = RoomService.Instance;
            if (service == null) return;
            var room = service.CurrentRoom;
            string error = service.Error ?? "";
            if (_lastError != error)
            {
                if (error.Length > 0) SetStatus(error, true);
                _lastError = error;
            }
            if (_operation != Operation.None && !service.Busy && !_animating && !_transitioning)
            {
                var completed = _operation;
                _operation = Operation.None;
                if (error.Length > 0) SetStatus(error, true);
                else if (completed == Operation.UpdateRoom && room != null)
                {
                    SetStatus("房间设置已保存。");
                    Navigate(Page.Room);
                }
                else if (completed == Operation.Add)
                {
                    SetStatus("房间已添加。点击列表中的房间加入。");
                    Navigate(Page.Main);
                }
                else if (room != null)
                {
                    ClosePassword();
                    if (completed == Operation.Create) _createPassword.text = "";
                    Navigate(Page.Room);
                }
            }
            RefreshRoomTools(service, room);
            if (!_animating && !_transitioning && !_resultsVisible)
            {
                if (service.Watching && _page != Page.Watch) Navigate(Page.Watch);
                else if (!service.Watching && _page == Page.Watch) Navigate(room == null ? Page.Main : Page.Room);
                else if (room != null && _page == Page.Main) { ClosePassword(); Navigate(Page.Room); }
                else if (room == null && (_page == Page.Room || _page == Page.Settings)) Navigate(Page.Main);
                else if (_page == Page.Settings && room?.IsHost != true) Navigate(Page.Room);
            }
            if (_page == Page.Main || _targetPage == Page.Main) RefreshSavedRooms(service);
            if (room != null && (_page == Page.Room || _targetPage == Page.Room)) RefreshPlayers(room, service.Busy);
            if (room != null && (_page == Page.Watch || _targetPage == Page.Watch)) RefreshWatchPage(service, room);
            _createForm.GetComponent<CanvasGroup>().interactable = !service.Busy;
            string status = service.Transferring ? "正在转让房主，请保持连接…" : service.Busy ? (_operation == Operation.UpdateRoom ? "正在打包新谱面…" : "正在处理…") : _localStatus;
            Display(_statusText, status);
            Display(_secondaryStatus, status);
            Display(_passwordStatus, status);
            _statusText.color = _secondaryStatus.color = _passwordStatus.color = _statusIsError && !service.Busy ? Alert : Muted;
        }

        private static void KeyPart(StringBuilder builder, string value)
        {
            value = value ?? "";
            builder.Append(value.Length).Append(':').Append(value);
        }

        private void RefreshSavedRooms(RoomService service)
        {
            var rooms = service.SavedRooms;
            var key = new StringBuilder();
            foreach (var room in rooms)
            {
                KeyPart(key, room.Endpoint);
                KeyPart(key, room.Name);
                KeyPart(key, room.Description);
                key.Append(room.HasPassword ? 'Y' : 'N');
            }
            string listKey = key.ToString();
            if (_roomListKey == listKey) return;
            _roomListKey = listKey;
            ClearRows(_roomRows);
            float y = 0f;
            foreach (var snapshot in rooms)
            {
                var row = ClickSurface("SavedRoom", _roomContent, 0, y, 810, 82, () => ActivateRoom(snapshot));
                Copy(Preview(snapshot.Name, 30), row.transform, 18, 8, 540, 30, 19, Ink, bold: true);
                string notes = string.IsNullOrWhiteSpace(snapshot.Description) ? "暂无描述" : Preview(snapshot.Description, 72);
                Copy(notes, row.transform, 18, 39, 555, 31, 14, Muted);
                Copy(snapshot.HasPassword ? "需密码" : "公开", row.transform, 586, 8, 206, 24, 14, Accent, TextAnchor.MiddleRight);
                Copy(Preview(snapshot.Endpoint, 30), row.transform, 586, 39, 206, 30, 13, Muted, TextAnchor.MiddleRight);
                _roomRows.Add(row.gameObject);
                y += 92f;
            }
            if (y == 0f)
                _roomRows.Add(Copy("还没有房间。可创建房间，或通过 IP 地址添加好友的房间。", _roomContent,
                    16, 8, 760, 55, 18, Muted).gameObject);
            _roomContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(430f, y));
            _roomScroll.verticalNormalizedPosition = 1f;
        }

        private void RefreshPlayers(RoomSnapshot room, bool busy)
        {
            Display(_roomMeta, Preview(room.Name, 34) + "\n\n" + (string.IsNullOrWhiteSpace(room.Description) ? "暂无描述" : Preview(room.Description, 122)));
            Display(_chartMeta, Preview(room.ChartTitle, 42) + "\n" + (string.IsNullOrWhiteSpace(room.ChartArtist) ? "未知艺术家" : Preview(room.ChartArtist, 40)));
            Display(_judgmentMeta, JudgmentNote(room.Judgment));
            Display(_modeMeta, "对局模式  ·  " + (room.SyncMode ? "同步（强制无敌）" : "竞速（各自 No Fail）"));
            foreach (var item in _judgmentButtons)
            {
                item.Value.interactable = room.IsHost && !busy;
                item.Value.targetGraphic.color = item.Key == room.Judgment ? ActionColor : ControlColor;
                item.Value.GetComponentInChildren<Text>(true).color = item.Key == room.Judgment ? ActionInk : Ink;
            }
            _startButton.gameObject.SetActive(room.IsHost);
            if (_settingsButton != null) _settingsButton.gameObject.SetActive(room.IsHost);
            _settingsButton.interactable = !busy && !room.RoundOccupied;
            bool watching = RoomService.Instance.IsSpectator;
            _watchButton.interactable = !busy && !room.RoundOccupied;
            _watchButton.targetGraphic.color = watching ? ActionColor : ControlColor;
            Display(_watchButton.GetComponentInChildren<Text>(true), watching ? "观战模式：开启" : "观战模式：关闭");
            var players = room.Players;
            bool hasPlayers = false;
            bool downloading = false;
            bool downloadFailed = false;
            foreach (var player in players)
            {
                hasPlayers |= !player.Spectator;
                downloading |= player.DownloadProgress is float progress && progress < 1f;
                downloadFailed |= player.DownloadStatus == "failed";
            }
            _startButton.interactable = hasPlayers && !busy && !downloadFailed && !downloading && !room.RoundOccupied;
            Display(_startButton.GetComponentInChildren<Text>(true), !hasPlayers ? "至少需要一名参赛玩家" : downloadFailed ? "有玩家安装失败" : downloading ? "等待下载/安装完成" :
                room.RoundOccupied ? "等待所有玩家返回房间" : "载入谱面");
            Display(_playersMeta, players.Count + " / " + room.MaxPlayers);
            var key = new StringBuilder();
            KeyPart(key, room.Endpoint);
            foreach (var player in players)
            {
                KeyPart(key, player.Name);
                key.Append(player.IsHost ? 'H' : 'P').Append(player.Spectator ? 'S' : '-');
            }
            string listKey = key.ToString();
            if (_playerListKey == listKey)
            {
                RefreshDownloadMeters(players);
                return;
            }
            _playerListKey = listKey;
            ClearRows(_playerRows);
            _downloadMeters.Clear();
            float y = 0f;
            foreach (var player in players)
            {
                var row = Surface("Player", _playerContent, ControlColor, 0, y, 776, 58);
                var nickname = Copy(Preview(player.Name, 40), row.transform, 18, 0, 535, 58, 17, Ink);
                if (player.Spectator) AddEye(nickname);
                Copy(player.IsHost ? "房主" : player.Spectator ? "观战" : "玩家", row.transform, 620, 0, 138, 58, 14, player.IsHost ? Accent : Muted, TextAnchor.MiddleRight);
                var meter = Node("ChartDownload", row.transform);
                Place(meter, 18, 31, 580, 21);
                var track = MeterPart("Track", meter, 6, FieldColor);
                var bar = MeterPart("Progress", track, 0, ActionInk);
                var value = Copy("", meter, 455, 0, 125, 21, 13, Muted);
                _downloadMeters.Add(new DownloadMeter { Name = nickname, Root = meter.gameObject, Fill = bar, Value = value });
                _playerRows.Add(row.gameObject);
                y += 67f;
            }
            _playerContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(404f, y));
            _playerScroll.verticalNormalizedPosition = 1f;
            RefreshDownloadMeters(players);
        }

        private static string JudgmentNote(string judgment)
        {
            if (judgment == "wide") return "宽判  ·  判定区间更宽松";
            if (judgment == "strict") return "严判  ·  判定区间更严格";
            return "标判  ·  官方判定区间";
        }

        private sealed class DownloadMeter
        {
            internal Text Name;
            internal GameObject Root;
            internal RectTransform Fill;
            internal Text Value;
            internal float Shown, StartValue, TargetValue, MotionStart;
        }

        private void RefreshDownloadMeters(IReadOnlyList<RoomPlayer> players)
        {
            for (int i = 0; i < players.Count; i++)
            {
                var meter = _downloadMeters[i];
                float target = Mathf.Clamp01(players[i].DownloadProgress ?? 1f);
                // An existing player row is reused when a new package starts at zero.
                if (target < meter.TargetValue) meter.Shown = 0f;
                if (Mathf.Abs(target - meter.TargetValue) > 0.001f || target < meter.TargetValue)
                {
                    meter.StartValue = meter.Shown;
                    meter.TargetValue = target;
                    meter.MotionStart = Time.unscaledTime;
                }
                float blend = UiMotion.Ease((Time.unscaledTime - meter.MotionStart) / UiMotion.Duration);
                meter.Shown = Mathf.Lerp(meter.StartValue, meter.TargetValue, blend);
                bool visible = target < 1f;
                if (meter.Root.activeSelf != visible) meter.Root.SetActive(visible);
                meter.Name.rectTransform.sizeDelta = new Vector2(535f, visible ? 32f : 58f);
                if (!visible) continue;
                meter.Fill.gameObject.SetActive(meter.Shown > 0f);
                meter.Fill.sizeDelta = new Vector2(Mathf.Max(MeterHeight, MeterWidth * meter.Shown), MeterHeight);
                var player = players[i];
                if (player.DownloadStatus == "failed")
                    Display(meter.Value, string.IsNullOrEmpty(player.DownloadError) ? "安装失败" : Preview(player.DownloadError, 20));
                else if (player.DownloadStatus == "installing")
                    Display(meter.Value, "正在安装");
                else if (player.DownloadStatus == "pending")
                    Display(meter.Value, "等待下载");
                else
                    Display(meter.Value, $"下载中 {Mathf.FloorToInt(target * 100f)}%");
            }
        }

        private static void ClearRows(System.Collections.Generic.List<GameObject> rows)
        {
            foreach (var row in rows) { row.SetActive(false); Destroy(row); }
            rows.Clear();
        }

        private void SetStatus(string text, bool isError = false)
        {
            _localStatus = text ?? "";
            _statusIsError = isError;
        }

        private static bool TryPort(string input, out int result)
        {
            if (string.IsNullOrWhiteSpace(input)) { result = 1145; return true; }
            return int.TryParse(input, out result) && result >= 1 && result <= 65535;
        }

        private static void SetBackgroundCover(Image background)
        {
            Fill(background.rectTransform);
            var cover = background.gameObject.AddComponent<AspectRatioFitter>();
            cover.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            cover.aspectRatio = 16f / 9f;
        }

        private static string ModFolder() => Path.GetDirectoryName(typeof(LobbyUI).Assembly.Location) ?? ".";

        private static Texture2D LoadTexture(string path)
        {
            try
            {
                using (var original = new Bitmap(path))
                using (var bitmap = original.Clone(new Rectangle(0, 0, original.Width, original.Height), PixelFormat.Format32bppArgb))
                {
                    var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var pixels = new Color32[bitmap.Width * bitmap.Height];
                    try
                    {
                        var row = new byte[bitmap.Width * 4];
                        for (int y = 0; y < bitmap.Height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                            int offset = (bitmap.Height - y - 1) * bitmap.Width;
                            for (int x = 0; x < bitmap.Width; x++)
                            {
                                int b = x * 4;
                                pixels[offset + x] = new Color32(row[b + 2], row[b + 1], row[b], 255);
                            }
                        }
                    }
                    finally { bitmap.UnlockBits(data); }
                    var texture = new Texture2D(bitmap.Width, bitmap.Height, TextureFormat.RGBA32, false);
                    texture.SetPixels32(pixels);
                    texture.Apply(false, true);
                    return texture;
                }
            }
            catch (Exception error)
            {
                Plugin.Log("加载大厅背景失败：" + error.Message);
                return null;
            }
        }
    }
}
