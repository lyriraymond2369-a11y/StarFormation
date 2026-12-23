# T11 任务包：标题主界面与设置页闭环（`T11_StartPage_And_Settings_UI`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [MVP 开发计划与任务看板 v1.0](../design/MVP_开发计划与任务看板_v1.0.md) | [T08 任务包](./T08_BuffPool_And_CombatReadability.md)  
> **基准基线**：T00–T10 及 T08.6 全部已完成并入库（`537/537` EditMode 绿灯，`StarGrid.Core` 保持 `noEngineReferences: true`；T08 UI 已完成提交 `04d407f`，`MainBattle.unity` 已包含 `mainpage / combatpage / deploypage / choosebuffpage / combatoverpage / levelrulepage`）。

---

## 1. 任务目标与关联版本

- **目标版本**：MVP-v1.2 / Task `T11`
- **核心目标**：完成 Axure 线框中**最后 2 个未落地界面**，形成完整 PC 端游闭环：
  1. **`startpage`（标题主界面）**：承接游戏启动入口（左背景图/标题区 + 右侧 `开始游戏 / 设置 / 退出游戏`），打通 `MainBattle.unity` 的 **`返回主界面`** 按钮。
  2. **`settingpage`（设置页）**：接入 T10 已实现的纯 C# **`GameSettings` / `GameSettingsValidator`**（总音量 / BGM / SFX、PC `16:10` 分辨率 `1920×1200` / `1440×900`、全屏开关、战斗倍速 `1x/2x/4x`），支持实时应用、恢复默认、本地 JSON 持久化，并让战斗流程读取 `BattleSpeedMultiplier`。

---

## 2. 本任务关联规则与 Axure 线框摘要（冷启动自包含）

1. **视觉与平台**：Unity `6000.3.18f1`，纯 PC `16:10`（默认 `1920×1200`，支持 `1440×900`），沿用 `#0F172A` / `#1E293B` 极简几何发光风格与现有普惠体字体（**避免使用 SDF 未收录的特殊符号如 `▶`，统一用 ASCII `>`**）。
2. **`startpage` 线框结构**：
   - 左侧主区域：背景图/标题区（沿用现有美术资源或 MP4/底图，无黑边）；
   - 右侧纵向按钮组：**开始游戏**（进入 `mainpage` 战前主界面）、**设置**（打开 `settingpage`）、**退出游戏**（编辑器下 `StopPlaying`，Standalone 下 `Application.Quit()`）。
3. **`settingpage` 线框结构**：
   - 顶栏：左上“设置”标题 + 右上角 `×` 退出按钮；
   - 左侧模块栏（按 T10 `GameSettings` 收敛为 2–3 个真实有效模块，**不做空 Tab**）：
     - **音频**：`Master / BGM / SFX` 三个音量滑条（`0%–100%`）
     - **显示**：分辨率切换（仅 `1920×1200` / `1440×900`）、全屏开关
     - **战斗**：战斗倍速选择（`1x / 2x / 4x`）
   - 右侧设置面板：实时显示当前模块控件 + 底部“恢复默认 / 保存并应用”。
4. **核心红线**：`StarGrid.Core` 继续保持 `noEngineReferences: true`，严禁引入 `UnityEngine`；所有设置校验、钳制与序列化直接复用 T10 `GameSettings` / `GameSettingsValidator`。

---

## 3. 负责方与前置依赖

| 角色 | 职责 | 明确边界 |
| :--- | :--- | :--- |
| **Antigravity / Neon** | 编写 `StartPageView.cs`、`SettingsPanelView.cs`、`GameSettingsStorage.cs`（本地 JSON 读写封装，放在 `Assets/Scripts/UI/`）及 `GameSessionPresenter` 接入倍速/返回主界面/打开设置逻辑 | 不碰 `StarGrid.Core`（仅调用 T10 公开接口）；不做空 Tab 或假按钮 |
| **Unity AI Assistant** | 在场景中搭建/连线 `StartPage` 与 `SettingsPanel`（推荐同场景 Panel 或独立 `StartScene.unity`，优先改动最小方案）与 Inspector 绑定，验证 `1920×1200` 下 Console 0 Error | **严禁修改 `StarGrid.Core`**；**严禁编写自动化截图/测试循环脚本**，由人工点 Play 验证 |
| **WorkBuddy** | 核查纯净度、跑全量 EditMode 测试（保持 `537+` 全绿）、提交 Git | 不擅自修改玩法规则 |

---

## 4. 允许修改的文件范围

- **UI 脚本**：`Assets/Scripts/UI/`（新增 `StartPageView.cs`、`SettingsPanelView.cs`、`GameSettingsStorage.cs`；按需微调 `GameSessionPresenter.cs` 接入 `BattleSpeedMultiplier` 与返回主界面/设置开关）。
- **场景 / Prefab**：`Assets/Scenes/MainBattle.unity`（若采用同场景切换 Panel）或新增 `Assets/Scenes/StartScene.unity`、`Assets/Prefabs/UI/`。
- **Docs**：`docs/tasks/T11_StartPage_And_Settings_UI.md`（本文件）、收口后更新 `AGENTS.md` 与 `docs/design/MVP_开发计划与任务看板_v1.0.md`。

---

## 5. 明确排除项（Out of Scope）

- 不接入真实 BGM/SFX 音频资产（`AudioListener.volume` 或预留音量回调即可，不在本任务制作音频素材）。
- 不重做已有 6 个 `MainBattle` 页面布局，不修改任何战斗数值或 Buff/Boss 规则。
- 不做账号系统、云存档或快捷键自定义面板。

---

## 6. 验收清单

| 编号 | 场景 | 预期结果 |
| :--- | :--- | :--- |
| S1 | 启动游戏 | 首先看到 `startpage`（开始游戏 / 设置 / 退出游戏），按钮清晰无缺字方框 |
| S2 | 点击“开始游戏” | 切换至战前主界面 `mainpage`（`Stage 1`）；点击 `mainpage` 的“返回主界面”可回到 `startpage` |
| S3 | 打开“设置”调整音量/分辨率/全屏/倍速并保存 | JSON 成功写入 `Application.persistentDataPath`，重启 Play 后自动读回上次保存值 |
| S4 | 设置非法/损坏 JSON 文件后启动 | `GameSettings` 自动安全回退默认值，不抛异常、不阻断游戏启动 |
| S5 | 设置倍速为 `2x` / `4x` 后进入战斗 | 战斗演出节奏明显加快，且不影响最终战斗结果（纯表现层加速） |
| S6 | EditMode 全量测试 & Console | `537+` 全绿（0 Failed），Play 冒烟 Console 0 Error / 0 Warning，`StarGrid.Core` 保持 `noEngineReferences: true` |

### Git 提交规范（仅 WorkBuddy 执行）
- `feat(ui): add startpage and settings panel wired to GameSettings (T11)`
- `docs(t11): mark T11 complete and update baseline`
