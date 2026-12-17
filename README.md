> [!WARNING]
> **AI 生成声明**：本项目的代码、界面与文档大量由 AI 辅助生成，虽经人工审阅与构建验证，但不保证没有错误、遗漏或未覆盖的边界情况。**使用前请备份存档。**
>
> **免责声明**：本 Mod 为非官方作品，与《A Dance of Fire and Ice》及其开发团队（7th Beat Games）无关。软件按「现状」（AS IS）提供，不附带任何明示或暗示的担保。因使用或无法使用本软件而导致的任何直接或间接损失——包括存档损坏、进度或数据丢失、游戏与系统异常、联机数据错误——作者不承担责任，是否使用及如何分发由你自行判断，风险自负。

# AdofaiLAN Online

《A Dance of Fire and Ice》(ADOFAI) 的局域网联机 Mod：自己建房、同步谱面、实时准确率排行榜、全员完赛结算。

> 下面的截图为 0.2.17 旧版界面。0.5.1 保留彩色壁纸、半透明面板和青蓝色按钮，并新增房主转让与观战模式；UI 圆角和进度条采用高分辨率纹理。

![大厅](.ui-shots/0.2.17/01-lobby-main.png)

## 特性

- **局域网房间** — 自建服务端，支持房间名、简介、密码、人数上限；房主可随时改设置，成员不会被踢线
- **谱面同步** — 房主选一张 `.adofai`，成员自动下载并装入临时包
- **实时排行榜** — 屏幕左侧显示 X 准确率与七档判定计数，可拖动位置、滚轮滚动
- **两种对局模式** — 同步（强制 No Fail，全队一起通关）/ 竞速（各自使用本机 No Fail 设置），由房主在房间页「高级设置」里选
- **完赛结算** — 全员完成后统一排序：X 准确率 → XPerfect → 昵称，缺失数据用 `--` 占位
- **返回房间** — 结算页点「返回房间」只回本机，房间与成员保持不变，可直接开下一局
- **房主转让** — 房主在「高级设置」的下拉菜单中选择房间成员并转让；所有成员自动迁移到新房主的服务端，原房主退出不会解散房间
- **观战模式** — 房间页可切换观战；观战玩家在成员列表昵称旁显示眼睛图标，开局后进入实时数据观战页，不参与准备、判定和排名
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
| Mod 版本 | **0.5.1**，协议魔数 `AL28` |
| 网络 | 同一局域网；跨网段请先组虚拟局域网（ZeroTier / Tailscale 等） |

**房主和成员请一起升级到 0.5.1。** AL28 与旧版协议不兼容。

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
3. 房主点「载入谱面」，所有人在游戏内点「准备」开局
4. 全员完成后进入结算页，点「返回房间」继续下一局

大厅昵称输入框修改后自动保存；房间页左侧「返回大厅」是唯一的退出房间入口。房间内所有成员均可切换「观战模式：开启/关闭」。

房间页左侧「判定与模式」卡：判定可选宽判 / 标判 / 严判；对局模式 **同步**（强制无敌）或 **竞速**（沿用各自本机的 No Fail 设置）。

### 在房间内换谱

1. 等全员回到房间并完成当前谱面同步。房主点击「高级设置」进入独立页面。
2. 和创建房间时一样，点击选谱区浏览、拖入 .adofai 文件，或手填路径。核对标题和作者后点击「保存设置」。取消或返回不会换谱。
3. 成员留在房间中自动下载并校验新谱。等所有人安装成功后，房主再点「载入谱面」。新谱打包失败时，房间保留原设置和原谱。

高级设置也可修改房间名、简介、密码、人数上限和对局模式。端口只读。已加密房间的密码留空表示保留原密码，开启公开则取消密码。

### 房主转让与观战

1. 房主打开「高级设置」，在「房主转让」下拉菜单中选择另一位房间成员，点击「转让房主」。
2. 新房主会接管房间服务，其他成员自动重连；房间名、简介、密码、人数上限、谱面、判定和对局模式保持。对局进行中、谱面同步未完成时不能转让。
3. 房间页点击「观战模式」可切换自己的观战状态；开启后玩家昵称旁会显示眼睛图标。观战玩家仍会同步谱面，但不参与准备、实际游玩、准确率提交和最终成绩排名。
4. 全员均为观战时不能开始游戏；一局开始后观战状态锁定，回到房间后可重新切换。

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

其余引用（`Assembly-CSharp`、`RDTools`、`UnityEngine.*`、`Newtonsoft.Json`）都从游戏 `Managed` 目录读取，仓库内不附带游戏本体程序集。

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
| [docs/交接历史.md](docs/交接历史.md) | 0.2.8 → 0.5.1 逐版本交接记录与遗留问题 |

## 已知限制

- 只有局域网直连，没有公网中继或房间列表服务
- 双方版本、协议魔数必须完全一致
- 同步模式下最后一个方块会自动结算——这是原版 No Fail 的机关行为（`noFailInfiniteMargin`），不是结算 bug
- 准确率依赖原版 `marginTracker`，采样一旦判定为不支持会在本进程内禁用
- 只在 Windows 上验证过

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
