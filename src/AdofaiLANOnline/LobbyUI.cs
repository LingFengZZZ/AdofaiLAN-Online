using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI : MonoBehaviour
    {
        internal static LobbyUI Instance;
        private const float PageWidth = 1440f;
        private const float PageHeight = 900f;
        private const float MotionDuration = 0.28f;
        private CanvasGroup _headerMotion;
        private enum Page { Main, Create, Add, Room, Settings, Watch }

        private GameObject _root;
        private RectTransform _shell, _pageHost, _mainPage, _secondaryPage;
        private CanvasGroup _lobbyInput;
        private Canvas _chartWipeCanvas;
        private int _chartWipeOrder;
        private Image _background;
        private Text _statusText, _roomMeta, _chartMeta, _judgmentMeta, _modeMeta, _playersMeta, _formHint;
        private Text _pathText, _selectedChartText;
        private InputField _nicknameField, _createName, _createDescription, _createPassword, _createPort, _createCap,
            _chartPath, _addIp, _addPort, _joinPassword;
        private Button _settingsButton, _createPublic, _submitEditor, _backButton;
        private GameObject _modeGroup;
        private bool _hasExistingPassword, _reselectChart;
        private bool EditingChart => _page == Page.Create || _page == Page.Settings;
        private Text _createPasswordHint;
        private readonly Dictionary<bool, Button> _modeButtons = new Dictionary<bool, Button>();
        private bool _pendingSyncMode = true, _createIsPublic = true;
        private GameObject _createForm, _addForm, _roomView, _passwordDialog;
        private ScrollRect _roomScroll, _playerScroll;
        private RectTransform _roomContent, _playerContent;
        private readonly Dictionary<string, GameObject> _roomRows = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, DownloadMeter> _playerRows = new Dictionary<string, DownloadMeter>();
        private readonly Dictionary<string, Button> _judgmentButtons = new Dictionary<string, Button>();
        private Sprite _backgroundSprite;
        private Texture2D _backgroundTexture;
        private Page _page = Page.Main;
        private Page _targetPage = Page.Main;
        private float _motionStart;
        private bool _animating, _transitioning, _built;
        private RoomSnapshot _passwordRoom;
        private string _lastError = "", _nickname = "";

        internal bool IsOpen => _root != null && _root.activeInHierarchy;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            _nickname = ModSettings.Nickname;
        }

        private void OnDestroy()
        {
            ChartSelection.SetDropEnabled(false);
            UnsubscribeWatchEvents();
            if (Instance == this) Instance = null;
            if (_root != null) Destroy(_root);
            if (_shellSprite != null) Destroy(_shellSprite);
            if (_shellTexture != null) Destroy(_shellTexture);
            if (_eye != null) Destroy(_eye);
            if (_eyeTexture != null) Destroy(_eyeTexture);
            if (_capsule != null) Destroy(_capsule);
            if (_capsuleTexture != null) Destroy(_capsuleTexture);
            if (_rounded != null) Destroy(_rounded);
            if (_roundedSmall != null) Destroy(_roundedSmall);
            if (_roundedTexture != null) Destroy(_roundedTexture);
            if (_roundedSmallTexture != null) Destroy(_roundedSmallTexture);
            if (_backgroundSprite != null) Destroy(_backgroundSprite);
            if (_backgroundTexture != null) Destroy(_backgroundTexture);
        }

        private void OnDisable() { ChartSelection.SetDropEnabled(false); }

        private void Update()
        {
            if (Instance != this) return;
            TickPanelMotion();
            if (_resultsVisible && Input.GetKeyDown(KeyCode.Escape))
            {
                RequestResultsReturn();
                return;
            }
            if (_root != null && _root.activeSelf && !_transitioning && Input.GetKeyDown(KeyCode.Escape))
            {
                // In a LAN chart the stock pause menu's Quit entry would reload scnLevelSelect
                // outside the mod's transition, so keep Escape inert and use the room buttons.
                if (ReadyGate.IsLanSceneActive) return;
                if (_menuOpen) { ShowTransferMenu(false); return; }
                if (_page == Page.Watch) return;
                if (_page == Page.Settings) { Back(); return; }
                LanPauseMenu.ShowOfficial();
                return;
            }
            if (_root == null || !_root.activeSelf) return;
            if (_resultsVisible) { LayoutResults(); RefreshLobby(); return; }
            // Lobby updates are main-thread-only; interface Pump is owned by the game tick.
            if (EditingChart && !_transitioning && !_animating && !RoomService.Instance.Busy)
            {
                ChartSelection.SetDropEnabled(true);
                if (ChartSelection.TryTakeDrop(out var drop)) SelectChart(drop);
            }
            else ChartSelection.SetDropEnabled(false);

            if (_animating) AnimatePage();
            else LayoutShell(_page == Page.Main ? 0f : 1f);
            RefreshLobby();
        }

        internal void EnterFromPortal()
        {
            if (_transitioning || (_root != null && _root.activeSelf)) return;
            var menu = LobbyPortal.CurrentLevelSelect;
            if (menu == null || LobbyPortal.Responsive?.GetValue(menu) is not true) return;
            _transitioning = true;
            StartCoroutine(LobbyTransition.Enter(this, menu));
        }

        internal void ReturnToGameFromPause() => ReturnToGame();

        private void ReturnToGame()
        {
            if (_transitioning || _resultsVisible) return;
            _transitioning = true;
            if (_lobbyInput != null) _lobbyInput.interactable = false;
            StartCoroutine(LobbyTransition.Return(this));
        }

        internal bool BeginChartTransition()
        {
            if (_transitioning || !IsOpen) return false;
            var loader = scrLoader.instance;
            var panel = loader != null ? loader.transitionPanel : null;
            var canvas = panel != null ? panel.GetComponentInParent<Canvas>(true) : null;
            if (canvas == null || canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) return false;

            _chartWipeCanvas = canvas.rootCanvas;
            _chartWipeOrder = _chartWipeCanvas.sortingOrder;
            _chartWipeCanvas.sortingOrder = LobbyTransition.LobbyOrder + 1;
            _transitioning = true;
            _lobbyInput.interactable = false;
            ChartSelection.SetDropEnabled(false);
            return true;
        }

        internal void FinishChartTransition(bool hideLobby)
        {
            if (hideLobby) HideBehindWipe();
            if (_chartWipeCanvas != null) _chartWipeCanvas.sortingOrder = _chartWipeOrder;
            _chartWipeCanvas = null;
            EndTransition();
        }

        /// <summary>Opens the lobby from the UMM settings window instead of walking to the portal.</summary>
        internal void OpenFromMenu()
        {
            var service = RoomService.Instance;
            // Opening the lobby during a live chart makes "return to game" reload the level select
            // and silently drop the player out of the room, so refuse that path outright.
            if (service != null && service.InRound)
            {
                Plugin.Log("对局进行中，未打开联机大厅，避免中断本局。");
                return;
            }
            if (_transitioning || _resultsVisible) return;
            if (!_built) Build();
            if (_root == null) return;
            if (IsOpen) return;
            SetPageImmediate(service != null && service.CurrentRoom != null ? Page.Room : Page.Main);
            ShowPanel(_root, true);
            RefreshLobby();
        }






        internal void OpenBehindWipe()
        {
            if (!_built) Build();
            SetPageImmediate(RoomService.Instance.CurrentRoom == null ? Page.Main : Page.Room);
            ShowPanel(_root, true);
            _lobbyInput.interactable = false;
            RefreshLobby();
        }

        internal void HideBehindWipe()
        {
            ChartSelection.SetDropEnabled(false);
            if (_passwordDialog != null) ClosePassword();
            if (_root != null)
            {
                _shellMoving = false;
                _panelMotions.Remove(_root);
                _root.SetActive(false);
            }
        }

        internal void EndTransition()
        {
            _transitioning = false;
            if (_lobbyInput != null) _lobbyInput.interactable = true;
            if (_root != null && _root.activeSelf) ChartSelection.SetDropEnabled(EditingChart && !_animating && !RoomService.Instance.Busy);
        }

        private void Build()
        {
            MakeSkin();
            _root = new GameObject("AdofaiLANOnline_UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            DontDestroyOnLoad(_root);
            _root.SetActive(false);
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = LobbyTransition.LobbyOrder;
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(PageWidth, PageHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _lobbyInput = _root.GetComponent<CanvasGroup>();
            _lobbyInput.blocksRaycasts = true;
            _lobbyInput.interactable = true;
            _lobbyInput.ignoreParentGroups = true;

            _background = Node("Wallpaper", _root.transform).gameObject.AddComponent<Image>();
            _background.color = Color.black;
            _background.raycastTarget = true;
            SetBackgroundCover(_background);
            _backgroundTexture = LoadTexture(Path.Combine(ModFolder(), "wallpaper2.png"));
            if (_backgroundTexture != null)
            {
                _backgroundSprite = Sprite.Create(_backgroundTexture, new Rect(0, 0, _backgroundTexture.width, _backgroundTexture.height), new Vector2(.5f, .5f));
                _background.sprite = _backgroundSprite;
                _background.type = Image.Type.Simple;
                _background.GetComponent<AspectRatioFitter>().aspectRatio = (float)_backgroundTexture.width / _backgroundTexture.height;
                _background.color = Color.white;
            }
            // The wallpaper is a bright starfield: without a veil the same glass colour reads light in
            // one place and dark in another, which is exactly what made the palette look off.
            var veilRect = Node("Veil", _root.transform);
            Fill(veilRect);
            var veil = veilRect.gameObject.AddComponent<Image>();
            veil.color = VeilColor;
            veil.raycastTarget = false;
            BuildShell();
            BuildMain();
            BuildSecondary();
            _mainMotion = _mainPage.gameObject.AddComponent<CanvasGroup>();
            _secondaryMotion = _secondaryPage.gameObject.AddComponent<CanvasGroup>();
            _secondaryStatus = Copy("", _headerMotion.transform, 228, 82, 1040, 48, 14, Muted);
            _passwordStatus = Copy("", _passwordDialog.transform, 430, 414, 490, 25, 13, Muted, TextAnchor.MiddleCenter);
            _page = _targetPage = Page.Main;
            SetPageImmediate(Page.Main);
            _built = true;
        }

        private void BuildShell()
        {
            var shellImage = Surface("SharedShell", _root.transform, SharedShellColor, 0, 0, PageWidth, PageHeight);
            _shellSprite = BuildRounded(ShellCorner, 256, out _shellTexture);
            shellImage.sprite = _shellSprite;
            _shell = shellImage.rectTransform;
            _shell.anchorMin = _shell.anchorMax = _shell.pivot = new Vector2(.5f, .5f);
            _shell.anchoredPosition = Vector2.zero;
            _shell.sizeDelta = new Vector2(PageWidth, PageHeight);
            _shell.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = true;
            _layout = _shell;
            _pageHost = Node("PageHost", _shell);
            Fill(_pageHost, 24, 20, 24, 20);
        }

        private void BuildMain()
        {
            _mainPage = Node("MainPage", _pageHost);
            Fill(_mainPage);
            Copy("ADOFAI LAN ONLINE", _mainPage, 42, 28, 380, 30, 15, Accent, TextAnchor.MiddleLeft, true);
            Copy("局域网联机控制台", _mainPage, 42, 56, 380, 22, 13, Muted);
            _nicknameField = Field("Nickname", _mainPage, 470, 30, 434, 50, "昵称 · 编辑后自动保存", _nickname, 24);
            _nicknameField.onEndEdit.AddListener(_ => SaveNickname());
            Click("创建房间", _mainPage, 1050, 30, 148, 50, () => OpenEditor(null), true);
            Click("添加房间", _mainPage, 1210, 30, 142, 50, () => Navigate(Page.Add));

            Surface("RoomsCard", _mainPage, CardColor, 42, 132, 858, 626);
            Copy("房间列表", _mainPage, 70, 154, 650, 36, 22, Ink, TextAnchor.MiddleLeft, true);
            Copy("已保存的房间 · 点击卡片即可加入", _mainPage, 70, 194, 600, 26, 14, Muted);
            _roomScroll = Scroller("RoomList", _mainPage, 66, 236, 810, 474);
            _roomContent = _roomScroll.content;
            _statusText = Copy("正在连接房间服务…", _mainPage, 70, 724, 780, 28, 14, Muted);

            Surface("WelcomeCard", _mainPage, CardColor, 924, 132, 428, 626);
            Copy("准备出发", _mainPage, 956, 158, 345, 38, 22, Ink, TextAnchor.MiddleLeft, true);
            Copy("把朋友带进同一张谱面。\n\n创建房间后，其他玩家使用房主的 IP 和端口加入。房间内可以选择判定和对局模式。",
                _mainPage, 956, 214, 356, 154, 16, Muted, TextAnchor.UpperLeft);
            Surface("QuickFacts", _mainPage, ControlColor, 956, 402, 356, 178);
            Copy("快速信息", _mainPage, 978, 420, 312, 26, 14, Accent, TextAnchor.MiddleLeft, true);
            Copy("默认端口", _mainPage, 978, 462, 130, 22, 13, Muted);
            Copy("1145", _mainPage, 1140, 458, 148, 28, 17, Ink, TextAnchor.MiddleRight, true);
            Copy("房间模式", _mainPage, 978, 506, 130, 22, 13, Muted);
            Copy("房主可选", _mainPage, 1140, 502, 148, 28, 17, Ink, TextAnchor.MiddleRight, true);
            Surface("TipCard", _mainPage, ControlColor, 956, 604, 356, 96);
            Copy("跨网联机", _mainPage, 978, 618, 312, 24, 14, Accent, TextAnchor.MiddleLeft, true);
            Copy("请使用 VPN 或端口转发。", _mainPage, 978, 650, 312, 24, 14, Ink, TextAnchor.MiddleLeft);
            Click("返回游戏", _mainPage, 1132, 800, 200, 50, ReturnToGame);
        }

        private void BuildSecondary()
        {
            _secondaryPage = Node("SecondaryPage", _pageHost);
            Fill(_secondaryPage);
            var header = Node("SecondaryHeader", _secondaryPage);
            Fill(header);
            _headerMotion = header.gameObject.AddComponent<CanvasGroup>();
            _formHint = Copy("", header, 42, 34, 780, 40, 24, Ink, bold: true);
            _backButton = Click("‹  返回大厅", header, 42, 84, 164, 46, Back);
            BuildCreateForm();
            BuildAddForm();
            BuildRoomView();
            _createForm.AddComponent<CanvasGroup>();
            _addForm.AddComponent<CanvasGroup>();
            _roomView.AddComponent<CanvasGroup>();
            _watchPage.AddComponent<CanvasGroup>();
        }

        private void BuildCreateForm()
        {
            _createForm = new GameObject("CreateForm", typeof(RectTransform));
            _createForm.transform.SetParent(_secondaryPage, false);
            Fill(_createForm.GetComponent<RectTransform>(), 42, 136, 42, 72);
            Surface("RoomBasics", _createForm.transform, CardColor, 0, 0, 640, 520);
            Surface("ChartSettings", _createForm.transform, CardColor, 662, 0, 634, 520);
            Copy("房间资料", _createForm.transform, 26, 20, 550, 35, 20, Ink, TextAnchor.MiddleLeft, true);
            Copy("房间名称", _createForm.transform, 26, 62, 588, 24, 14, Muted);
            _createName = Field("RoomName", _createForm.transform, 26, 88, 588, 48, "例如 周末联机", "", 64);
            Copy("房间描述（可选）", _createForm.transform, 26, 148, 588, 24, 14, Muted);
            _createDescription = Field("RoomDescription", _createForm.transform, 26, 174, 588, 92, "显示在房间列表里", "", 256, InputField.ContentType.Standard, true);
            Copy("访问密码", _createForm.transform, 26, 284, 300, 24, 14, Muted);
            _createPassword = Field("RoomPassword", _createForm.transform, 26, 310, 388, 48, "输入访问密码", "", 128, InputField.ContentType.Password);
            _createPublic = ClickSurface("CreateRoomPublic", _createForm.transform, 426, 310, 188, 48, ToggleCreatePublic);
            _createPublic.transition = Selectable.Transition.None;
            var createPublicLabel = Copy("公开房间", _createPublic.transform, 0, 0, 0, 0, 16, Ink, TextAnchor.MiddleCenter, true);
            Fill(createPublicLabel.rectTransform, 8, 0, 8, 0);
            _createPasswordHint = Copy("", _createForm.transform, 26, 364, 588, 26, 13, Muted);
            Copy("监听端口", _createForm.transform, 26, 398, 245, 24, 14, Muted);
            _createPort = Field("RoomPort", _createForm.transform, 26, 424, 270, 48, "1145", "1145", 5, InputField.ContentType.IntegerNumber);
            Copy("人数上限（2–32）", _createForm.transform, 315, 398, 245, 24, 14, Muted);
            _createCap = Field("RoomCap", _createForm.transform, 315, 424, 270, 48, "8", "8", 2, InputField.ContentType.IntegerNumber);
            Copy("选择谱面", _createForm.transform, 688, 20, 600, 35, 20, Ink, TextAnchor.MiddleLeft, true);
            Copy("支持 .adofai · 可点击浏览，也可将文件拖入游戏窗口", _createForm.transform,
                688, 54, 608, 26, 13, Muted);
            var drop = ClickSurface("ChartDrop", _createForm.transform, 688, 92, 582, 160, BrowseChart);
            _selectedChartText = Copy("点击选择 .adofai 谱面\n或拖放文件到窗口", drop.transform, 0, 0, 0, 0, 17, Muted, TextAnchor.MiddleCenter);
            Fill(_selectedChartText.rectTransform, 16, 0, 16, 0);
            Copy("谱面路径", _createForm.transform, 688, 282, 608, 24, 14, Muted);
            _chartPath = Field("ChartPath", _createForm.transform, 688, 306, 582, 48, "输入本地 .adofai 路径", "", 1024);
            _chartPath.onEndEdit.AddListener(path => { if (!string.IsNullOrWhiteSpace(path)) SelectChart(path); });
            _pathText = Copy("", _createForm.transform, 688, 364, 582, 40, 13, Muted);
            var modes = Node("RoomMode", _createForm.transform);
            _modeGroup = modes.gameObject;
            Place(modes, 688, 410, 582, 92);
            _modeButtons[true] = Click("同步模式", modes, 0, 0, 281, 44, () => SelectMode(true));
            _modeButtons[false] = Click("竞速模式", modes, 301, 0, 281, 44, () => SelectMode(false));
            Copy("同步模式强制无敌，竞速模式沿用各自的 No Fail 设置。", modes, 0, 53, 582, 28, 14, Muted);
            _submitEditor = Click("创建房间", _createForm.transform, 1042, 560, 254, 58, SubmitEditor, true);
            Click("取消", _createForm.transform, 862, 560, 160, 58, Back);
            RefreshCreatePublicButton();
        }

        private void BuildAddForm()
        {
            _addForm = new GameObject("AddForm", typeof(RectTransform));
            _addForm.transform.SetParent(_secondaryPage, false);
            Fill(_addForm.GetComponent<RectTransform>(), 42, 136, 42, 72);
            Surface("AddCard", _addForm.transform, CardColor, 190, 34, 976, 520);
            Copy("通过地址加入", _addForm.transform, 240, 78, 700, 40, 24, Ink, TextAnchor.MiddleLeft, true);
            Copy("输入房主提供的 IP 地址和端口，先读取房间信息。", _addForm.transform,
                240, 126, 700, 30, 16, Muted);
            Copy("房主内网 / 虚拟网 IP", _addForm.transform, 240, 202, 650, 26, 15, Muted);
            _addIp = Field("HostAddress", _addForm.transform, 240, 238, 876, 54, "例如 192.168.1.20", "", 128);
            Copy("端口", _addForm.transform, 240, 328, 160, 26, 15, Muted);
            _addPort = Field("HostPort", _addForm.transform, 240, 364, 250, 54, "1145", "1145", 5, InputField.ContentType.IntegerNumber);
            Copy("添加成功后会回到房间列表。点击房间卡片再输入密码。", _addForm.transform,
                520, 364, 596, 54, 14, Muted);
            Click("添加房间", _addForm.transform, 866, 468, 250, 58, AddRoom, true);
        }

        private void BuildRoomView()
        {
            _roomView = new GameObject("RoomView", typeof(RectTransform));
            _roomView.transform.SetParent(_secondaryPage, false);
            Fill(_roomView.GetComponent<RectTransform>(), 42, 128, 42, 64);
            _watchButton = Click("观战模式：关闭", _roomView.transform, 888, 0, 210, 46, ToggleSpectator);
            Surface("DescriptionCard", _roomView.transform, CardColor, 0, 62, 440, 178);
            Surface("ChartCard", _roomView.transform, CardColor, 0, 256, 440, 148);
            Surface("JudgmentCard", _roomView.transform, CardColor, 0, 420, 440, 198);
            Surface("PlayersCard", _roomView.transform, CardColor, 462, 62, 834, 556);
            Copy("房间概览", _roomView.transform, 26, 80, 400, 28, 14, Accent, TextAnchor.MiddleLeft, true);
            _roomMeta = Copy("", _roomView.transform, 26, 112, 394, 112, 18, Ink, TextAnchor.UpperLeft);
            Copy("当前谱面", _roomView.transform, 26, 274, 400, 28, 14, Accent, TextAnchor.MiddleLeft, true);
            _chartMeta = Copy("", _roomView.transform, 26, 306, 394, 78, 17, Ink, TextAnchor.UpperLeft);
            _settingsButton = Click("高级设置", _roomView.transform, 1116, 0, 180, 46, OpenRoomSettings);
            Copy("判定与模式", _roomView.transform, 26, 438, 400, 28, 14, Accent, TextAnchor.MiddleLeft, true);
            _judgmentMeta = Copy("", _roomView.transform, 26, 470, 394, 32, 15, Muted);
            _judgmentButtons["wide"] = Click("宽判", _roomView.transform, 26, 516, 112, 44, () => SetJudgment("wide"));
            _judgmentButtons["standard"] = Click("标判", _roomView.transform, 150, 516, 112, 44, () => SetJudgment("standard"));
            _judgmentButtons["strict"] = Click("严判", _roomView.transform, 274, 516, 112, 44, () => SetJudgment("strict"));
            _modeMeta = Copy("", _roomView.transform, 26, 572, 394, 36, 13, Muted);
            Copy("房间成员", _roomView.transform, 492, 82, 680, 34, 21, Ink, TextAnchor.MiddleLeft, true);
            _playersMeta = Copy("", _roomView.transform, 1092, 82, 176, 34, 15, Muted, TextAnchor.MiddleRight);
            _playerScroll = Scroller("PlayerList", _roomView.GetComponent<RectTransform>(), 492, 132, 776, 414);
            _playerContent = _playerScroll.content;
            _startButton = Click("载入谱面", _roomView.transform, 984, 560, 312, 46, StartGame, true);
            _startButton.gameObject.SetActive(false);
            _settingsButton.gameObject.SetActive(false);
            BuildWatchPage();
            BuildRoomTools();
            _passwordDialog = BuildPasswordDialog();
        }

        // The create and edit routes share a single form, including its picker and drop handler.
        private void OpenEditor(RoomSnapshot room)
        {
            var service = RoomService.Instance;
            if (_animating || _transitioning || service.Busy) return;
            bool editing = room != null;
            if (editing ? !room.IsHost : service.CurrentRoom != null) return;
            _createName.text = room?.Name ?? "";
            _createDescription.text = room?.Description ?? "";
            _createCap.text = (room?.MaxPlayers ?? 8).ToString();
            _createPort.text = (room?.Port ?? LanServer.DefaultPort).ToString();
            _createPort.interactable = !editing;
            _createPassword.text = "";
            _hasExistingPassword = room?.HasPassword == true;
            _createIsPublic = !_hasExistingPassword;
            RefreshCreatePublicButton();
            _modeGroup.SetActive(editing);
            ResetTransferMenu(editing);
            SelectMode(room?.SyncMode ?? true);
            _reselectChart = false;
            _chartPath.text = editing ? service.LocalChartPath : "";
            Display(_selectedChartText, "点击选择 .adofai 谱面\n或拖放文件到窗口");
            Display(_pathText, "");
            if (editing) PreviewChart(new ChartDetails(service.LocalChartPath, room.ChartTitle, room.ChartArtist));
            Display(_submitEditor.GetComponentInChildren<Text>(true), editing ? "保存设置" : "创建房间");
            SetStatus(editing ? "选择新谱面并保存后，成员将自动同步。" : "");
            Navigate(editing ? Page.Settings : Page.Create);
        }

        private void SelectMode(bool sync)
        {
            _pendingSyncMode = sync;
            RefreshModeButtons();
        }

        private void RefreshModeButtons()
        {
            foreach (var item in _modeButtons)
            {
                if (item.Value == null) continue;
                item.Value.targetGraphic.color = item.Key == _pendingSyncMode ? ActionColor : ControlColor;
                var label = item.Value.GetComponentInChildren<Text>(true);
                if (label != null) label.color = item.Key == _pendingSyncMode ? ActionInk : Ink;
            }
        }

        private void ToggleCreatePublic()
        {
            _createIsPublic = !_createIsPublic;
            RefreshCreatePublicButton();
        }

        private void RefreshCreatePublicButton()
        {
            if (_createPublic == null) return;
            _createPublic.targetGraphic.color = _createIsPublic ? ActionColor : ControlColor;
            var label = _createPublic.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.text = _createIsPublic ? "公开房间 · 已开启" : "公开房间 · 已关闭";
                label.color = _createIsPublic ? ActionInk : Ink;
            }
            if (_createPassword != null) _createPassword.interactable = !_createIsPublic;
            if (_createPasswordHint != null)
            {
                _createPasswordHint.text = _createIsPublic
                    ? "公开房间：密码框已停用，任何人都能加入。"
                    : _hasExistingPassword ? "留空保留原密码，填写新密码可替换。" : "关闭公开后，请填写访问密码。";
            }
        }

        private void OpenRoomSettings()
        {
            var room = RoomService.Instance.CurrentRoom;
            if (room?.IsHost == true) OpenEditor(room);
        }

        private GameObject BuildPasswordDialog()
        {
            var shade = Surface("PasswordShade", _pageHost, ScrimColor, 0, 0, 1380, 852).gameObject;
            shade.GetComponent<Image>().raycastTarget = true;
            Surface("PasswordCard", shade.transform, CardColor, 386, 194, 580, 270);
            Copy("需要访问密码", shade.transform, 430, 222, 490, 42, 22, Ink, TextAnchor.MiddleCenter, true);
            Copy("请输入房主设置的密码以继续", shade.transform, 430, 266, 490, 24, 14, Muted, TextAnchor.MiddleCenter);
            _joinPassword = Field("JoinPassword", shade.transform, 432, 306, 488, 52, "输入房间密码", "", 128, InputField.ContentType.Password);
            Click("取消", shade.transform, 432, 382, 180, 50, ClosePassword);
            Click("加入房间", shade.transform, 740, 382, 180, 50, JoinPasswordRoom, true);
            shade.SetActive(false);
            return shade;
        }
    }
}
