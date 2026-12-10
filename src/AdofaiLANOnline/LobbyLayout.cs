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
        private enum Operation { None, Add, Create, Join }
        private Operation _operation;
        private RectTransform _layout;
        private CanvasGroup _mainMotion, _secondaryMotion;
        private Button _startButton;
        private readonly List<DownloadMeter> _downloadMeters = new List<DownloadMeter>();
        private Text _secondaryStatus, _passwordStatus;
        private string _localStatus = "", _roomListKey, _playerListKey;
        private bool _statusIsError;
        private bool _betweenForms;
        private ChartDetails _chart;

        private const float PanelDuration = 0.22f;
        private sealed class PanelMotion
        {
            internal CanvasGroup Group;
            internal RectTransform Rect;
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
                    Visible = panel.activeSelf
                };
            // 目标状态未变时不要重启动画：淡出过程中 activeSelf 仍为 true，
            // 每帧调用会把 Start 顶回当前时间，面板永远停在淡出起点。
            if (motion.Visible == show) return;
            motion.Group = group;
            motion.From = group.alpha;
            motion.Visible = show;
            motion.Start = Time.unscaledTime;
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
                // 这些面板都是全屏遮罩，缩放会露出边缘，所以只做淡入淡出。
                motion.Group.alpha = value;
                if (elapsed >= 1f && !motion.Visible) pair.Key.SetActive(false);
            }
        }

        private void Navigate(Page next)
        {
            if (_animating || next == _page || _transitioning) return;
            _targetPage = next;
            _motionStart = Time.unscaledTime;
            _animating = true;
            _betweenForms = _page != Page.Main && next != Page.Main;
            if (_betweenForms)
                Form(next).SetActive(true);
            else if (next != Page.Main)
                PrepareSecondary(next);
            _mainPage.gameObject.SetActive(!_betweenForms);
            _secondaryPage.gameObject.SetActive(true);
            _mainMotion.interactable = _mainMotion.blocksRaycasts = false;
            _secondaryMotion.interactable = _secondaryMotion.blocksRaycasts = false;
            ChartSelection.SetDropEnabled(false);
            AnimatePage();
        }

        private GameObject Form(Page page)
        {
            if (page == Page.Create) return _createForm;
            if (page == Page.Add) return _addForm;
            return _roomView;
        }

        private void PrepareSecondary(Page page)
        {
            _createForm.SetActive(page == Page.Create);
            _addForm.SetActive(page == Page.Add);
            _roomView.SetActive(page == Page.Room);
            Display(_formHint, page == Page.Create ? "创建房间" : page == Page.Add ? "添加房间" : "房间详情");
        }

        private void SetPageImmediate(Page page)
        {
            _page = _targetPage = page;
            _animating = false;
            _betweenForms = false;
            ResetFormMotion(_createForm);
            ResetFormMotion(_addForm);
            ResetFormMotion(_roomView);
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
                MoveForm(Form(_page), -86f * blend, -10f * blend, 1f - blend);
                MoveForm(Form(_targetPage), 86f * (1f - blend), 10f * (1f - blend), blend);
                if (elapsed >= 1f) SetPageImmediate(_targetPage);
                return;
            }
            float secondary = _targetPage == Page.Main ? 1f - blend : blend;
            _mainPage.anchoredPosition = new Vector2(-142f * secondary, 0f);
            _secondaryPage.anchoredPosition = new Vector2(142f * (1f - secondary), 0f);
            _mainPage.localScale = Vector3.one * (1f - 0.01f * secondary);
            _secondaryPage.localScale = Vector3.one * (0.99f + 0.01f * secondary);
            _mainMotion.alpha = 1f - secondary;
            _secondaryMotion.alpha = secondary;
            LayoutShell(secondary);
            if (elapsed >= 1f) SetPageImmediate(_targetPage);
        }

        private static void ResetFormMotion(GameObject form) => MoveForm(form, 0f, 0f, 1f);

        private static void MoveForm(GameObject form, float x, float y, float alpha)
        {
            var rect = (RectTransform)form.transform;
            Fill(rect, 42f, 178f, 42f, 82f);
            rect.anchoredPosition += new Vector2(x, y);
            float scale = 0.985f + 0.015f * Mathf.Clamp01(alpha);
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
            if (_page == Page.Room)
                LeaveRoom();
            else Navigate(Page.Main);
        }

        private void SaveNickname()
        {
            string nickname = _nicknameField.text.Trim();
            if (nickname.Length == 0) { SetStatus("请输入昵称。", true); return; }
            if (!ModSettings.SaveNickname(nickname, out var error)) { SetStatus(error, true); return; }
            _nickname = nickname;
            _nicknameField.text = nickname;
            if (RoomService.Instance != null) RoomService.Instance.Nickname = nickname;
            SetStatus("昵称已保存。");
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
            _chart = chart;
            _chartPath.text = chart.Path;
            Display(_selectedChartText, Preview(chart.Title, 36) + "\n" + (string.IsNullOrEmpty(chart.Artist) ? "未知艺术家" : Preview(chart.Artist, 38)));
            Display(_pathText, "文件：" + Preview(Path.GetFileName(chart.Path), 62));
            SetStatus("谱面已读取。");
        }

        private void CreateRoom()
        {
            var service = RoomService.Instance;
            if (service == null || service.Busy) return;
            string name = _createName.text.Trim();
            if (name.Length == 0) { SetStatus("请输入房间名称。", true); return; }
            if (!TryPort(_createPort.text, out int port)) { SetStatus("请输入 1–65535 的端口号。", true); return; }
            if (!int.TryParse(_createCap.text, out int cap) || cap < 2 || cap > 32)
            { SetStatus("人数上限须为 2–32。", true); return; }
            if (!ChartSelection.TryRead(_chartPath.text, out _chart, out var chartError)) { SetStatus(chartError, true); return; }
            SetStatus("");
            _operation = Operation.Create;
            service.Create(new RoomCreateRequest
            {
                Name = name,
                Description = _createDescription.text.Trim(),
                Password = _createIsPublic ? "" : _createPassword.text,
                Port = port,
                MaxPlayers = cap,
                ChartPath = _chart.Path,
                ChartTitle = _chart.Title,
                ChartArtist = _chart.Artist,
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
            if (!_animating && !_transitioning)
            {
                if (room != null && _page == Page.Main) { ClosePassword(); Navigate(Page.Room); }
                else if (room == null && _page == Page.Room)
                {
                    if (_settingsPanel != null && _settingsPanel.activeSelf) ShowPanel(_settingsPanel, false);
                    Navigate(Page.Main);
                }
            }
            if (_page == Page.Main || _targetPage == Page.Main) RefreshSavedRooms(service);
            if (room != null && (_page == Page.Room || _targetPage == Page.Room)) RefreshPlayers(room, service.Busy);
            string status = service.Busy ? "正在处理…" : _localStatus;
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
                var row = ClickSurface("SavedRoom", _roomContent, 0, y, 810, 88, () => ActivateRoom(snapshot));
                Copy(Preview(snapshot.Name, 30), row.transform, 18, 9, 540, 32, 21, Ink, bold: true);
                string notes = string.IsNullOrWhiteSpace(snapshot.Description) ? "暂无描述" : Preview(snapshot.Description, 72);
                Copy(notes, row.transform, 18, 42, 555, 37, 16, Muted);
                Copy(snapshot.HasPassword ? "需密码" : "公开", row.transform, 586, 10, 206, 26, 15, Accent, TextAnchor.MiddleRight);
                Copy(Preview(snapshot.Endpoint, 30), row.transform, 586, 43, 206, 34, 14, Muted, TextAnchor.MiddleRight);
                _roomRows.Add(row.gameObject);
                y += 98f;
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
                item.Value.GetComponentInChildren<Text>().color = item.Key == room.Judgment ? Accent : Ink;
            }
            _startButton.gameObject.SetActive(room.IsHost);
            if (_settingsButton != null) _settingsButton.gameObject.SetActive(room.IsHost);
            if (!room.IsHost && _settingsPanel != null && _settingsPanel.activeSelf) ShowPanel(_settingsPanel, false);
            var players = room.Players;
            bool downloading = false;
            bool downloadFailed = false;
            foreach (var player in players)
            {
                downloading |= player.DownloadProgress is float progress && progress < 1f;
                downloadFailed |= player.DownloadStatus == "failed";
            }
            _startButton.interactable = !busy && !downloading && !room.RoundOccupied;
            Display(_startButton.GetComponentInChildren<Text>(), downloadFailed ? "有玩家安装失败" : downloading ? "等待下载/安装完成" :
                room.RoundOccupied ? "等待所有玩家返回房间" : "载入谱面");
            Display(_playersMeta, players.Count + " / " + room.MaxPlayers);
            var key = new StringBuilder();
            KeyPart(key, room.Endpoint);
            foreach (var player in players)
            {
                KeyPart(key, player.Name);
                key.Append(player.IsHost ? 'H' : 'P');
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
                var row = Surface("Player", _playerContent, ControlColor, 0, y, 832, 58);
                var nickname = Copy(Preview(player.Name, 40), row.transform, 18, 0, 595, 58, 18, Ink);
                Copy(player.IsHost ? "房主" : "玩家", row.transform, 616, 0, 198, 58, 15, player.IsHost ? Accent : Muted, TextAnchor.MiddleRight);
                var meter = Node("ChartDownload", row.transform);
                Place(meter, 18, 31, 580, 21);
                var track = Surface("Track", meter, CardColor, 0, 7, 445, 7);
                var bar = Surface("Progress", track.transform, ActionColor, 0, 0, 445, 7);
                var value = Copy("", meter, 455, 0, 125, 21, 13, Muted);
                _downloadMeters.Add(new DownloadMeter { Name = nickname, Root = meter.gameObject, Fill = bar.rectTransform, Value = value });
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
                if (Mathf.Abs(target - meter.TargetValue) > 0.001f)
                {
                    meter.StartValue = meter.Shown;
                    meter.TargetValue = target;
                    meter.MotionStart = Time.unscaledTime;
                }
                float blend = UiMotion.Ease((Time.unscaledTime - meter.MotionStart) / 0.22f);
                meter.Shown = Mathf.Lerp(meter.StartValue, meter.TargetValue, blend);
                bool visible = target < 1f;
                if (meter.Root.activeSelf != visible) meter.Root.SetActive(visible);
                meter.Name.rectTransform.sizeDelta = new Vector2(595f, visible ? 32f : 58f);
                if (!visible) continue;
                meter.Fill.sizeDelta = new Vector2(445f * meter.Shown, 7f);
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
                                pixels[offset + x] = new Color32(row[x * 4 + 2], row[x * 4 + 1], row[x * 4], 255);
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
