# src/libs（不入库）

构建需要这两个第三方 DLL，仓库不附带：

| 文件 | 来源 |
|---|---|
| `0Harmony.dll` | [Harmony](https://github.com/pardeike/Harmony) 2.x，或从已安装的 UnityModManager 目录复制 |
| `UnityModManager.dll` | [UnityModManager](https://www.nexusmods.com/site/mods/21) 发行包 |

其余引用由 `AdofaiLANOnline.csproj` 的 `GameManaged` 指向游戏 `Managed` 目录获取
（`Assembly-CSharp`、`RDTools`、`UnityEngine.*`、`Newtonsoft.Json`），不随仓库分发。
