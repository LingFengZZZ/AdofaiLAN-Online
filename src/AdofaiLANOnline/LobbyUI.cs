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
        private enum Page { Main, Create, Add, Room }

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
        private GameObject _settingsPanel;
        private Button _settingsButton;
        private InputField _editName, _editDescription, _editPassword, _editCap;
        private Text _settingsStatus, _settingsChartPath, _settingsChartTitle, _settingsChartArtist, _settingsPasswordHint;
        private Button _settingsPublic;
        private Button _createPublic;
        private Text _createPasswordHint;
        private readonly Dictionary<bool, Button> _modeButtons = new Dictionary<bool, Button>();
        private bool _pendingSyncMode = true, _pendingPublic, _createIsPublic = true;
        private GameObject _createForm, _addForm, _roomView, _passwordDialog;
        private ScrollRect _roomScroll, _playerScroll;
        private RectTransform _roomContent, _playerContent;
        private readonly List<GameObject> _roomRows = new List<GameObject>();
        private readonly List<GameObject> _playerRows = new List<GameObject>();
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
            if (Instance == this) Instance = null;
            if (_root != null) Destroy(_root);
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
                LanPauseMenu.ShowOfficial();
                return;
            }
            if (_root == null || !_root.activeSelf) return;
            if (_resultsVisible) { LayoutResults(); RefreshLobby(); return; }
            // Lobby updates are main-thread-only; interface Pump is owned by the game tick.
            if (_page == Page.Create && !_transitioning && !_animating)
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
            _lobbyInput.interactable = true;
            _root.SetActive(true);
            SetPageImmediate(service != null && service.CurrentRoom != null ? Page.Room : Page.Main);
        }






        internal void OpenBehindWipe()
        {
            if (!_built) Build();
            _lobbyInput.interactable = false;
            _root.SetActive(true);
            SetPageImmediate(RoomService.Instance.CurrentRoom == null ? Page.Main : Page.Room);
        }

        internal void HideBehindWipe()
        {
            ChartSelection.SetDropEnabled(false);
            if (_passwordDialog != null) ClosePassword();
            if (_root != null) _root.SetActive(false);
        }

        internal void EndTransition()
        {
            _transitioning = false;
            if (_lobbyInput != null) _lobbyInput.interactable = true;
            if (_root != null && _root.activeSelf) ChartSelection.SetDropEnabled(_page == Page.Create);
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
            _secondaryStatus = Copy("", _secondaryPage, 220, 112, 780, 48, 14, Muted);
            _passwordStatus = Copy("", _passwordDialog.transform, 430, 414, 490, 25, 13, Muted, TextAnchor.MiddleCenter);
            _page = _targetPage = Page.Main;
            SetPageImmediate(Page.Main);
            _built = true;
        }

        private void BuildShell()
        {
            var shellImage = Surface("SharedShell", _root.transform, ShellColor, 0, 0, PageWidth, PageHeight);
            _shell = shellImage.rectTransform;
            _shell.anchorMin = _shell.anchorMax = _shell.pivot = new Vector2(.5f, .5f);
            _shell.anchoredPosition = Vector2.zero;
            _shell.sizeDelta = new Vector2(PageWidth, PageHeight);
            _shell.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = true;
            _layout = _shell;
            _pageHost = Node("PageHost", _shell);
            Fill(_pageHost, 30, 24, 30, 24);
        }

        private void BuildMain()
        {
            _mainPage = Node("MainPage", _pageHost);
            Fill(_mainPage);
            _nicknameField = Field("Nickname", _mainPage, 42, 30, 300, 56, "点击设置昵称", _nickname, 24);
            _nicknameField.onEndEdit.AddListener(value => { if (!string.IsNullOrWhiteSpace(value)) SaveNickname(); });
            Click("保存昵称", _mainPage, 354, 30, 125, 56, SaveNickname);
            Click("创建房间", _mainPage, 1004, 30, 168, 56, () => Navigate(Page.Create), true);
            Click("添加房间", _mainPage, 1184, 30, 168, 56, () => Navigate(Page.Add));

            Surface("RoomsCard", _mainPage, CardColor, 42, 212, 858, 570);
            Copy("可加入的房间", _mainPage, 70, 230, 650, 44, 23, Ink, TextAnchor.MiddleLeft, true);
            Copy("通过 IP 和端口添加的房间", _mainPage, 70, 276, 600, 30, 14, Muted);
            _roomScroll = Scroller("RoomList", _mainPage, 66, 320, 810, 430);
            _roomContent = _roomScroll.content;
            _statusText = Copy("正在连接房间服务…", _mainPage, 70, 752, 780, 28, 14, Muted);

            Surface("WelcomeCard", _mainPage, CardColor, 924, 212, 428, 570);
            Copy("一起玩", _mainPage, 956, 242, 345, 44, 23, Ink, TextAnchor.MiddleLeft, true);
            Copy("创建一间房间\n\n选择谱面、同步判定设置，再邀请好友通过 IP 和端口加入。\n\n默认端口 1145。\n密码留空即为公开房间。",
                _mainPage, 956, 304, 356, 246, 17, Muted, TextAnchor.UpperLeft);
            Surface("TipCard", _mainPage, ControlColor, 956, 586, 356, 140);
            Copy("提示", _mainPage, 976, 601, 312, 27, 14, Accent, TextAnchor.MiddleLeft, true);
            Copy("若跨网络联机，请使用 VPN 或端口转发；加入房间后可在详情页输入密码。",
                _mainPage, 976, 632, 312, 76, 14, Ink, TextAnchor.UpperLeft);
            Click("返回游戏", _mainPage, 1132, 800, 200, 50, ReturnToGame);
        }

        private void BuildSecondary()
        {
            _secondaryPage = Node("SecondaryPage", _pageHost);
            Fill(_secondaryPage);
            _formHint = Copy("", _secondaryPage, 42, 50, 780, 54, 25, Ink, bold: true);
            Click("‹  返回大厅", _secondaryPage, 42, 112, 164, 48, Back);
            BuildCreateForm();
            BuildAddForm();
            BuildRoomView();
            _createForm.AddComponent<CanvasGroup>();
            _addForm.AddComponent<CanvasGroup>();
            _roomView.AddComponent<CanvasGroup>();
        }

        private void BuildCreateForm()
        {
            _createForm = new GameObject("CreateForm", typeof(RectTransform));
            _createForm.transform.SetParent(_secondaryPage, false);
            Fill(_createForm.GetComponent<RectTransform>(), 42, 164, 42, 96);
            Surface("RoomBasics", _createForm.transform, CardColor, 0, 0, 640, 500);
            Surface("ChartSettings", _createForm.transform, CardColor, 662, 0, 634, 500);
            Copy("房间资料", _createForm.transform, 26, 20, 550, 35, 20, Ink, TextAnchor.MiddleLeft, true);
            Copy("房间名称", _createForm.transform, 26, 62, 588, 24, 14, Muted);
            _createName = Field("RoomName", _createForm.transform, 26, 88, 588, 48, "例如 周末联机", "", 48);
            Copy("房间描述（可选）", _createForm.transform, 26, 148, 588, 24, 14, Muted);
            _createDescription = Field("RoomDescription", _createForm.transform, 26, 174, 588, 92, "显示在房间列表里", "", 240, InputField.ContentType.Standard, true);
            Copy("访问密码", _createForm.transform, 26, 284, 300, 24, 14, Muted);
            _createPassword = Field("RoomPassword", _createForm.transform, 26, 310, 388, 48, "留空表示不设密码", "", 64, InputField.ContentType.Password);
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
            var drop = ClickSurface("ChartDrop", _createForm.transform, 688, 92, 608, 170, BrowseChart);
            drop.targetGraphic.color = FieldColor;
            _selectedChartText = Copy("点击选择 .adofai 谱面\n或拖放文件到窗口", drop.transform, 0, 0, 0, 0, 17, Muted, TextAnchor.MiddleCenter);
            Fill(_selectedChartText.rectTransform, 16, 0, 16, 0);
            Copy("谱面路径", _createForm.transform, 688, 282, 608, 24, 14, Muted);
            _chartPath = Field("ChartPath", _createForm.transform, 688, 306, 582, 48, "输入本地 .adofai 路径", "", 1024);
            _chartPath.onEndEdit.AddListener(path => { if (!string.IsNullOrWhiteSpace(path)) SelectChart(path); });
            _pathText = Copy("", _createForm.transform, 688, 364, 582, 40, 13, Muted);
            Click("创建房间", _createForm.transform, 1042, 536, 254, 58, CreateRoom, true);
            Click("取消", _createForm.transform, 880, 536, 160, 58, Back);
            RefreshCreatePublicButton();
        }

        private void BuildAddForm()
        {
            _addForm = new GameObject("AddForm", typeof(RectTransform));
            _addForm.transform.SetParent(_secondaryPage, false);
            Fill(_addForm.GetComponent<RectTransform>(), 42, 178, 42, 82);
            Surface("AddCard", _addForm.transform, CardColor, 230, 40, 856, 470);
            Copy("通过地址加入", _addForm.transform, 280, 82, 700, 44, 24, Ink, TextAnchor.MiddleLeft, true);
            Copy("输入房主提供的 IP 地址和端口，我们会先读取房间信息。", _addForm.transform,
                280, 132, 700, 36, 16, Muted);
            Copy("房主内网 / 虚拟网 IP", _addForm.transform, 280, 210, 650, 26, 15, Muted);
            _addIp = Field("HostAddress", _addForm.transform, 280, 246, 756, 54, "例如 192.168.1.20", "", 128);
            Copy("端口", _addForm.transform, 280, 330, 160, 26, 15, Muted);
            _addPort = Field("HostPort", _addForm.transform, 280, 366, 250, 54, "1145", "1145", 5, InputField.ContentType.IntegerNumber);
            Copy("添加成功后会返回房间列表。点击房间卡片后再输入密码。", _addForm.transform,
                550, 366, 486, 54, 14, Muted);
            Click("添加房间", _addForm.transform, 786, 448, 250, 58, AddRoom, true);
        }

        private void BuildRoomView()
        {
            _roomView = new GameObject("RoomView", typeof(RectTransform));
            _roomView.transform.SetParent(_secondaryPage, false);
            Fill(_roomView.GetComponent<RectTransform>(), 42, 178, 42, 82);
            Click("退出房间", _roomView.transform, 1054, 0, 242, 48, LeaveRoom);
            Surface("DescriptionCard", _roomView.transform, CardColor, 0, 70, 440, 210);
            Surface("ChartCard", _roomView.transform, CardColor, 0, 300, 440, 170);
            Surface("JudgmentCard", _roomView.transform, CardColor, 0, 490, 440, 172);
            Surface("PlayersCard", _roomView.transform, CardColor, 462, 70, 834, 592);
            Copy("房间信息", _roomView.transform, 26, 88, 400, 28, 14, Accent, TextAnchor.MiddleLeft, true);
            _roomMeta = Copy("", _roomView.transform, 26, 121, 394, 143, 19, Ink, TextAnchor.UpperLeft);
            Copy("当前谱面", _roomView.transform, 26, 318, 400, 28, 14, Accent, TextAnchor.MiddleLeft, true);
            _chartMeta = Copy("", _roomView.transform, 26, 350, 394, 103, 18, Ink, TextAnchor.UpperLeft);
            _settingsButton = Click("更多设置", _roomView.transform, 870, 0, 152, 48, OpenRoomSettings);
            Copy("判定与模式", _roomView.transform, 26, 508, 400, 28, 14, Accent, TextAnchor.MiddleLeft, true);
            _judgmentMeta = Copy("", _roomView.transform, 26, 540, 394, 32, 16, Muted);
            _judgmentButtons["wide"] = Click("宽判", _roomView.transform, 26, 582, 112, 44, () => SetJudgment("wide"));
            _judgmentButtons["standard"] = Click("标判", _roomView.transform, 150, 582, 112, 44, () => SetJudgment("standard"));
            _judgmentButtons["strict"] = Click("严判", _roomView.transform, 274, 582, 112, 44, () => SetJudgment("strict"));
            _modeMeta = Copy("", _roomView.transform, 26, 630, 394, 26, 13, Muted);
            Copy("玩家", _roomView.transform, 492, 89, 680, 38, 21, Ink, TextAnchor.MiddleLeft, true);
            _playersMeta = Copy("", _roomView.transform, 1092, 89, 176, 38, 15, Muted, TextAnchor.MiddleRight);
            _playerScroll = Scroller("PlayerList", _roomView.GetComponent<RectTransform>(), 492, 140, 776, 480);
            _playerContent = _playerScroll.content;
            _startButton = Click("载入谱面", _roomView.transform, 984, 606, 312, 46, StartGame, true);
            _passwordDialog = BuildPasswordDialog();
            BuildRoomSettings();
        }

        // Reuses the create-room card layout. The chart and listening port are intentionally fixed.
        private void BuildRoomSettings()
        {
            _settingsPanel = new GameObject("RoomSettings", typeof(RectTransform));
            _settingsPanel.transform.SetParent(_pageHost, false);
            Fill(_settingsPanel.GetComponent<RectTransform>());
            var backdrop = Surface("SettingsBackdrop", _settingsPanel.transform, ScrimColor, 0, 0, 0, 0);
            Fill(backdrop.rectTransform);
            backdrop.raycastTarget = true;
            Copy("房间设置", _settingsPanel.transform, 42, 50, 550, 35, 20, Ink, TextAnchor.MiddleLeft, true);
            Surface("RoomBasics", _settingsPanel.transform, CardColor, 42, 164, 640, 500);
            Surface("ChartInfo", _settingsPanel.transform, CardColor, 704, 164, 634, 500);

            // Same fields as the create form; every field gets its own label because the panel is
            // pre-filled, which hides the placeholder text the create form relies on.
            Copy("房间资料", _settingsPanel.transform, 68, 184, 400, 32, 20, Ink, TextAnchor.MiddleLeft, true);
            Copy("房间名称", _settingsPanel.transform, 68, 224, 588, 24, 14, Muted);
            _editName = Field("EditRoomName", _settingsPanel.transform, 68, 250, 588, 48, "房间名称", "", 64);
            Copy("房间描述（可选）", _settingsPanel.transform, 68, 310, 588, 24, 14, Muted);
            _editDescription = Field("EditRoomDescription", _settingsPanel.transform, 68, 336, 588, 92,
                "房间描述（可选）", "", 256, InputField.ContentType.Standard, true);
            Copy("访问密码", _settingsPanel.transform, 68, 440, 300, 24, 14, Muted);
            _editPassword = Field("EditRoomPassword", _settingsPanel.transform, 68, 466, 388, 48,
                "留空表示不修改", "", 128, InputField.ContentType.Password);
            _settingsPublic = ClickSurface("EditRoomPublic", _settingsPanel.transform, 468, 466, 188, 48, TogglePublic);
            _settingsPublic.transition = Selectable.Transition.None;
            var publicLabel = Copy("公开房间", _settingsPublic.transform, 0, 0, 0, 0, 16, Ink, TextAnchor.MiddleCenter, true);
            Fill(publicLabel.rectTransform, 8, 0, 8, 0);
            _settingsPasswordHint = Copy("", _settingsPanel.transform, 68, 520, 588, 26, 13, Muted);
            Copy("人数上限（2–32）", _settingsPanel.transform, 68, 556, 588, 24, 14, Muted);
            _editCap = Field("EditRoomCap", _settingsPanel.transform, 68, 582, 270, 48, "8", "8", 2,
                InputField.ContentType.IntegerNumber);

            // The chart is fixed at creation time: the .adofai file supplies title and artist, so
            // this card reports them instead of offering edits the server would have to ignore.
            Copy("谱面与对局", _settingsPanel.transform, 730, 184, 400, 32, 20, Ink, TextAnchor.MiddleLeft, true);
            Copy("当前谱面", _settingsPanel.transform, 730, 224, 582, 24, 14, Muted);
            _settingsChartPath = Copy("", _settingsPanel.transform, 730, 248, 582, 40, 13, Ink, TextAnchor.UpperLeft);
            Copy("谱面标题", _settingsPanel.transform, 730, 296, 582, 24, 14, Muted);
            _settingsChartTitle = Copy("", _settingsPanel.transform, 730, 320, 582, 26, 17, Ink, TextAnchor.MiddleLeft, true);
            Copy("谱面作者", _settingsPanel.transform, 730, 352, 582, 24, 14, Muted);
            _settingsChartArtist = Copy("", _settingsPanel.transform, 730, 376, 582, 26, 17, Ink);
            Copy("谱面在建房时固定。如需更换谱面，请重新创建房间。", _settingsPanel.transform,
                730, 410, 582, 44, 12, Muted, TextAnchor.UpperLeft);
            Copy("对局模式", _settingsPanel.transform, 730, 458, 582, 24, 14, Muted);
            _modeButtons[true] = Click("同步模式", _settingsPanel.transform, 730, 484, 150, 44, () => SelectMode(true));
            _modeButtons[false] = Click("竞速模式", _settingsPanel.transform, 904, 484, 150, 44, () => SelectMode(false));
            // ColorTint would repaint these on hover/exit and drop the selected colour.
            _modeButtons[true].transition = Selectable.Transition.None;
            _modeButtons[false].transition = Selectable.Transition.None;
            Copy("同步：强制无敌；竞速：使用各自的 No Fail 设置", _settingsPanel.transform,
                730, 536, 582, 24, 12, Muted, TextAnchor.UpperLeft);
            _settingsStatus = Copy("", _settingsPanel.transform, 730, 584, 582, 46, 14, Muted, TextAnchor.UpperLeft);
            Click("保存设置", _settingsPanel.transform, 1084, 700, 254, 58, SaveRoomSettings, true);
            Click("取消", _settingsPanel.transform, 880, 700, 160, 58, CloseRoomSettings);
            _settingsPanel.SetActive(false);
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
                var label = item.Value.GetComponentInChildren<Text>();
                if (label != null) label.color = item.Key == _pendingSyncMode ? Accent : Ink;
            }
        }

        private void TogglePublic()
        {
            _pendingPublic = !_pendingPublic;
            RefreshPublicButton();
        }

        private void RefreshPublicButton()
        {
            if (_settingsPublic == null) return;
            _settingsPublic.targetGraphic.color = _pendingPublic ? ActionColor : ControlColor;
            var label = _settingsPublic.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.text = _pendingPublic ? "公开房间 · 已开启" : "公开房间 · 已关闭";
                label.color = _pendingPublic ? Accent : Ink;
            }
            if (_editPassword != null) _editPassword.interactable = !_pendingPublic;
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
            var label = _createPublic.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.text = _createIsPublic ? "公开房间 · 已开启" : "公开房间 · 已关闭";
                label.color = _createIsPublic ? Accent : Ink;
            }
            if (_createPassword != null) _createPassword.interactable = !_createIsPublic;
            if (_createPasswordHint != null)
            {
                _createPasswordHint.text = _createIsPublic
                    ? "公开房间：密码框已停用，任何人都能加入。"
                    : "已关闭公开：填写密码后，加入房间需要输入密码。";
            }
        }

        private void OpenRoomSettings()
        {
            var service = RoomService.Instance;
            var room = service == null ? null : service.CurrentRoom;
            if (_settingsPanel == null || room == null || !room.IsHost || service.Busy) return;
            _editName.text = room.Name ?? "";
            _editDescription.text = room.Description ?? "";
            _editPassword.text = "";
            _editCap.text = room.MaxPlayers.ToString();
            Display(_settingsChartPath, service.LocalChartPath ?? "");
            Display(_settingsChartTitle, string.IsNullOrWhiteSpace(room.ChartTitle) ? "未命名谱面" : room.ChartTitle);
            Display(_settingsChartArtist, string.IsNullOrWhiteSpace(room.ChartArtist) ? "未知艺术家" : room.ChartArtist);
            _pendingSyncMode = room.SyncMode;
            _pendingPublic = !room.HasPassword;
            RefreshModeButtons();
            RefreshPublicButton();
            Display(_settingsPasswordHint, room.HasPassword
                ? "当前：需要密码 · 密码留空表示不修改"
                : "当前：公开房间 · 填写密码即可开启保护");
            _settingsStatus.color = Muted;
            Display(_settingsStatus, "");
            ShowPanel(_settingsPanel, true);
        }

        private void CloseRoomSettings()
        {
            if (_settingsPanel != null) ShowPanel(_settingsPanel, false);
        }

        private void SaveRoomSettings()
        {
            var service = RoomService.Instance;
            var room = service == null ? null : service.CurrentRoom;
            if (room == null || !room.IsHost) return;
            if (service.Busy)
            {
                _settingsStatus.color = Alert;
                Display(_settingsStatus, "房间正在处理其他操作，请稍候再保存。");
                return;
            }
            // null keeps the stored password, "" clears it. An empty field must never silently
            // publish a protected room, so it only counts as "keep" when a password already exists.
            string password;
            if (_pendingPublic) password = "";
            else if (!string.IsNullOrEmpty(_editPassword.text)) password = _editPassword.text;
            else if (room.HasPassword) password = null;
            else
            {
                _settingsStatus.color = Alert;
                Display(_settingsStatus, "请填写密码，或把房间设为公开。");
                return;
            }
            int capacity;
            if (!int.TryParse(_editCap.text, out capacity)) capacity = 0;
            var settings = new RoomSettings
            {
                Name = _editName.text,
                Description = _editDescription.text,
                Password = password,
                MaxPlayers = capacity,
                SyncMode = _pendingSyncMode
            };
            if (!service.UpdateRoom(settings))
            {
                _settingsStatus.color = Alert;
                Display(_settingsStatus, string.IsNullOrEmpty(service.Error) ? "保存失败。" : service.Error);
                return;
            }
            CloseRoomSettings();
            SetStatus("房间设置已保存。");
        }

        private GameObject BuildPasswordDialog()
        {
            var shade = Surface("PasswordShade", _pageHost, ShellColor, 0, 0, 1380, 852).gameObject;
            shade.GetComponent<Image>().raycastTarget = true;
            Surface("PasswordCard", shade.transform, ShellColor, 386, 204, 580, 250);
            Copy("房间需要密码", shade.transform, 430, 232, 490, 42, 22, Ink, TextAnchor.MiddleCenter, true);
            _joinPassword = Field("JoinPassword", shade.transform, 432, 290, 488, 52, "输入房间密码", "", 64, InputField.ContentType.Password);
            Click("取消", shade.transform, 432, 362, 180, 50, ClosePassword);
            Click("加入", shade.transform, 740, 362, 180, 50, JoinPasswordRoom, true);
            shade.SetActive(false);
            return shade;
        }
    }
}
