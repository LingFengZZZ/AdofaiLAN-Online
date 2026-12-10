# AdofaiLANOnline 开发与验收交接

> 本文用于把当前代码状态交接给后续开发/验收人员。它区分“代码存在”“静态/构建验证”和“真实联机实测”，不把未执行的测试描述为通过。

## 1. 项目与当前产物

- 工作区：`G:\\SystemFiles\\Desktop1\\AdofaiLAN Online`
- 游戏：`E:\\Steam\\Steam\\steamapps\\common\\A Dance of Fire and Ice`
- 当前 Mod 版本：**0.2.16**（AL26 房间协议，含完赛结算消息与房间设置）
- 发行包：[AdofaiLANOnline-0.2.16.zip](dist/AdofaiLANOnline-0.2.16.zip)
- 安装位置：`E:\\Steam\\Steam\\steamapps\\common\\A Dance of Fire and Ice\\Mods\\AdofaiLANOnline`
- 重新构建并安装：从项目根目录运行 `bash ./build.sh install`。构建脚本会从 `Info.json` 读取版本号、重建 DLL、打包 zip，并覆盖安装目录中对应 DLL/清单/壁纸；更新前应先递增版本号，避免覆盖历史包。

## 2. 目标功能状态

### 已实现的排行榜

- 局域网谱面中绘制透明/无面板边框的文字排行榜，位置初始在屏幕左侧；玩家名、X 准确率和七档命中数分行显示。
- 鼠标左键可拖动排行榜；在排行榜可滚动区域内滚轮调整计数行滚动位置；坐标受屏幕边界约束。
- 排序按 X 准确率降序；相同时按玩家名确定性排序。没有样本的玩家使用负分作为排序哨兵并显示占位符。
- 七档显示顺序/颜色：TooEarly（紫）、VeryEarly（红）、EarlyPerfect（黄绿）、Perfect 区（绿，合并 PerfectMinus + XPerfect + PerfectPlus）、LatePerfect（黄绿）、VeryLate（红）、TooLate（紫）。
- 主要实现位置：
  - [AccuracyLeaderboard.cs](src/AdofaiLANOnline/AccuracyLeaderboard.cs)：颜色、排名、面板绘制、拖动和滚轮。
  - [AccuracySampler.cs](src/AdofaiLANOnline/AccuracySampler.cs)：读取原版游戏 tracker 的 X 准确率和判定计数。
  - [AccuracySnapshot.cs](src/AdofaiLANOnline/AccuracySnapshot.cs)：不可变快照与 7 个计数值。
  - [LanRuntime.cs](src/AdofaiLANOnline/LanRuntime.cs)：按运行时状态采样，送给排行榜并调用房间同步。

### 原版数据与同步路径

1. 仅当前 LAN `scnGame`、图表加载完成、非练习/自动模式、游戏状态允许时读取原版 player-one `marginTracker.percentXAcc`。
2. X 准确率从 0..1 转成百分数 0..100；渲染时用原版 `RDUtils.XAccuracyToString` 格式化。
3. 七档计数由原版 `GetHits(HitMargin...)` 提取，PerfectMinus/XPerfect/PerfectPlus 合并为正中档。
4. `LanRuntime.PublishAccuracy` 大约每 0.2 秒采样；只有与上一快照不同才发送。
5. `RoomService.SendAccuracy`、`Wire.AccuracyMessage/TryAccuracy`、服务端 relay 和 `AccuracyReceived` 将快照广播至房间。服务端按当前 round 校验，并有每客户端约 100ms 的节流。

代码位置：
- [LanRuntime.cs:137–154](src/AdofaiLANOnline/LanRuntime.cs#L137-L154)
- [RoomService.cs:290–297](src/AdofaiLANOnline/RoomService.cs#L290-L297)
- [RoomService.cs:445–458](src/AdofaiLANOnline/RoomService.cs#L445-L458)（如行号变动，以 `AcceptAccuracy` 为准）
- [Wire.cs](src/AdofaiLANOnline/Wire.cs)
- [LanServer.cs](src/AdofaiLANOnline/LanServer.cs)

### 房主结束当前局

- 用户确认的行为是“结束谱面，不结束房间”，且回答确认全体当前对局成员都回到房间。
- 房主按钮调用 `RoomService.EndRound()`；服务端清空本轮 ready/playing 状态、保留房间成员/连接并广播 round-tagged `end` 消息；各客户端接受后清理自己的 chart 并使用原版加载器返回房间。
- 成员自己的「退出房间」「退出到房间」行为尚未明确，仍显示 `（待补充：…）`，不应擅自补成断开或单人退出动作。
- AL26 与版本在 [Wire.cs](src/AdofaiLANOnline/Wire.cs) / [Info.json](src/AdofaiLANOnline/Info.json)。双方需使用相同 0.2.9，旧 AL25/0.2.7 不兼容。

## 3. 验证证据与明确边界

### 已取得的证据

- 最终 `dotnet build src/AdofaiLANOnline/AdofaiLANOnline.csproj -t:Rebuild -v q --nologo`：**0 warning / 0 error**。
- 原版 X 准确率 sampler 针对已安装游戏程序集的独立 net48 编译检查：曾通过，**0 warning / 0 error**。
- 0.2.4 `Player.log` 确认 UMM 读取 `Info.json`、`Version '0.2.4'. Loading.`、Mod `Active.`，之后日志出现“原版黑屏转场完成，已进入联机大厅”。
- 0.2.4 zip CRC/integrity 检查通过，内容包括 DLL/Info.json/wallpaper；安装 DLL、清单、壁纸 SHA-256 与构建目录一致。此前校验的 DLL SHA-256：`c25bbafd7776dd378bc95fc3e099a4451c9fdf5c3de56733cc0c8be528163940`。
- 曾直接查看过真实游戏内谱面截图：左侧排行榜显示玩家名及七色计数行、没有可见背景面板。但当时处于极低谱面进度/准备初段，准确率格为占位符、计数为 0；这不是实时 accuracy 更新或判定计数变化的验收。

### 尚未完成的实测（不得报告为通过）

- Ready 后原版 X 准确率是否从占位符更新，以及准确率格式/排名是否随游玩动态变化。
- 实际击中后七档计数是否增加、颜色和计数是否稳定对应正确档位。
- 鼠标拖动与边界夹紧、滚轮滚动和多行裁剪的实际交互。
- 两个 0.2.6 客户端间 X/七档数据实时同步。
- AL25 `end` 消息的双端现场验证：结束本局后两边回到房间、房间连接保留、可以再次开局。

- **画面与双端验收仍待完成。**0.2.7 已在本机通过自动化开局与返回房间检查，验证范围见下文。

## 4. 后续验收操作清单

### 单客户端排行榜检查

1. 用户先把 ADOFAI 放到前台，确认正在运行 0.2.7。
2. 创建房间并选取已读入的本机谱面；开始当前谱面并点击游戏内「准备」，使 host-ready gate 放行。
3. 在真实游玩阶段截图：记录排行榜是否仍在左侧、准确率是否由占位符更新、七档是否因命中变化。
4. 在排行榜内部拖动至不同屏幕位置，检查是否夹在视口边界；对超过视口的多人列表滚动滚轮。
5. 结束谱面或正常退出测试房间；保留日志与截图作为验收件，不把本地显示替代联机证据。

### 双端数据/结束局检查

1. 同一 LAN/VPN 上使用两台装有 UMM 的 ADOFAI，双方均使用 AdofaiLANOnline 0.2.9 / AL26。
2. Host 创建房间；Client 加入并完成自动下载/安装；Host 开局，两侧分别准备。
5. 双端结算验收：两边均完赛后都进入结算页，查看双方 X 准确率、XPerfect 和七档判定；在成员端点「返回房间」，确认仅该成员离开当前对局且双方仍在房间，房主随后返回也不触发官方选谱场景。

## 5. 不要误判的事项

- 构建通过不等于 GUI/游戏运行时功能全部验收。
- UMM `Active` 和进入 Mod 大厅不等于已经进入谱面或验证排行榜交互。
- 约 0.07% 谱面进度时出现占位符，不足以证实 accuracy sampler 失效；需要进入采样允许的实时游玩状态再查。
- 单机本地显示不验证远端 relay、round 校验、断线状态或 AL26 全员完赛结算逻辑。
- 没有新建自动化或双端测试工程；当前仓库 glob 未发现 `tests`/`*.sln` 测试套件。

## 6. 当前工作区状态

- 版本与协议魔数：0.2.9 / AL26。
- 0.2.9 `dotnet build ... -t:Rebuild`：0 warning / 0 error；发行 ZIP 完整性检查通过，包含 DLL/Info.json/wallpaper2。
- 构建目录、安装目录和 ZIP 内 DLL SHA-256 相同：`7d64f5546d2d91b26335019bda1700428a449b27e6d24d6e17c37631d7d8fcba`。
- 最终安装包：[dist/AdofaiLANOnline-0.2.9.zip](dist/AdofaiLANOnline-0.2.9.zip)；已安装到 E 盘游戏 Mod 目录。
- 完赛跳选谱修复：联机谱面在原版 `Won_Update` 期间禁用原版退场输入；使用独立 `finish` 消息按 round 收集每位参与者的最终准确率、七档数和 XPerfect。
- 所有开局在册玩家均提交完成成绩后，房主广播统一排序结算页；准确率降序、同率时 XPerfect 降序、仍同率时按昵称排序。提前返回的玩家本机先回房间，不影响其他人；房间状态标记本局尚未结束，防止再次开局。断线成员从完成集合和 roster 移除后再检查门槛。
- 结算页属于房间 UI，同屏显示昵称、准确率、XPerfect 和七档分布；数据缺失用 `--`。按钮和 Esc 共用仅本机返回流程。
- **0.2.9 移除"结算后驻留 scnGame"的设计**：点「返回房间」、等待页断线、成员「退出房间/退出到房间」都统一用原版加载器回到 `scnLevelSelect` 并重新打开大厅房间页。这样下一轮开局仍走已验证的"选关页 → scnGame"路径，不再依赖同场景重载。
- **完赛后 5 秒倒计时**：`CheckFinish` 提交成绩后，用原版 `scrUIController` 的画布和 `txtCongrats` 字体显示"X 秒后进入结算"，到点后用官方加载器退出谱面，再在选关场景上打开结算页或等待页。
- **退出谱面前停止谱面音乐**：倒计时结束时调用 `ADOBase.conductor.song.Stop()`，解决音乐长于谱面时回房间仍在播放的问题。
- **结算页不再驻留谱面场景**：结算数据先缓存，等官方转场回到大厅后再显示；倒计时期间收到结算也只缓存，不打断退出。
- **诊断日志**：完赛瞬间记录 `currFloor.seqID`、`listFloors.Count`、`currentSeqID`、`useNoFail`，用于定位"最后一个方块被跳过"的报告，尚未取得实跑日志。
- 结算/等待期间按 Esc 不再弹原版暂停菜单（避免其 Quit 项绕过转场直接落回选关页）；房间页改用界面按钮离开。
- **UMM 快捷入口（0.2.11）**：UMM 设置面板新增「打开联机大厅界面」按钮，调用 `LobbyUI.OpenFromMenu()` 直接打开大厅，不必走到白色水晶旁的传送门。
- **更多设置遮罩修正**：设置面板改挂到 `_pageHost` 并铺满不透明底色，不再继承房间页的 CanvasGroup（0.2.10 时底部的判定按钮与「载入谱面」会透出来）；房间消失时自动关闭。
- 界面截图验收：[.ui-shots/0.2.17](.ui-shots/0.2.17) 4 张（大厅主页、房主房间页、更多设置、创建房间），由临时 `LAN_UI_TOUR` 巡览用 `ScreenCapture` 自动拍摄，验收后临时代码已删除（截图时点需在每次 `Shot` 后空两帧，否则同一帧内点击会污染上一张）。旧图见 [.ui-shots](.ui-shots) 下 5 张。
- 房主「更多设置」（0.2.10）：房间页谱面卡片内新增仅房主可见的「更多设置」按钮，打开后复用创建房间的左右卡片布局与控件风格，可改房间名、简介、密码、人数上限、谱面标题与作者（谱面标题/作者自 0.2.17 起为只读）；监听端口与谱面文件不在其中（谱面只读并提示需重建房间）。保存走 `RoomService.UpdateRoom → LanServer.UpdateSettings`，只改元数据后 `Publish()`，谱面哈希不变，成员不会被踢线；人数上限不得低于当前人数。
- 等待页新增「离开房间」按钮，作为"有人永不完成"时的唯一出口。
- 结算广播的帧编码失败会记日志并保持未结算，而不是在房间锁内抛异常拆连接。
- 房主「结束游戏」按约定直接结束本轮：服务端清空本轮完成集合与结算数据，所有参与者收到 `end` 后回到房间，本局结算不再展示。
- 自动验收日志记录（0.2.8 时构建）：本机模拟单人开局、胜利、原版返回输入拦截、结算显示、XPerfect 排序/七档结构，以及点击返回后房间保留。该测试模拟 Won 状态和成绩，**不是实际游玩胜利或双端测试**。
- 0.2.9 的返回路径改动**尚未做游戏内运行验证**，仅通过编译与打包校验。
- **0.2.13**：设置面板卡片高度 530→570、按钮下移到 680，底部留白与创建页接近；新增 UMM 开关「联机谱面强制无敌（No Fail）」，默认保持开启（行为与 0.2.12 一致），关闭后 `ChartSync` 使用玩家自己的 `GCS.useNoFail`，并在退出谱面时按捕获值还原。
- **0.2.17 房间设置按创建房间逻辑重做 + 配色分层**：面板字段、顺序、控件和间距与创建页一致（名称/描述/密码/人数上限），并给每个字段单独加了标签——设置面板是预填状态，placeholder 会被值遮住，此前打开后四个字段都没有标签。密码改成三态：`null` 保持、`""` 取消、其他值设置，另加「公开房间」开关，避免只改人数就把房间静默变公开。谱面标题/作者改回只读展示（真实来源是建房时解析的 `.adofai`，此前当成可编辑文本写回，房间显示与实际谱面脱节）：`RoomSettings` 去掉 `ChartTitle/ChartArtist`，`LanServer.UpdateSettings` 不再写 `_title/_artist`，`RoomService.UpdateRoom` 只校验名/简介/密码/人数与对局模式。房间页判定卡标题改「判定与模式」，判定按钮下新增「对局模式 · 同步（强制无敌）/竞速（各自 No Fail）」，不再把模式塞进判定副标题。配色：壁纸是彩色星云，同一组半透明颜色在亮处发白、暗处发蓝，故在壁纸与界面之间加一层 `VeilColor` 压暗；面板透明度仍沿用 0.50，颜色改中性深蓝灰并分层——shell `0.02/0.03/0.05`、card `0.16/0.18/0.24`、control `0.11/0.125/0.17`、field `0.03/0.035/0.055`、action `0.20/0.45/0.78`，输入框单独用 `FieldColor` 形成凹陷；文字 `Ink 0.95/0.965/0.985`、`Muted 0.62/0.68/0.78`、`Accent 0.50/0.82/1.0`、`Alert 1.0/0.62/0.55`。
- **0.2.16 动效与样式统一**：所有面板（设置、密码框、结算/等待）改用统一的 `ShowPanel` 淡入淡出（`UiMotion.Ease`，0.22s），代替原来的 `SetActive` 硬切；`ShowPanel` 记录目标状态，避免淡出期间每帧被 `RefreshPlayers` 重启导致卡住。页面切换在原有位移 + 共享框架尺寸插值上增加 1% 缩放（旧页 1.0→0.99，新页 0.99→1.0）；表单之间改为 ±86px 水平 + ±10px 垂直 + 缩放，接近"平滑"交替换位。圆角拆成两个常量：卡片 `CardCorner = 22`、控件 `ControlCorner = 12`，按钮不再在 44px 高度下变成胶囊。遮罩统一为单个 `ScrimColor`（alpha 1.0）：此前设置面板 1.0、结算页 0.68；0.92/0.97 试过会透出底层文字，最终取完全不透明。
- **0.2.15 UI 绘制修复**：创建页/房间页的容器左右各内缩 42（可用宽 1296），但卡片和按钮此前按 1352 摆放，右边缘超出 56–60px、左右边距不对称；现已把右卡、谱面区、玩家卡、列表与右下按钮统一收到 1296。设置面板改为与创建页同一套绝对坐标（左卡 42/640、右卡 704/634、按钮右边缘 1338），不再比创建页偏右 60px。底部「取消/创建房间」「取消/保存设置」与「更多设置/退出房间」「同步/竞速」的间距从 12–18px 提到 32–44px，避免 22px 圆角互相咬合。模式按钮关闭了 `Selectable` 的 ColorTint，防止选中色在鼠标移出时被重置为白色。房间页判定副标题缩短为「判定 · 同步模式」，避免长文本在 394px 宽内换行被截断。
- **0.2.14 对局模式改为房间级**：`room` 消息新增 `syncMode`；房主在「更多设置」里选「同步模式」（强制无敌）或「竞速模式」（使用各自 No Fail 设置），保存后广播给所有成员，成员加载谱面时按房间模式设置 `GCS.useNoFail`。UMM 里的本地强制无敌开关已移除。
- **「最后一个方块不用按也结算」的定性**：反编译确认 `scrPlayer.Die()` 在 `noFail` 下走 `noFailInfiniteMargin = true; Hit(null);`，即每次 miss 会被自动补成一次命中并前进；`scrPlayer` 还把角度容差放宽到 `minAngleMargin * 1.01`。因此这是强制 No Fail 的原版后果，不是结算流程 bug。需要严格按键时把上述开关关掉。
- **0.2.12 修复清单**：UMM 入口在对局中拒绝打开，并检查转场/结算状态；结算页打开时强制关闭设置面板；结算页期间仍刷新房间信息；完赛诊断日志每局只写一次，避免提交失败时每帧刷屏；`UpdateRoom` 的忙碌分支给出明确错误；设置面板提示改用中性色，只有失败才转红；「更多设置」移到房间页顶部工具条并恢复谱面信息高度；设置面板新增页面标题、内容整体下移；清理 `obj/bin` 里的旧巡览构建。
- 房间设置协议验证（本机回环）：成员能收到改名/简介/标题/作者/人数上限/密码标记；人数上限低于当前人数被拒；改密码后空密码加入被拒、正确密码可加入。
- 仍未修：设置面板按钮下方留白（与创建页布局一致，刻意保留）；`_pageHost` 显隐耦合用「结算打开即关面板」兜住，未重构为独立层。
- **未验证项**：真实谱面完赛、多人同步与真实准确率/判定、逐像素 UI 检视、0.2.9 返回转场。
- **已确认口径**：正常玩法是全员开无敌同步通关；失败/撞死不算完成本局，其余玩家继续等待（等待页提供「离开房间」作为自愿退出）；房主中途「结束游戏」时全员直接回房间并丢弃本局结算。
- 已知未修：`AccuracySampler._unsupported` 一旦置位会在整个进程禁用准确率。
