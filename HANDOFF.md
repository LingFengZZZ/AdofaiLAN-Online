# AdofaiLANOnline 开发与验收交接

> 交接对象：下一位接手开发/验收的人。
> 本文把「代码存在」「构建通过」「实机跑过」「双端联机验证过」四种状态分开写，不把没做过的事说成通过。
> 2026-12-17 更新。第 5、6、10、11、12、13 节保留旧版验收记录，本版验证见第 14 节。

## 1. 结论速览

| 项 | 值 |
|---|---|
| 版本 | **0.5.1**（`src/AdofaiLANOnline/Info.json`） |
| 协议魔数 | `AL28`（16 位大端长度前缀 + JSON，单帧上限 16384 字节） |
| 发行包 | `dist/AdofaiLANOnline-0.5.1.zip`（本轮构建更新） |
| 历史安装位置（本轮未安装） | `E:\Steam\Steam\steamapps\common\A Dance of Fire and Ice\Mods\AdofaiLANOnline` |
| 当前 DLL SHA-256 | `E99268F9FF31D9E1B383EDBD0D1B6D9933912AD96DDDFC8E1DC89CC1484D2CF9` |
| 构建 | `dotnet build -t:Rebuild` + PowerShell 打包，0 警告、0 错误 |
| 工作区 | `G:\SystemFiles\Desktop1\AdofaiLAN Online` |

**一句话状态**：核心链路（建房 → 谱面同步 → 准备 → 游玩 → 完赛结算 → 返回房间）在单机上跑通并有截图与日志；**双端联机的实时数据、结算、竞速模式仍未做过真实双机实测**。

## 2. 环境、构建与安装

- 游戏：`E:\Steam\Steam\steamapps\common\A Dance of Fire and Ice`（Unity 2021 / Mono）
- 目标框架：`net48`；依赖 `src/libs/0Harmony.dll`、`src/libs/UnityModManager.dll`（见 `src/libs/README.md`）
- 构建：`bash ./build.sh`（打包）/ `bash ./build.sh install`（打包 + 覆盖安装 + 清 `*.cache`）
- 版本号唯一真源是 `Info.json`；`build.sh` 从它读版本决定 zip 名，**改版本只改这里**。当前源码为 0.5.1。
- 每次改动后构建到 dist 并核对 ZIP。仅在用户要求时安装。

## 3. 代码地图

| 关注点 | 文件 |
|---|---|
| UMM 入口、Harmony 安装、组件挂载 | `Plugin.cs`、`ModSettings.cs` |
| 房间服务端 / 客户端 / 帧编解码 | `LanServer.cs`、`LanClient.cs`、`Wire.cs`、`WireResults.cs` |
| 房间生命周期与成员状态 | `RoomService.cs`、`RoomModels.cs`、`RoomConnection.cs` |
| 房主改设置的校验链 | `RoomServiceSettings.cs`、`LanServerSettings.cs` |
| 大厅 / 房间页 / 创建页 / 加入页 | `LobbyUI.cs`（`Build*` 系列）、`LobbyLayout.cs`（`Refresh*`、转场、页面切换） |
| 共享样式与控件工厂 | `LobbyWidgets.cs`（色板、圆角、`Fill/Copy/Click/ClickSurface/Field/Surface`） |
| 结算页 / 等待页 / 完赛倒计时 | `LobbyResults.cs`、`LanRuntimeResults.cs`、`RoundResult.cs`、`LanServerResults.cs`、`RoomServiceResults.cs` |
| 谱面下载、装载、哈希校验 | `ChartSync.cs`、`ChartPackage.cs`、`ChartDrop.cs`、`ChartSelection.cs` |
| 排行榜与采样 | `AccuracySampler.cs`、`AccuracyLeaderboard.cs`、`AccuracySnapshot.cs` |
| 进度同步 / 开局放行 / 原版退场拦截 | `ProgressSync.cs`、`ReadyGate.cs` |
| 缓动 | `UiMotion.cs`（`Ease` = InOutQuint，面板 0.22s、页面 0.28s） |
| 临时巡览截图（**发布前处理**） | `UiTour.cs`，环境变量 `LAN_UI_TOUR=1` 时挂载 |

## 4. 已实现功能（按模块）

### 4.1 大厅与房间

- 大厅：昵称、保存昵称、创建房间、添加房间、房间列表、一起玩卡片、返回游戏。
- 创建页：房间名 / 简介 / 密码 + 公开开关 / 监听端口 / 人数上限 / 谱面拖放或手填路径。
- 房间页：房间资料卡、当前谱面卡、判定与模式卡（宽判 / 标判 / 严判 + 对局模式副标题）、玩家列表、载入谱面、退出房间、房主「高级设置」。
- 房主「高级设置」复用创建表单，可换谱和修改房间信息。密码三态保留，监听端口固定。
- 人数上限不得低于当前人数（服务端 `LanServer.UpdateSettings` 拒绝）；保存走 `UpdateRoom → Publish()`，只改元数据，成员不掉线。

### 4.2 谱面

- 房主选 `.adofai`（按钮浏览、拖入窗口、手填路径三种方式）。
- 成员加入时若谱面哈希不匹配会自动下载并装入临时包，加载用 `scrController.LoadCustomLevel`。

### 4.3 对局模式（房间级）

- `room` 消息携带 `syncMode`；客户端缺省按 `true`（同步）处理，兼容旧包。
- 同步：`ChartSync` 设 `GCS.useNoFail = true`，全员无敌。
- 竞速：沿用各自本机 `GCS.useNoFail`；退出谱面时按捕获值还原。
- 模式只在「高级设置」里由房主改，房间页只读展示。

### 4.4 排行榜 / 结算 / 返回

- 排行榜：左侧透明文字列表，X 准确率 + 七档计数（PerfectMinus/XPerfect/PerfectPlus 合并为正中档），可拖动、可滚轮。
- 完赛：`CheckFinish` 提交成绩 → 5 秒倒计时「N 秒后进入结算」→ `ADOBase.conductor.song.Stop()` 停音乐 → 官方加载器回 `scnLevelSelect` → 再开大厅显示结算或等待页。
- 结算门槛：本轮在册玩家全部提交完成成绩；**失败/撞死不等于完成**，其余人进入等待页，等待页提供「离开房间」。
- 排序：X 准确率降序 → XPerfect 降序 → 昵称；缺失字段显示 `--`。
- 「返回房间」只影响点击者本机；房主「结束游戏」让全员回房间并丢弃本局结算。
- `ReadyGate` 在联机场景里拦截原版 `Won_Update` 的退场输入、`QuitToMainMenu`、`PortalTravelAction`，避免落回官方选关页。

### 4.5 UI 体系（0.2.16 / 0.2.17 定稿）

- 结构：壁纸 → `Veil`（压暗层）→ shell → 页面 → 表单 / 卡片。
- 透明度沿用 0.50；分段配色：shell `0.02/0.03/0.05`、card `0.16/0.18/0.24`、control `0.11/0.125/0.17`、field `0.03/0.035/0.055`（输入框凹陷）、action `0.20/0.45/0.78`；文字 `Ink 0.95/0.965/0.985`、`Muted 0.62/0.68/0.78`、`Accent 0.50/0.82/1.0`、`Alert 1.0/0.62/0.55`；遮罩 `ScrimColor` alpha 1.0。
- 圆角：卡片 `CardCorner = 22`、控件 `ControlCorner = 12`。
- 动效：页面切换位移 + 1% 缩放；表单之间 ±86 / ±10 位移；所有浮层（设置、密码框、结算/等待）统一走 `ShowPanel` 淡入淡出 0.22s。
- 版式基线：卡片 y=164 / 高 500，页内左右卡 `42/640` 与 `704/634`，右下按钮行 y=700，按钮右缘 1338。

## 5. 验证证据

### 5.1 真正跑过的

- `bash ./build.sh install`：0 warning / 0 error，zip 与安装目录一致。
- 单机巡览（`LAN_UI_TOUR`）自动打开大厅 → 建房（谱面 `E:\ADOFAI\ADOFAI谱面\plum_terrasphere\main.adofai`）→ 房间页 → 更多设置 → 取消 → 返回大厅 → 创建页，截图见 [.ui-shots/0.2.17](.ui-shots/0.2.17)。
- `Player.log` / UMM 日志确认 Mod 加载、版本读取、进入大厅、无异常栈。
- 本机回环测试（早前用 net48 控制台 + `Newtonsoft.Json` 13.0.3 跑通）：改名/简介/人数上限/密码标记能到达成员；人数超限被拒；改密码后空密码加入被拒、正确密码可加入。
- 单人模拟开局 → Won → 退场拦截 → 结算页 → 返回房间，房间保留（**模拟成绩，不是真实游玩**）。

### 5.2 只有静态/构建验证

- 竞速模式是否真的不无敌（需要双机 + 真实谱面）。
- `syncMode` 双端同步（只做了代码路径核对与单机回环）。
- 结算页 / 等待页 / 游戏内 IMGUI 按钮的视觉（本轮未重拍）。
- 创建页在本轮对齐改动后的视觉（改动已编译，**截图未取得**）。

### 5.3 明确没做

- 真实双机联机的准确率/判定实时同步、全员结算、断线重连。
- 跨网段（VPN）链路、丢包与超时处理。
- macOS / Linux。

## 6. 本轮未提交验证的改动（0.2.17 之后，工作区已 commit）

创建页对齐「更多设置」面板的同一套版式基线：

- 卡片 `y=178/高530` → `y=164/高500`；按钮行 `555` → `536`（绝对 700）。
- 房间名 / 简介 / 密码三处补 14px 字段标签（原来只有 placeholder，填入后失去语义）：`(26,62)`、`(26,148)`、`(26,284)`，字段下移到 `88 / 174 / 310`。
- 密码旁新增「公开房间 · 已开启/已关闭」开关（`(426,310,188,48)`），开启时密码框 `interactable=false`，下方 13px 状态说明；`CreateRoom` 用 `_createIsPublic ? "" : 密码`。
- 谱面路径字段宽 608 → 582（右内边距回到 26），`_pathText` 同步收窄、字号 14 → 13。
- 谱面拖放区改用 `FieldColor` 凹陷底、提示文字 19 白 → 17 `Muted`，长说明 14 → 13。

**状态**：编译通过、已安装；截图未取得（巡览脚本启动后进程未存活到抓帧，需先解决启动方式，见 §8）。

## 7. 已知问题与待办

1. **创建页截图待补**：改完后没有实机截图确认，`.ui-shots/0.2.17/04-create.png` 仍是旧布局，README 已暂时不引用它。
2. **`UiTour.cs` 在版本库里**：`LAN_UI_TOUR` 未设时不会挂载，对玩家无影响；若不想发布带巡览代码的包，删文件 + 去掉 `AdofaiLANOnline.csproj` 里 `UnityEngine.ScreenCaptureModule` 引用 + `Plugin.cs` 的挂载行，再重建。
3. **结算页 / 等待页视觉未重拍**，只有逻辑验证。
4. **竞速模式**未做双机实测。
5. `AccuracySampler._unsupported` 一旦置位会在整个进程禁用准确率（未修）。
6. 设置面板按钮下方留白偏大，与创建页刻意保持一致，未修。
7. 0.4.0 已将设置改成独立页面。实机需确认返回和取消不会退出房间。
8. `dist/AdofaiLANOnline/` 里会残留 `UnityEngine.ScreenCaptureModule.dll`（不进 zip，仅构建目录）。

## 8. 下一任接手第一步

1. `git log --oneline` 确认基线，`bash ./build.sh install` 复现构建。
2. 解决「启动游戏后抓不到帧」：用 `cmd /c start` 或独立 job 启动（前台 `&` 会随 shell 退出被回收），再跑一次巡览补创建页截图。
3. 双机验收按 §5.3 的顺序做：先竞速模式不无敌，再准确率/判定实时同步，最后全员结算与「返回房间」。
4. 每轮实机验证后关闭游戏进程，清理 `obj/bin/*.cache` 与临时截图目录。

## 9. 不要误判的事项

- 构建通过 ≠ 界面或联机逻辑验收。
- UMM 显示 `Active`、能进大厅 ≠ 已验证排行榜或结算。
- 单人模拟 Won 的成绩 ≠ 真实游玩成绩。
- 同步模式下最后一个方块自动结算 = 原版 No Fail 的机制（`scrPlayer.Die()` → `noFailInfiniteMargin = true; Hit(null);`），不是结算 bug。
- 换谱必须走 chartChanged，常规 room 消息仍校验谱面哈希。
- 透明面板是全屏遮罩，动画只做 alpha 不做缩放，否则会露边。

## 10. 2026-12-12 UI 重构状态

当时源码版本为 **0.3.2**。版本采用 `0.大版本.小版本`：大版本用于较大代码更新或严重 Bug 修复，小版本用于维护补丁或小功能。本次全界面半透明视觉调整属于维护补丁，协议魔数仍为 `AL26`。

本轮修改范围限制在 Mod 自有界面构建代码，涉及 `LobbyWidgets.cs`、`LobbyUI.cs`、`LobbyLayout.cs`、`LobbyResults.cs`、`AccuracyLeaderboard.cs`、`ModSettings.cs`。未修改原版大厅、选关页、谱面 UI、原版 HUD 或其他 Mod UI。网络协议、房间服务、谱面同步、准备与结算状态逻辑保持原样。

完成内容包括：深海蓝高对比色板与卡片描边、统一控件尺寸和字号、重新布局大厅和房间表单、整理房间详情与成员列表、更新密码弹窗和结算页、为游戏内排行榜增加暗色面板和拖动提示、整理 UMM 设置面板。维护补丁统一按钮圆角为 10px 和 0.82 透明度；页面框架 0.58、卡片 0.68、输入框 0.52、遮罩 0.46，所有主面板和 UMM 面板为半透明。

验证状态：本轮构建和 `dist/AdofaiLANOnline-0.3.2.zip` 打包通过，0 warning / 0 error。尚未实机检查 UI 截图、不同分辨率布局、输入交互和游戏内 IMGUI 显示。未安装到游戏目录。

源码回滚副本：`.ui-animation-backup-20261212/`。本轮临时构建目录：`.ui-animation-build/`。

## 11. 0.4.0 / AL27（2026-12-13）

- Page.Settings 与 Page.Create 共用 BuildCreateForm、OpenEditor、SubmitEditor、浏览与拖放。设置页预填现有值，保存成功或取消返回房间。背景按灰度加载，普通按钮和卡片降低透明度，下载条使用 8px 高的圆弧轨道及填充。
- 房主在全员回房、无进行中的传输时换谱。RoomService 在后台打包，LanServer 在锁内检查状态并编码成功后再提交。成员从 chartChanged 接收新清单，复用入房下载和双哈希校验，全员确认安装前禁止开局。回合编号与对局占用分开判断。旧 AL26 客户端需升级。
- 发行包 SHA-256 为 16154F09E7C7574188A97DE0FCE976273A425BB069FBAC199204717BA9BC28D9。三个归档条目逐一与 dist 构建文件比对一致。回滚副本为项目根目录 .backup-before-0.4.0.zip。
- 本机回环以实际房间和传输源码运行，替代日志和目录配置，使用最小测试谱。建房、加入、首次安装、缺资源回退、换谱、对局中拒绝换谱、结束后换回和第二局启动均通过。未安装，未实测 Unity UI 或双机游玩。

## 12. 0.4.1 / AL27（2026-12-13）

- ChartSelection.TryRead 允许预览解析失败时使用文件名。ChartPackage.References 在打包和安装两端采用相同的处理，解析失败只传原谱，缺失的媒体跳过。保留本地路径、大小、归档条目与哈希校验。双方需更新才能使用该兼容行为。
- 壁纸读取保留 RGB。深色框架、卡片、输入框和按钮背景的 alpha 分别为 0.38、0.50、0.56、0.66。排行榜和 UMM 控件共用配色。未修改游戏原版 UI。
- 构建 0 警告、0 错误。ZIP SHA-256 为 A16C2BC567DE2B0E26D18B87D471734C429128CB6DB3A6FCAB56F189799A5476，三个条目均与构建目录逐文件核对。
- 本机回环使用房间和传输源码，替代日志及下载目录配置。非 UTF-8、缺 settings、截断 JSON、缺音频、含媒体引用五种测试谱均逐字节一致，媒体测试文件与作者信息也已核对。未安装到游戏，尚未验证实机显示、实际游玩或双机联机。

## 13. 0.5.0 / AL28（2026-12-15）

- 新增房主转让：高级设置新增成员下拉菜单和转让按钮；协议增加 prepareHost、hostListening、moveRoom、moveReady、abortMove 握手，新房主接管监听，其他成员自动重连。保留房间信息、密码、谱面、判断和对局模式；原房主退出不会解散房间。
- 新增观战模式：房间页顶部开关，观战成员昵称旁显示程序绘制的眼睛图标；对局中进入实时数据观战页，显示玩家状态、进度、准确率和最终结算；观战成员不参与准备、进度/准确率、完赛门槛和排名。
- 房间页删除右侧重复「退出房间」，保留左侧「返回大厅」；高级设置移到原位置；大厅昵称自动保存，删除保存按钮。
- 构建 0 警告、0 错误。ZIP 为 `dist/AdofaiLANOnline-0.5.0.zip`，DLL SHA-256 为 `7F2C01E16E4204BA54C1894880CD99F8209A1A37D09B4C29963CC79EE5698EE5`，ZIP SHA-256 为 `0F40BA4E9FD3546EF028C36E90397008709CD49F8F6BA75E79ACF4DF8875F7B2`。
- 本机回环验证了转让后原房主退出仍可加入新成员、密码房转让后密码仍有效、房主观战、观战者不计入结算，以及 3 客户端转移和开局流程。尚未实机验证 GUI 排版、下拉菜单、眼睛图标和真实双机联机。

## 14. 0.5.1 UI 边缘与进度条清晰度（2026-12-17）

- `LobbyWidgets.BuildRounded` 改为 4 倍分辨率生成、mipmap + 三线性过滤；卡片/控件/胶囊分别使用 256/192/64 纹理，保持原圆角半径和 UI 尺寸。
- 移除 `Outline` 组件，避免缩放时重复顶点描边造成重影或发虚；进度条使用独立高分辨率胶囊贴图，两端保持圆弧。
- `CanvasScaler` 改为 `ScreenMatchMode.Expand`，`LayoutShell` 不再对 `_layout` 做第二次非整数缩放，主外壳固定为 1440×900。
- `ModSettings.BuildRounded` 同步使用 4×4 超采样生成 IMGUI 圆角贴图。
- 构建 0 警告、0 错误。发行包 `dist/AdofaiLANOnline-0.5.1.zip`，DLL SHA-256 为 `E99268F9FF31D9E1B383EDBD0D1B6D9933912AD96DDDFC8E1DC89CC1484D2CF9`，ZIP SHA-256 为 `8660E608F4BA04E0FE9A136E295A6C9032773A40895C5BC307BC2E87C049E8BB`。
- 本轮仅做源码构建和包校验；尚未完成 1366×768 / 1920×1080 / 2560×1440 与 Windows 缩放 125%/150% 的实机截图验收。
