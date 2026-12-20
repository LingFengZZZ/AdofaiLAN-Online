> [!WARNING]
> **AI 生成声明**：本项目的代码、界面与文档大量由 AI 辅助生成，虽经人工审阅与构建验证，但不保证没有错误、遗漏或未覆盖的边界情况。**使用前请备份存档。**
>
> **免责声明**：本 Mod 为非官方作品，与《A Dance of Fire and Ice》及其开发团队（7th Beat Games）无关。软件按「现状」（AS IS）提供，不附带任何明示或暗示的担保。因使用或无法使用本软件而导致的任何直接或间接损失——包括存档损坏、进度或数据丢失、游戏与系统异常、联机数据错误——作者不承担责任，是否使用及如何分发由你自行判断，风险自负。

# AdofaiLAN Online

《A Dance of Fire and Ice》(ADOFAI) 的局域网联机 Mod：自己建房、同步谱面、实时准确率排行榜、全员完赛结算。

> 下面的截图为 0.2.17 历史界面。0.6.0 恢复早期最大外框与 0.2.16 的连续转场，并加入谱面内实时观战。圆角和进度条继续使用高分辨率纹理。

![大厅](.ui-shots/0.2.17/01-lobby-main.png)

## 特性

- **局域网房间** — 自建服务端，支持房间名、简介、密码、人数上限；房主可随时改设置，成员不会被踢线
- **谱面同步** — 房主选一张 `.adofai`，成员自动下载并装入临时包
- **实时排行榜** — 屏幕左侧显示 X 准确率与七档判定计数，可拖动位置、滚轮滚动
- **两种对局模式** — 同步（强制 No Fail，全队一起通关）/ 竞速（各自使用本机 No Fail 设置），由房主在房间页「高级设置」里选
- **完赛结算** — 全员完成后统一排序：X 准确率 → XPerfect → 昵称，缺失数据用 `--` 占位
- **返回房间** — 结算页点「返回房间」只回本机，房间与成员保持不变，可直接开下一局
- **房主转让** — 房主在「高级设置」的下拉菜单中选择房间成员并转让；所有成员自动迁移到新房主的服务端，原房主退出不会解散房间
- **谱面内观战** — 房间里选择玩家，开局后在本机谱面复刻远端打谱输入，显示其实际按键名；谱面右下角可换目标并跳到该玩家当前进度，观战期间保留本地暂停和退出
- **界面整理** — 删除房间页重复的「退出房间」按钮，保留「返回大厅」；大厅昵称编辑后自动保存，不再显示保存按钮

<table>
<tr>
<td><img src=".ui-shots/0.2.17/02-room.png" width="420"></td>
<td><img src=".ui-shots/0.2.17/03-room-settings.png" width="420"></td>
</tr>
<tr>
<td align="center">房主房间页（含「判定与模式」卡）</td>
<td align="center">房主「更多设置」</td>
</tr>
</table>

## 环境要求

| 项 | 要求 |
|---|---|
| 游戏 | ADOFAI（Steam 版，Unity 2021） |
| Mod 加载器 | [UnityModManager](https://www.nexusmods.com/site/mods/21) |
| Mod 版本 | **0.6.1**，协议魔数 `AL29` |
| 网络 | 同一局域网；跨网段请先组虚拟局域网（ZeroTier / Tailscale 等） |

**建议房主和成员都升级到 0.6.1。** 协议仍为 AL29，但「准备」显示和退场修复在各自的游戏客户端生效。

## 安装

1. 安装 UnityModManager 并让它接管游戏
2. 把 `dist/AdofaiLANOnline/` 里的 `AdofaiLANOnline.dll`、`Info.json`、`wallpaper2.png` 放进
   `<游戏目录>/Mods/AdofaiLANOnline/`
   （或直接执行 `bash build.sh install`，脚本会构建并覆盖安装）
3. 启动游戏，UMM 界面里启用本 Mod
4. 进入大厅有两种方式：
   - 走到白色水晶旁的**传送门**
   - UMM 设置面板里的「**打开联机大厅**」按钮（对局进行中会拒绝打开，避免中断本局）

## 使用

1. 一台机器点「创建房间」，选本机 `.adofai` 谱面，填房间名、简介、密码、端口、人数上限
2. 其他人在大厅输入房主 IP 与端口（默认 `1145`）加入房间
3. 观战者开启「观战模式」并在成员行选择目标。房主点「载入谱面」，参赛者在游戏内点「准备」开局，观战者自动跟随
4. 全员完成后进入结算页，点「返回房间」继续下一局

大厅昵称输入框修改后自动保存；房间页左侧「返回大厅」是唯一的退出房间入口。房间内所有成员均可切换「观战模式：开启/关闭」。

房间页左侧「判定与模式」卡：判定可选宽判 / 标判 / 严判；对局模式 **同步**（强制无敌）或 **竞速**（沿用各自本机的 No Fail 设置）。

### 载入后没有出现「准备」怎么办？（0.6.1）

- 参赛者看右下角：灰色的「等待谱面匹配」「载入谱面中」「等待开局流程」「等待音频」表示本机尚未就绪。显示「准备」后再点击，全员准备后才会开局。观战者无需准备。
- 进入联机谱面后，即使音频还没就绪，房主也能用左下角「结束游戏」让全员回房。成员选「退出到房间」只退出本轮；「退出房间」会断开连接。暂停菜单里的「退出」也是仅本机回房。
- 载入超过 10 秒仍未就绪会记录一次诊断。若持续显示「等待音频」，先检查谱面引用的音频是否齐全。载入满 60 秒仍未就绪时，参赛房主结束本轮，成员或观战者仅本机回房。若退场暂时失败，客户端会在 2 秒后重试。

### 在房间内换谱

1. 等全员回到房间并完成当前谱面同步。房主点击「高级设置」进入独立页面。
2. 和创建房间时一样，点击选谱区浏览、拖入 .adofai 文件，或手填路径。核对标题和作者后点击「保存设置」。取消或返回不会换谱。
3. 成员留在房间中自动下载并校验新谱。等所有人安装成功后，房主再点「载入谱面」。新谱打包失败时，房间保留原设置和原谱。

高级设置也可修改房间名、简介、密码、人数上限和对局模式。端口只读。已加密房间的密码留空表示保留原密码，开启公开则取消密码。

### 房主转让与观战

1. 房主打开「高级设置」，在「房主转让」下拉菜单中选择另一位房间成员，点击「转让房主」。
2. 新房主会接管房间服务，其他成员自动重连；房间名、简介、密码、人数上限、谱面、判定和对局模式保持。对局进行中、谱面同步未完成时不能转让。
3. 房间页点击「观战模式」切换身份，开启后昵称旁显示眼睛图标。在参赛玩家行点「观战此人」选择目标，观战者会同步并载入同一张谱面。
4. 全员均为观战时不能开始游戏；一局开始后观战状态锁定，回到房间后可重新切换。
5. 进入谱面后，右下角显示观战目标、其实际键名及同步状态。点「切换观战玩家」选择其他参赛者，画面直接跳到目标当前进度。远端暂停、失败或断流时显示相应状态，恢复后重新跟随。
6. 观战期间本地打谱输入被屏蔽，暂停、继续和退出保持可用。观战者独立暂停后，继续时会追上目标当前进度。观战者不提交成绩，也不参与准备门槛和最终排名。

按键事件、按住状态、谱面格与音乐时间通过房间协议同步，由观战端调用游戏内部输入路径演播。键位标签来自目标实际输入，按键按下和抬起会分别同步。切换目标、离开谱面和断流会清除上一目标的按键状态。

## 构建

需要 .NET Framework 4.8 目标框架（`net48`）与 dotnet SDK。

```bash
# 默认从 E:/Steam/... 读取游戏托管程序集，可用 -p:GameManaged 覆盖
dotnet build src/AdofaiLANOnline/AdofaiLANOnline.csproj -p:GameManaged="D:/Steam/.../A Dance of Fire and Ice_Data/Managed"
```

`build.sh` 封装了「构建 → 从 Info.json 读版本号 → 打包 zip → 可选安装」：

```bash
bash build.sh           # 构建并打包到 dist/
bash build.sh install   # 额外覆盖安装到游戏 Mods/ 目录
```

构建依赖两个第三方 DLL，放在 `src/libs/`（见 [src/libs/README.md](src/libs/README.md)）：

- `0Harmony.dll` — [Harmony](https://github.com/pardeike/Harmony) 2.x（随 UMM 安装包提供）
- `UnityModManager.dll` — 来自 UnityModManager 发行包

其余引用（`Assembly-CSharp`、`RDTools`、`SkyHook.Unity`、`UnityEngine.*`、`Newtonsoft.Json`）都从游戏 `Managed` 目录读取，仓库内不附带游戏本体程序集。

## 项目结构

```
src/AdofaiLANOnline/
├─ Plugin.cs / ModSettings.cs      UMM 入口与设置面板
├─ LanServer.cs / LanClient.cs     TCP 房间服务与客户端（帧编解码见 Wire.cs）
├─ LanServerSettings.cs / RoomServiceSettings.cs   房主改设置的校验链
├─ RoomService.cs / RoomModels.cs  房间生命周期、成员状态、快照模型
├─ LobbyUI.cs / LobbyLayout.cs     大厅、房间页、创建/加入页、面板与转场
├─ LobbyWidgets.cs                 共享样式常量与控件工厂（圆角、配色、按钮）
├─ LobbyResults.cs / LanRuntimeResults.cs   结算页、等待页、完赛倒计时
├─ LanPauseMenu.cs / LobbyTransition.cs / LobbyPortal.cs   暂停菜单、转场、传送门入口
├─ ChartSync.cs / ChartPackage.cs / ChartDrop.cs / ChartSelection.cs   谱面同步与校验
├─ AccuracySampler.cs / AccuracyLeaderboard.cs / AccuracySnapshot.cs   准确率采样与排行榜
├─ ProgressSync.cs / ReadyGate.cs  进度同步与开局放行
├─ ReplayFrame.cs / WireReplay.cs / LanServerReplay.cs / RoomServiceReplay.cs   观战事件与目标订阅
├─ SpectatorInput.cs / SpectatorPlayback.cs   游戏输入采集、演播、定位与本地打谱隔离
├─ LanRuntimeSpectator.cs / LobbySpectator.cs   谱面右下角目标选择与键名显示
├─ RoundResult.cs                  单局成绩模型
└─ UiMotion.cs / UiTour.cs         缓动函数 / 临时巡览截图（见交接文档）
build.sh                           构建 + 打包 + 安装
dist/AdofaiLANOnline/              当前构建产物
docs/交接历史.md                   按版本的交接历史
HANDOFF.md                         开发与验收交接（当前状态、证据边界、待办）
.ui-shots/                         界面截图
```

## 文档

| 文档 | 内容 |
|---|---|
| [HANDOFF.md](HANDOFF.md) | 当前版本状态、关键实现索引、已验证/未验证边界、下一步 |
| [docs/交接历史.md](docs/交接历史.md) | 0.2.8 → 0.6.1 逐版本交接记录与遗留问题 |

## 已知限制

- 只有局域网直连，没有公网中继或房间列表服务
- 双方版本、协议魔数必须完全一致
- 同步模式下最后一个方块会自动结算——这是原版 No Fail 的机关行为（`noFailInfiniteMargin`），不是结算 bug
- 准确率依赖原版 `marginTracker`，采样一旦判定为不支持会在本进程内禁用
- 只在 Windows 上验证过
- 观战演播绑定当前游戏的内部输入和定位接口，其他游戏版本需要重新验证补丁兼容性

## 0.6.0 外框、连续转场与谱面内观战

- 最大外框恢复早期 22px 圆角、0.50 透明度和原屏幕留边。主页面与二级页面仍由同一个外框连续插值切换，保留高清圆角纹理。
- 页面采用 0.28 秒 InOutQuint，浮层采用 0.22 秒同曲线。页面标题、返回按钮、成员行、下载状态和结算内容随各自转场渐变。
- 观战者实际载入谱面，接收目标按键的按下、抬起、按住状态与谱面时间，经游戏内部输入路径演播。房间页可预选目标，谱面右下角可即时切人，星球与跟随镜头一起定位到目标当前进度。
- 协议升级到 AL29。实时帧使用独立有界队列，控制消息优先，序号缺口和断流会触发重新定位。

已在真实游戏进程和三个本机 TCP 测试客户端之间验证主机观战、成员独立订阅、连续 F/J 输入实际进砖、切人定位（包含星球与跟随镜头即时对齐）、本地及远端暂停、断流恢复，以及官方退场后返回原房间。取得 1920×1080 的页面、转场中间帧与观战截图。独立测试覆盖输入隔离和协议边界，详细记录见 [HANDOFF.md](HANDOFF.md)。真实双机真人游玩、多种复杂谱面和其他分辨率仍待验收。

## 协议

[MIT](LICENSE)

## 致谢

- [Harmony](https://github.com/pardeike/Harmony) — 运行时补丁
- [UnityModManager](https://www.nexusmods.com/site/mods/21) — Mod 加载器
- ADOFAI 社区与各类 Mod 的公开实现

## Star 历史

[![Star History Chart](https://api.star-history.com/svg?repos=LingFengZZZ/AdofaiLAN-Online&type=Date&theme=dark)](https://star-history.com/#LingFengZZZ/AdofaiLAN-Online&Date)

## 0.4.1 谱面同步和界面更新

创建房间和高级设置换谱时，即使文件不是 UTF-8、JSON 不完整或缺少 settings，Mod 也会用文件名作为标题，直接同步原始 .adofai 文件。无法解析资源引用时只传谱面，能解析时附带已有的受支持资源，缺失的媒体会跳过。能否游玩取决于游戏能否加载谱面以及所需资源是否齐全。房主和成员都应更新到 0.4.1，以免旧版在安装时拒绝原文件。


创建房间和高级设置复用同一张表单。页面沿用 0.2 秒 easeOutCubic 转场。彩色壁纸透过半透明面板显示。下载条两端为半圆。游戏原版 UI 不变。

## 0.5.0 房主转让与观战模式

新增房主转让、观战模式、昵称自动保存和房间页单出口整理。协议升级到 AL28，转让期间旧房主的连接作为过渡服务端，等新房主监听完成且所有成员迁移成功后完成切换。

## 0.5.1 UI 清晰度修复

- 圆角卡片、按钮、输入框和下拉菜单改用 4 倍分辨率纹理，并启用 mipmap 与三线性过滤。
- 下载条和观战进度条使用独立的高分辨率胶囊纹理，两端保持半圆弧。
- 移除重复的整体缩放，由 CanvasScaler 的 Expand 模式统一适配屏幕。
- 移除模糊的 Outline 描边，改用颜色层级区分面板。
