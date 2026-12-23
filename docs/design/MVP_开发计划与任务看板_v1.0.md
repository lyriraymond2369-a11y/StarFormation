# StarFormation MVP 开发计划与任务看板 (v1.0)

> **快捷导航**：[返回索引](../CONTEXT_INDEX.md) | [AGENTS.md](../../AGENTS.md) | [策划执行单 v1.4](./GDD_策划执行单_v1.4.md) | [CharacterBase 任务包 v1.2](./CharacterBase_设计任务包_v1.2.md) | [Google Doc 云端原件](https://docs.google.com/document/d/1tmUIF53UgtNK8oXDrfYFWslp4_Ak9_n0yMl9hNJ4lk8/edit?usp=drivesdk&ouid=114714893492191795830)

**项目路径**：`E:\UnityProjects\StarFormation` | **引擎**：Unity `6000.3.18f1` | **协作模式**：一对话一任务（任务包 `.md` 驱动）

## 01 三方协作分工与单任务流转规范

| 角色 | 核心定位 | 负责内容 | 明确边界 / 不建议交给它 |
| :--- | :--- | :--- | :--- |
| Gemini（地基与调度） | 架构地基与中枢 | 维护策划与任务看板；编写 `.md` 任务包（含接口契约、真值表、验收清单）；验收成果并更新看板状态 | 大段重复性单元测试、本地 Git 执行、高频样板实现 |
| Neon（核心主程） | 纯 C# 核心逻辑 | 实现高内聚核心运行时模块（配置与布阵、横排索敌、先手/交替出手管线、伤害结算器、三阶段 Boss 状态机） | 维护策划文档、全仓重复审计、写大量边界单测 |
| WorkBuddy（质检与 Git） | 工程放大器与 Git | 编写全覆盖 EditMode 单元测试；防过拟合变异测试验证；规范审查；补齐 `.asmdef` 与数据；**统一负责本地 Git 操作** | 拍板架构裁剪或擅自修改玩法规则 |
| Unity AI Assistant | 编辑器内助手 | 仅用于 T07 等 Canvas/Prefab 层级搭建、Inspector 连线与实时 Console 报错排查 | 不动 `StarGrid.Core` 纯 C# 核心逻辑 |

**单任务标准流转闭环**：  
Gemini 撰写任务包（`docs/tasks/Txx_模块名.md`） → Neon 实现核心代码 → WorkBuddy 补齐 EditMode 单测、执行规范审查/变异抽查并提交 Git → Gemini 核对验收清单并更新本看板状态。

## 02 当前代码基线快照（2026-12-23，截至提交 `f0f570f`）
- **已完成（`Assets/Scripts/CharacterBase/`，8 个文件）**：`IAttribute.cs`、`ICharacterBase.cs`、`RoleType.cs`、`TeamSide.cs`、`IRandomSource.cs`、`SeededRandomSource.cs`、`RoleAttributeTemplate.cs`、`CharacterBase.cs`。
- **已完成（`Assets/Scripts/Core/`，13 个文件，T02–T06.6 全量实现）**：
  - `Config/`：`Config.cs`、`GameConfig.cs`
  - `Grid/`：`GridFormation.cs`
  - `Combat/`：`ITargetSelector.cs`、`RowPriorityTargetSelector.cs`、`IDamageCalculator.cs`、`BattleModels.cs`、`BattlePipeline.cs`
  - `Stage/`：`StageModels.cs`、`BossPhaseController.cs`、`StageManager.cs`
  - `Draft/`：`SpriteDraftService.cs`
  - `Buff/`：`BuffSystem.cs`
- **已完成（程序集与单测）**：`StarGrid.Core.asmdef`（`noEngineReferences: true`）、`StarGrid.Tests.EditMode.asmdef`；`Assets/Tests/EditMode/` 共 7 个测试文件（`CharacterBaseTests.cs`、`GameConfigAndGridFormationTests.cs`、`RowPriorityTargetSelectorTests.cs`、`BattlePipelineTests.cs`、`StageFlowAndBossTests.cs`、`DraftAndBuffTests.cs`、`FullLoopSimulationTests.cs`），共 **383/383 绿灯**。
- **美术资源就绪（`Assets/Art/`）**：
  - `Background/`：`Formation_Background.jpg`、`Player_Grid.jpg`、`Enemy_Grid.jpg`（均为 `2048×2048`，当前 `textureType: 0` Default）
  - `Fonts/`：`AlibabaPuHuiTi-3-35-Thin.otf` 及 SDF 资产
  - `Videos/`：`Concentric_circles_pulsing_on_grid_62ac3009.mp4`
  - `UI/Boards/`、`UI/Slots/`、`Icons/`：目录已建，暂无资源文件
- **历史提醒结项**：`ProjectSettings.asset` 中的 `Standalone: APP_UI_EDITOR_ONLY` 已在提交 `63100d8`（`chore(settings): update standalone scripting define symbols`）中入库，当前工作区干净（`git status` 无未提交改动）。

## 03 MVP 任务看板

| 编号 | 模块 / 任务名称 | 负责方 | 前置依赖 | 关联任务包 (.md) | 当前状态 | 核心验收标准 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| T00 | CharacterBase 与双接口契约 | 已完成 | 无 | [CharacterBase_设计任务包_v1.2.md](./CharacterBase_设计任务包_v1.2.md) | 已完成 | 纯 C# 零 UnityEngine 依赖，private 封装，override 优先 |
| T01 | `.asmdef` 与 CharacterBase EditMode 单测 | WorkBuddy | T00 | — | 已完成（`b058f4f`，71/71 绿灯） | 两个 `.asmdef` 就绪，71 项测试全绿并提交 Git |
| T02 | GameConfig 与 GridFormation 实现 | Neon（实现）+ WorkBuddy（单测与 Git） | T01 | [T02_Config_And_GridFormation.md](../tasks/T02_Config_And_GridFormation.md) | 已完成（`83e5e8a` / `aab4164`，125/125 绿灯，4/4 变异捕获） | 实现 `IGameConfig` 与 `IGridFormation`（1–9 格自由布阵、锁定禁改、复用 `GridCoord`） |
| T03 | 横排顺位索敌器 `ITargetSelector` | Neon（实现）+ WorkBuddy（单测与 Git） | T02 | [T03_TargetSelector.md](../tasks/T03_TargetSelector.md) | 已完成（`390d573` / `0c5fe11` / `bd89a90`，166/166 绿灯，5/5 变异捕获） | 同排优先，无存活先上后下（1→2→3，2→1→3，3→2→1），剔除阵亡与空位 |
| T04 | 战斗调度器与伤害结算管线 | Neon（实现）+ WorkBuddy（单测与 Git） | T02, T03 | [T04_BattlePipeline.md](../tasks/T04_BattlePipeline.md) | 已完成（`475f2aa` / `bf3223e` / `b3dbac7`，213/213 绿灯，5/5 变异捕获） | 存活 SPD 总和定先手（相同我方先）；压缩顺位交替出手；双轨回合计数；全灭判胜负 |
| T05 | 3 关关卡流转与 Boss 三阶段机制 | Neon（实现）+ WorkBuddy（单测与 Git） | T04 | [T05_StageFlow_And_Boss.md](../tasks/T05_StageFlow_And_Boss.md) | 已完成（`6d221ce` / `db94d35` / `4cae8b6`，281/281 绿灯，5/5 变异捕获） | Stage1→2→3→Win/GameOver；Boss 血量阈值切换 P1/P2/P3 |
| T06 | 纯随机选精灵与 3 选 1 永久 Buff | Neon（实现）+ WorkBuddy（单测与 Git） | T04 | [T06_Draft_And_BuffSystem.md](../tasks/T06_Draft_And_BuffSystem.md) | 已完成（`7c682dd` / `abaaec3` / `940a15d`，371/371 绿灯，5/5 变异捕获，60 局冒烟 78.3% 胜率） | 全局库纯随机不重复 ID；战后 3 选 1 永久叠加 Buff；整局闭环文字回放 |
| T06.5 | 核心小修单（允许 0 伤害 + P3 过载拆耦） | Neon（实现）+ WorkBuddy（单测与 Git） | T06 | [T06_5_CorePolish.md](../tasks/T06_5_CorePolish.md) | 已完成（`93840ce` / `9f28a78` / `8396d48`，376/376 绿灯，3/3 变异捕获，60 局冒烟 80.0% 胜率） | 允许 0 伤 + `MaxRounds` 兜底；P3 过载每回合仅叠 1 层且按各自 `MaxHp` 独立算伤 |
| T06.6 | 极简补丁（`UnlockFormation` + `Roster` 追加） | Neon（实现）+ WorkBuddy（单测与 Git） | T06.5 | [T06_6_Roster_And_Redeploy.md](../tasks/T06_6_Roster_And_Redeploy.md) | 已完成（`06cb0cf` / `7ef0494`，383/383 绿灯，2/2 变异捕获） | 支持关间解锁重摆/换人及角色池追加新角色（防重不覆盖） |
| T07 | Canvas 极简几何发光 UI 薄壳 | Unity AI Assistant + WorkBuddy + Neon | T04–T06.6 | [T07_UI_Presentation_Shell.md](../tasks/T07_UI_Presentation_Shell.md) | 已完成（`0622446` / `922870b` / `ca8f677`，433/433 绿灯） | 按 Axure 线框落地 16:10 主界面（`#0F172A` / `#1E293B` + MP4 动态背景），仅通过 `ICharacterBase` 订阅事件驱动表现 |
| T07.5 | 九宫格列主序统一修复（`GridCoord` + `CharacterBase.Row/Col`） | Neon + WorkBuddy | T07 | [T07_5_ColumnMajor_GridCoord_Fix.md](../tasks/T07_5_ColumnMajor_GridCoord_Fix.md) | 已完成（`a9aa563` / `7c5460e`，436/436 绿灯） | 统一列主序（前排 1/2/3、中排 4/5/6、后排 7/8/9），敌方 5 打 `[2,5,8]` 必先命中 2 |
| T08 | 扩充 Buff 池（18 项）与战斗可读性事件 + UI 表现 | Neon + Unity AI Assistant + WorkBuddy | T07.5 | [T08_BuffPool_And_CombatReadability.md](../tasks/T08_BuffPool_And_CombatReadability.md) | 已完成（`0aba436` / `1974ed1` / `04d407f`，465/465，5/5 变异捕获） | Buff 池 18 项 + 可读性事件 + `MainBattle.unity` 六页 UI 已全部入库 |
| T08.5 | 300 局数值平衡诊断报告 | Antigravity + WorkBuddy | T08 | [T08_Balance_Report.md](./T08_Balance_Report.md) | 已完成（`ba54c5b`） | 定位 80%→40% 根因（Stage 3 `DEF=14` 断崖 + 3 纯 SPD 陷阱 Buff），给出方案 3（目标 63%–75%） |
| T09 | 关卡/Boss/Buff 只读配置数据化（Schema v1 + JSON） | Antigravity + WorkBuddy | T08 | — | 已完成（`fd77528`，+22 单测） | 只读 `ConfigDataDto` / `DefaultConfigSnapshot` / `ConfigDataSerializer`，`BossPhaseController` 兼容重载 |
| T10 | `GameSettings` 设置模型与 `Revive(int hp)` 语义契约 | Antigravity + WorkBuddy | T08 | — | 已完成（`16fce79`，+50 单测） | 16:10 设置白名单与钳制/序列化；阵亡复活钳制 `[1, MaxHp]`、存活零副作用、不篡改 `FirstMover` |
| T08.6 | 方案 3 数值微调 + `17→18` 过时注释修正 | Antigravity + WorkBuddy | T08.5, T09 | [T08_Balance_Report.md](./T08_Balance_Report.md) | 已完成（`1dc9602`，累计 537/537 绿灯） | Stage 3 `DEF 14→12` + Buff 微调；60 局 `70.0%`、300 局 `75.0%`（无闪避）/ `63.0%`（含 P2 闪避） |
| T11 | 标题主界面与设置页闭环（`startpage` + `settingpage`） | Antigravity/Neon + Unity AI Assistant + WorkBuddy | T08, T10 | [T11_StartPage_And_Settings_UI.md](../tasks/T11_StartPage_And_Settings_UI.md) | 已完成（`0665488`，537/537 绿灯） | 补齐最后 2 张 Axure 页面并接入 T10 `GameSettings`（音量/16:10 分辨率/全屏/倍速），8/8 页面全部落地 |

## 04 每个 `.md` 任务包的标准模板
1. **任务目标与关联版本**
2. **本任务关联策划规则摘录**（冷启动自包含）
3. **负责方与前置依赖**
4. **硬性规范与接口契约 / 文件范围**
5. **明确排除项（Out of Scope）**
6. **黄金验收真值表 + 不变量测试点 + 变异抽查点 + Git 提交规范**
