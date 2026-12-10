# AdofaiLAN Online

《A Dance of Fire and Ice》(ADOFAI) 的局域网联机 Mod：自己建房、同步谱面、实时准确率排行榜、全员完赛结算。

![大厅](.ui-shots/0.2.17/01-lobby-main.png)

## 特性

- **局域网房间** — 自建服务端，支持房间名、简介、密码、人数上限；房主可随时改设置，成员不会被踢线
- **谱面同步** — 房主选一张 `.adofai`，成员自动下载并装入临时包
- **实时排行榜** — 屏幕左侧显示 X 准确率与七档判定计数，可拖动位置、滚轮滚动
- **两种对局模式** — 同步（强制 No Fail，全队一起通关）/ 竞速（各自使用本机 No Fail 设置）
- **完赛结算** — 全员完成后统一排序：X 准确率 → XPerfect → 昵称，缺失数据用 `--` 占位
- **返回房间** — 结算页点「返回房间」回到大厅房间，可直接开下一局

<table>
<tr>
<td><img src=".ui-shots/0.2.17/02-room.png" width="420"></td>
<td><img src=".ui-shots/0.2.17/04-create.png" width="420"></td>
</tr>
<tr>
<td align="center">房主房间页</td>
<td align="center">创建房间（更多设置同一套布局）</td>
</tr>
</table>

## 环境要求

| 项 | 要求 |
|---|---|
| 游戏 | ADOFAI（Steam 版，Unity 2021） |
| Mod 加载器 | [UnityModManager](https://www.nexusmods.com/site/mods/21) |
| Mod 版本 | 0.2.17，协议魔数 `AL26` |
| 网络 | 同一局域网；跨网段请先组虚拟局域网（ZeroTier / Tailscale 等） |

**联机的所有人必须使用同一版本**，版本不一致会在握手阶段被拒绝。

## 安装

1. 安装 UnityModManager 并让它接管游戏
2. 把 `dist/AdofaiLANOnline/` 里的 `AdofaiLANOnline.dll`、`Info.json`、`wallpaper2.png` 放进
   `<游戏目录>/Mods/AdofaiLANOnline/`
3. 启动游戏，UMM 界面里启用本 Mod
4. 进入大厅有两种方式：
   - 走到白色水晶旁的**传送门**
   - UMM 设置面板里的「**打开联机大厅界面**」按钮

## 使用

1. 一台机器点「创建房间」，选择本机的 `.adofai` 谱面，设置人数上限/密码
2. 其他人在大厅输入房主 IP（或从局域网列表进入）加入房间
3. 房主点开局，所有人在游戏内点「准备」
4. 全员完成后进入结算页，点「返回房间」继续下一局

对局模式在房间页的「判定与模式」里切换：**同步**模式强制开启 No Fail，**竞速**模式沿用各自本机设置。

## 构建

需要 .NET Framework 4.8 目标框架（`net48`）与 dotnet SDK。

```bash
# 默认从 E:/Steam/... 读取游戏托管程序集，可用 -p:GameManaged 覆盖
dotnet build src/AdofaiLANOnline/AdofaiLANOnline.csproj -p:GameManaged="D:/Steam/.../A Dance of Fire and Ice_Data/Managed"
```

`build.sh` 封装了「构建 → 改版本号读 Info.json → 打包 zip → 可选安装」：

```bash
bash build.sh           # 构建并打包到 dist/
bash build.sh install   # 额外覆盖安装到游戏 Mods/ 目录
```

构建依赖两个第三方 DLL，放在 `src/libs/`（**未入库**，见 [src/libs/README.md](src/libs/README.md)）：

- `0Harmony.dll` — 来自 [Harmony](https://github.com/pardeike/Harmony) 的 2.x 版本（随 UMM 安装包提供）
- `UnityModManager.dll` — 来自 UnityModManager 发行包

其余引用（`Assembly-CSharp`、`RDTools`、`UnityEngine.*`、`Newtonsoft.Json`）都从游戏的 `Managed` 目录读取，仓库内不附带游戏本体程序集。

## 项目结构

```
src/AdofaiLANOnline/
├─ Plugin.cs / ModSettings.cs    UMM 入口与设置
├─ LanServer.cs / LanClient.cs   TCP 房间服务与客户端
├─ RoomService.cs               房间生命周期与成员状态
├─ Wire.cs                      消息编解码（协议 AL26）
├─ LobbyUI.cs / LobbyLayout.cs  大厅与房间界面
├─ LanPauseMenu.cs / LobbyResults.cs / LobbyTransition.cs
├─ ChartSync.cs / ChartPackage.cs / ChartDrop.cs   谱面同步与校验
├─ AccuracySampler.cs / AccuracyLeaderboard.cs     准确率采样与排行榜
└─ ReadyGate.cs / ProgressSync.cs                 准备与进度
build.sh                        构建 + 打包 + 安装
dist/AdofaiLANOnline/           当前构建产物
HANDOFF.md                      开发与验收交接记录
.ui-shots/                      界面截图
```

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
