# Spire Damage Meter / 尖塔伤害统计

![Spire Damage Meter Preview](workshop/image.png)

紧凑美观的《杀戮尖塔 2》（Slay the Spire 2）右上角深邃暗金玻璃风伤害统计面板。
支持 **1–4 人联机**，纯本地显示（`affects_gameplay: false`），**队友无需安装**即可正常联机。

- **Steam 创意工坊**：https://steamcommunity.com/sharedfiles/filedetails/?id=3866278841
- **适用游戏版本**：`v0.111.1+`（Godot 4.5 / .NET 9.0）
- **形态**：纯 C# DLL（无 `.pck` 资源包、无外部框架依赖）

---

## 主要特性

| 特性 | 说明 |
| :--- | :--- |
| **上下双栏独立缩放** | 上半区显示「本场战斗」（战后保留至下一场开始），下半区显示「整局累计」。两栏各自以本区最高伤害为 100% 线性缩放。 |
| **角色头像与智能配色** | 复用游戏原生角色图标；不同角色优先使用主题色，多人选择相同角色时自动分配高对比区分色，并附带外框色环与槽位角标（`1`–`4`）。 |
| **全程丝滑动画过渡** | 实时按伤害从高到低平滑换位排序，进度条宽度、数值滚动、受击微光、当前回合行动指示灯以及展开/收起均带缓动动画。 |
| **精准有效伤害口径** | 挂钩 `Hook.AfterDamageGiven`，仅统计敌人实际扣除的未格挡血量（`UnblockedDamage`，不含格挡与溢出 Overkill）；支持斩杀一击、中毒（含催化剂 `Accelerant` 与多人按层数分摊）、厄运（`Doom` 处决前剩余血量）与召唤物（如 `Osty`）归属。 |
| **悬停详情 Tooltip** | 悬停任意行可在面板左侧平滑弹出详情卡，展示玩家昵称、角色名、伤害占比 `%`、最高单次伤害及直伤/中毒/厄运/召唤拆解。 |
| **安全清空按钮** | 仅在一局游戏结束后（胜利/失败/放弃，兼容联机房主与客户端）解锁，对局过程中严格禁用。 |
| **自适应与快捷键** | 自动避让顶栏与右上角图标；1–4 人自适应高度（超过 4 人 Mod 联机自动可滚动）；按 **`F7`** 一键展开/收起为贴边小胶囊；中/英文自动跟随游戏语言。 |

---

## 实现亮点（纯 C# + MegaDot 4.5 兼容）

- 全部 UI 与动画采用**纯内置 Godot 4 节点**组合（`CanvasLayer` / `PanelContainer` / `Panel` / `TextureRect` / `Line2D` / `GradientTexture1D`），**0 个自定义 Godot Node 子类**，无需 `Godot.NET.Sdk` 源生成器或 `.pck`。
- 通过 `SceneTree.ProcessFrame` + `Callable.From(...)` 驱动逐帧缓动动画，通过 Harmony 挂钩游戏原生 `NGame._Input` 处理 `F7` 快捷键。
- 通过游戏原生 `FontManager` 自动加载 CJK 字体，确保中文与英文渲染清晰无缺字方框。
- 严格遵循 Steam 创意工坊安全规范：无动态加载、无联网请求、无外部进程调用。

---

## 本地构建与安装

### 环境要求
- `.NET 9.0 SDK`
- 已安装《杀戮尖塔 2》（默认路径 `E:\steam\steamapps\common\Slay the Spire 2`）

### 一键编译并安装
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build_and_install.ps1
```

如果游戏安装在其他路径，可传入 `-GameDir`：
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build_and_install.ps1 -GameDir "D:\Steam\steamapps\common\Slay the Spire 2"
```

脚本会自动：
1. 编译 `Release / net9.0` 的 `SpireDamageMeter.dll`；
2. 同步 `SpireDamageMeter.dll` 与 `SpireDamageMeter.json` 到 `workshop\content\`；
3. 安装到 `<GameDir>\mods\SpireDamageMeter\`。

---

## Steam 创意工坊更新

使用官方 [megacrit/sts2-mod-uploader](https://github.com/megacrit/sts2-mod-uploader)：
```powershell
cd <ModUploader目录>
.\ModUploader.exe upload -w "<仓库路径>\workshop"
.\ModUploader.exe status -w "<仓库路径>\workshop"
```

---

## 目录结构

```text
SpireDamageMeter/
├── src/
│   ├── ModEntry.cs           # Mod 入口与 Harmony 初始化
│   ├── DamageModels.cs       # 伤害数据模型与快照结构
│   ├── DamageTracker.cs      # 核心统计、中毒/厄运按比例分摊与生命周期状态机
│   ├── DamagePatches.cs      # 只读 Harmony 挂钩（伤害/能力/结束/放弃/输入/语言）
│   ├── OverlayController.cs  # 原生 CanvasLayer 托管与 SceneTree 帧驱动
│   ├── MeterPanel.cs         # 双栏深邃暗金玻璃面板、Tooltip 与收起胶囊
│   ├── MeterRow.cs           # 单行头像、色环、角标、进度条与平滑排序动画
│   ├── ColorHelper.cs        # 角色主题色优先与同角色高对比去重配色
│   └── Loc.cs                # 中/英文文案与原生 FontManager 字体适配
├── workshop/                 # Steam 创意工坊上传工作区（含封面图与简介）
├── SpireDamageMeter.csproj   # .NET 9.0 项目文件
├── SpireDamageMeter.json     # Mod Manifest
├── build_and_install.ps1     # 一键编译部署脚本
├── LICENSE                   # MIT 协议
└── README.md
```

---

## 致谢与协议

伤害捕获架构与 `UnblockedDamage` / 中毒 / 厄运归属思路参考了开源社区项目 `BAIGUANGMEI/STS2-DamageTracker`（MIT）。
本项目基于 [MIT License](LICENSE) 开源。
