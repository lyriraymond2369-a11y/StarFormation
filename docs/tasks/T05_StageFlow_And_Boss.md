# T05：3 关关卡流转与 Boss 三阶段机制（Thin Slice）

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [文档索引](../CONTEXT_INDEX.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md)

## 1. 任务目标与设计原则
实现最小可跑的纯 C# **3 关关卡状态机**与 **Boss【九重齿轮主脑】三阶段判定器**，打通 `Idle → Stage1 → Stage2 → Stage3 → Win / GameOver` 闭环，为 T06 收口后的“纯 C# 整局回放验证”做准备。
- **关联策划案**：《策划执行单》v1.4（2.5 节 三关闯关流程、04 节 `totalStages = 3`）
- **基线提交**：`475f2aa` / `bf3223e` / `b3dbac7`（T04 已完成，213/213 通过，5/5 变异捕获）
- **核心原则（Thin Slice）**：尽量薄，不提前做复杂技能树、召唤物 AI 或 Buff 耦合；先保证关卡状态机流转、波次概念、Boss P1/P2/P3 阶段切换与“允许 0 伤害 + `MaxRounds` 兜底”清晰可测。

## 2. 本任务关联策划规则摘录（冷启动自包含）
1. **三关状态机流转**：`Idle → Stage1 → Stage2 → Stage3 → Win / GameOver`（基于 `IGameConfig.TotalStages`，默认 `3`）。
   - **Stage 1（普通关卡）**：3 波小怪（无 Boss）。
   - **Stage 2（强化关卡）**：2 波混合怪 + 1 波精英怪。
   - **Stage 3（Boss 关卡）**：固定 Boss【九重齿轮主脑】，拥有 3 阶段机制：
     - **P1（100%–67% HP）**：召唤【伺服机械臂×2】，每回合对 1 号位造成固定伤害（Thin Slice 先以**阶段判定 + 回合钩子回调**落地）。
     - **P2（66%–34% HP）**：启动【相位偏移】，每 2 回合闪避所有单体技能（返回闪避标记，配合“允许 0 伤害 + `MaxRounds` 兜底”）。
     - **P3（33%–0% HP）**：自毁倒计时，全场每回合叠加 1 层【过载】（每层 `-5%` 最大 HP）。
2. **已定案项目规则（2026-12-23 用户确认）**：
   - **允许 0 伤害**：伤害计算不强制保底 1 点（如相位偏移闪避或高防局）。
   - **安全兜底 `MaxRounds`**：关卡战斗必须支持配置正数 `MaxRounds`（如默认 `50`）作为防死循环保险丝。
   - **阵亡保留对象**：HP 归 0 的单位不销毁，保持隐身待机态（跳过行动与索敌，预留后续复活）。

## 3. 负责方与前置依赖
- **实现主责**：**Neon**（纯 C# 核心逻辑）
- **单测 / 变异验证 / 规范审查 / Git 提交**：**WorkBuddy**
- **验收与看板同步**：**Gemini**
- **前置依赖**：T00–T04（已完成，`StarGrid.Core.asmdef` 保持 `noEngineReferences: true`）

## 4. 硬性规范与接口契约 / 文件范围

### 硬性规范
- 保持 `StarGrid.Core.asmdef` 的 **`noEngineReferences: true`**，零 `UnityEngine` 依赖。
- 所有可变内部状态字段一律 `private`。
- **不要改动** `Assets/Scripts/CharacterBase/`、`Assets/Scripts/Core/Config/`、`Assets/Scripts/Core/Grid/` 以及 `Assets/Scripts/Core/Combat/` 下已有文件。

### 允许新建的文件（均位于 `Assets/Scripts/Core/Stage/`，命名空间 `StarGrid.Core.Stage`）
1. `Assets/Scripts/Core/Stage/StageModels.cs`
   - `public enum StageState { Idle = 0, Stage1 = 1, Stage2 = 2, Stage3 = 3, Win = 4, GameOver = 5 }`
   - `public enum BossPhase { Phase1 = 1, Phase2 = 2, Phase3 = 3 }`
   - `public sealed class BossPhaseTransition`（只读属性：`BossPhase From`, `BossPhase To`, `int HpPercent`）
2. `Assets/Scripts/Core/Stage/BossPhaseController.cs`（纯状态机，零副作用，仅依赖 `ICharacterBase`）
   - 构造：`public BossPhaseController(ICharacterBase boss)`（`boss == null` 抛 `ArgumentNullException`）
   - 只读属性：`BossPhase CurrentPhase { get; }`、`int OverloadStacks { get; }`
   - 事件：`event Action<BossPhaseTransition> PhaseChanged;`
   - 方法：
     - `BossPhase EvaluatePhase()`：按 `hpRatio = (double)_boss.CurrentHp / _boss.MaxHp`（`<= 0` 按 0%）判定：
       - `> 0.66`（67%–100%）→ `Phase1`
       - `> 0.33`（34%–66%）→ `Phase2`
       - `<= 0.33`（0%–33%）→ `Phase3`
       - 阶段变化时触发 `PhaseChanged`（支持大额掉血从 P1 直跳 P3，只触发一次 `P1 → P3`）。
     - `bool IsPhaseShiftDodgeActive(int roundIndex)`：仅 `CurrentPhase == Phase2` 且 `roundIndex > 0 && roundIndex % 2 == 0` 时返回 `true`。
     - `int AdvanceOverloadAndComputeTickDamage(ICharacterBase target)`：仅 `CurrentPhase == Phase3` 时，`target == null` 抛 `ArgumentNullException`；`OverloadStacks++` 并返回 `Math.Max(0, (int)(target.MaxHp * 0.05 * OverloadStacks))`（Thin Slice 供调用方决定何时结算扣血，不暗改目标 HP；非 `Phase3` 返回 `0` 且不叠层）。
3. `Assets/Scripts/Core/Stage/StageManager.cs`（薄状态机，编排 `TotalStages` 流转）
   - 构造：`public StageManager(IGameConfig config = null)`（缺省 `GameConfig.Default`）
   - 只读属性：`StageState CurrentState { get; }`、`int CurrentStageIndex { get; }`（0=Idle，1..TotalStages，终局保留最后关号）
   - 事件：`event Action<StageState, StageState> StateChanged;`
   - 方法：
     - `void StartRun()`：仅 `Idle` / `Win` / `GameOver` 时可调用（其他状态抛 `InvalidOperationException`），切入 `Stage1`（若 `TotalStages < 1` 抛异常）；
     - `StageState AdvanceAfterBattle(BattleOutcome outcome)`：
       - 仅 `Stage1` / `Stage2` / `Stage3` 时可调用（`Idle` / `Win` / `GameOver` 抛 `InvalidOperationException`）；
       - `EnemyWin` → 切入 `GameOver`；
       - `MaxRoundsReached` → 切入 `GameOver`（防止无限平局）；
       - `PlayerWin` → 若 `CurrentStageIndex < TotalStages` 推进到下一关（`Stage2` / `Stage3`），否则切入 `Win`；
       - `Ongoing` → 抛 `InvalidOperationException`。
4. `Assets/Tests/EditMode/StageFlowAndBossTests.cs`（由 **WorkBuddy** 编写，命名空间 `StarGrid.Tests.EditMode`）。

## 5. 明确排除项（Out of Scope）
- 不在本任务修改 T04 的 `BattlePipeline` 或 `DefaultDamageCalculator`（“允许 0 伤害”在 T06 收口后的闭环跑局阶段按实际战报统一微调或单独开小修单）。
- 不实现召唤物【伺服机械臂】完整 AI 或复杂技能表。
- 不实现 3 选 1 永久 Buff 或随机选精灵（属于 **T06**）。
- 不实现 Unity UI（属于 **T07**）。
- **WorkBuddy 写单测时禁止修改 Neon 的业务实现**；若发现真 Bug 必须列出汇报。

## 6. 黄金验收真值表
| 编号 | 场景 | 操作 | 预期结果 |
| :--- | :--- | :--- | :--- |
| S01 | 新建 `StageManager`（默认 3 关） | 读取初始状态 | `CurrentState == Idle, CurrentStageIndex == 0` |
| S02 | `Idle` | `StartRun()` | `Stage1`, `CurrentStageIndex == 1`，触发 `StateChanged(Idle, Stage1)` |
| S03 | `Stage1` | `AdvanceAfterBattle(PlayerWin)` | `Stage2`, `CurrentStageIndex == 2` |
| S04 | `Stage2` | `AdvanceAfterBattle(PlayerWin)` | `Stage3`, `CurrentStageIndex == 3` |
| S05 | `Stage3` | `AdvanceAfterBattle(PlayerWin)` | `Win` |
| S06 | `Stage1/2/3` 任意关 | `AdvanceAfterBattle(EnemyWin)` / `MaxRoundsReached` | `GameOver` |
| S07 | `Stage1` | `AdvanceAfterBattle(Ongoing)` | 抛 `InvalidOperationException` |
| S08 | `Idle` / `Win` / `GameOver` | `AdvanceAfterBattle(PlayerWin)` | 抛 `InvalidOperationException` |
| S09 | `Win` 或 `GameOver` | 再次 `StartRun()` | 重置并切入 `Stage1`, `CurrentStageIndex == 1` |
| BP01 | Boss 100/100 HP | `EvaluatePhase()` | `Phase1`（67%–100%），不触发 `PhaseChanged` |
| BP02 | Boss 66/100 HP | `EvaluatePhase()` | `Phase2`（34%–66%），触发 `Phase1→Phase2` |
| BP03 | Boss 33/100 HP | `EvaluatePhase()` | `Phase3`（0%–33%），触发 `Phase2→Phase3` |
| BP04 | Boss 100→20 HP 一次性重伤 | `EvaluatePhase()` | 直跳 `Phase3`，仅触发一次 `Phase1→Phase3` |
| BP05 | `Phase2` 下 `roundIndex = 0, 1, 2, 3, 4` | `IsPhaseShiftDodgeActive` | `false, false, true, false, true` |
| BP06 | `Phase3` 下 `target.MaxHp = 100` | 连续调用 `AdvanceOverloadAndComputeTickDamage` 2 次 | 返回 `5`（第 1 层）、`10`（第 2 层），`OverloadStacks == 2` |
| BP07 | `Phase1` 或 `Phase2` | `AdvanceOverloadAndComputeTickDamage(target)` | 返回 `0`，`OverloadStacks` 保持 `0` |

## 7. 变异抽查清单（WorkBuddy 临时改坏验证抓红）
1. Boss 阈值把 `> 0.66` 改为 `>= 0.66`（边界偏移）→ 抓红（BP02）；
2. Boss 阈值把 `> 0.33` 改为 `>= 0.33`（边界偏移）→ 抓红（BP03）；
3. `IsPhaseShiftDodgeActive` 去掉 `roundIndex % 2 == 0`（每回合都闪避）→ 抓红（BP05）；
4. `AdvanceAfterBattle(MaxRoundsReached)` 误判为 `PlayerWin` 推进关卡 → 抓红（S06）；
5. `Stage3` 胜利后不切入 `Win` → 抓红（S05）。

## 8. Git 提交规范
- `feat(core): add StageManager and BossPhaseController`
- `test(core): add EditMode tests and mutation checks for T05`
- 不要暂存 `ProjectSettings.asset`。
- 收尾汇报格式：`新建/修改文件清单`、`测试结果（通过/失败数）`、`5 项变异抽查是否全部抓红`、`发现的隐患或 Bug`、`Git commit hash`。
