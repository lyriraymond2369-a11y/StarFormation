# T04：战斗调度器与伤害结算管线（BattlePipeline）

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [文档索引](../CONTEXT_INDEX.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md) | [CharacterBase 任务包 v1.2](../design/CharacterBase_设计任务包_v1.2.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md)

## 1. 任务目标与关联版本
在纯 C# 层（`StarGrid.Core.Combat`）串联 T00（`CharacterBase`）、T02（`IGameConfig` / `GridCoord`）与 T03（`ITargetSelector`），实现完整的自动战斗调度器、默认伤害结算器与双轨回合计数管线，使一场完整战斗可脱离 Unity 画面独立运行与验证。
- **关联策划案**：《策划执行单》v1.4（03 节 战斗规则与胜负判定、04 节 `maxRounds`）；《CharacterBase 设计任务包》v1.2（双轨回合计数）
- **基线提交**：`390d573` / `0c5fe11` / `bd89a90`（T03 已完成，166/166 EditMode 单测通过，5/5 变异捕获）

## 2. 本任务关联策划规则摘录（冷启动自包含）
1. **先手判定（按双方存活 SPD 之和）**：
   - 开战时分别对敌我双方所有存活单位 `Speed` 求和，总和高者获得首回合先手权（`FirstMover`）。
   - 若双方 `Speed` 总和相同，则**我方（`TeamSide.Player`）先出手**。
2. **压缩顺位与敌我交替出手**：
   - 双方各自将场上存活单位按九宫格槽位编号升序（`1→9`）排成出手序列（例：我方最小存活槽位为 `3`，则它算作我方第 1 顺位）。
   - 大回合内按顺位索引 `i = 0, 1, 2...` 交替执行：先手方第 `i` 顺位 → 后手方第 `i` 顺位 → 先手方第 `i+1` 顺位……直至双方本回合队列耗尽或一方全灭。
   - 空位、阵亡单位自动剔除不占顺位；**若某单位在本大回合内排在轮到它之前被击杀，跳过其出手**。
3. **双轨回合计数**：
   - 独立维护 **大回合数（`CurrentRound`）** 与 **双方各自小回合/实际出手次数（`PlayerTurnCount` / `EnemyTurnCount`）**。
4. **全灭判胜负与 `MaxRounds` 预留**：
   - 我方全灭（所有单位 `HP <= 0` / `!IsAlive`）→ `EnemyWin`；
   - 敌方全灭 → `PlayerWin`；
   - `IGameConfig.MaxRounds <= 0` 表示无回合上限；`> 0` 时，达到上限且仍未全灭则判定为 `MaxRoundsReached`。
5. **T03 前置条件固化**：传入 `BattlePipeline` 的同一阵营参战单位 `SlotIndex` 必须互不重复，从源头消除同槽多单位顺位抖动。

## 3. 负责方与前置依赖
- **实现主责**：**Neon**（纯 C# 核心逻辑）
- **单测 / 变异验证 / 规范审查 / Git 提交**：**WorkBuddy**
- **验收与看板同步**：**Gemini**
- **前置依赖**：T00、T01、T02、T03（已完成，`StarGrid.Core.asmdef` 已启用 `noEngineReferences: true`）

## 4. 硬性规范与接口契约 / 文件范围

### 硬性规范
- 保持 `StarGrid.Core.asmdef` 的 **`noEngineReferences: true`**，零 `UnityEngine` 依赖。
- 所有可变内部状态字段与集合一律 `private`；`ActionLog` 必须返回只读视图/快照，外部不得篡改。
- **不要改动** `Assets/Scripts/CharacterBase/`、`Assets/Scripts/Core/Config/`、`Assets/Scripts/Core/Grid/` 以及 T03 的 `ITargetSelector.cs` / `RowPriorityTargetSelector.cs`。
- 伤害默认保底 `1` 点（防止攻防持平导致无限战斗死锁）。

### 允许新建的文件（均位于命名空间 `StarGrid.Core.Combat`）
1. `Assets/Scripts/Core/Combat/BattleModels.cs`
   - `public enum BattleOutcome { Ongoing = 0, PlayerWin = 1, EnemyWin = 2, MaxRoundsReached = 3 }`
   - `public sealed class BattleActionRecord`（只读属性，记录单次出手明细）：
     - `int RoundIndex`、`int TurnSequenceInRound`（本大回合内从 1 递增）
     - `TeamSide ActorTeam`、`string ActorId`、`int ActorSlot`
     - `string TargetId`、`int TargetSlot`
     - `int RawDamage`、`int ActualDamage`、`int TargetRemainingHp`、`bool TargetDefeated`
   - `public sealed class BattleResult`（只读属性）：
     - `BattleOutcome Outcome`、`TeamSide FirstMover`
     - `int TotalRounds`、`int PlayerTurns`、`int EnemyTurns`
     - `IReadOnlyList<BattleActionRecord> ActionLog`

2. `Assets/Scripts/Core/Combat/IDamageCalculator.cs`
   - `public interface IDamageCalculator { int CalculateDamage(ICharacterBase attacker, ICharacterBase defender); }`
   - `public sealed class DefaultDamageCalculator : IDamageCalculator`
     - 参数为 `null` 时抛 `ArgumentNullException`。
     - 公式：`Math.Max(1, attacker.Attack - defender.Defense)`。

3. `Assets/Scripts/Core/Combat/BattlePipeline.cs`
   - **构造函数**：
     - `public BattlePipeline(IGameConfig config = null, ITargetSelector targetSelector = null, IDamageCalculator damageCalculator = null)`
     - 缺省：`GameConfig.Default`、`new RowPriorityTargetSelector(config)`、`new DefaultDamageCalculator()`。
   - **只读属性**：
     - `BattleOutcome Outcome { get; }`
     - `TeamSide FirstMover { get; }`
     - `int CurrentRound { get; }`
     - `int PlayerTurnCount { get; }`
     - `int EnemyTurnCount { get; }`
     - `IReadOnlyList<BattleActionRecord> ActionLog { get; }`
   - **可选事件**（供后续 T07 UI 薄壳订阅）：
     - `event Action<BattleActionRecord> ActionExecuted;`
     - `event Action<BattleOutcome> BattleEnded;`
   - **核心方法**：
     - `void Initialize(IReadOnlyList<ICharacterBase> playerUnits, IReadOnlyList<ICharacterBase> enemyUnits)`
       - 列表为 `null` 抛 `ArgumentNullException`；过滤掉列表中的 `null` 元素后校验：
         1. 单位 `TeamSide` 必须与所属列表一致（否则抛 `ArgumentException`）；
         2. 槽位必须在 `[1, rows * cols]` 内（否则抛 `ArgumentException`）；
         3. 同阵营参战单位 `SlotIndex` 互不重复（否则抛 `ArgumentException`）；
         4. 全局参战单位 `InstanceId` 互不重复（否则抛 `ArgumentException`）。
       - 对所有参战单位调用 `LockSlot()`；
       - 重置双轨计数与 `ActionLog`；
       - 开战前检查全灭边界：若我方无存活单位 → `EnemyWin`；否则若敌方无存活单位 → `PlayerWin`；否则置 `Outcome = Ongoing`。
       - 按双方存活单位 `Speed` 总和判定 `FirstMover`（`playerSpd >= enemySpd` → `Player`，否则 `Enemy`）。
       - 若开战即结束，触发 `BattleEnded`；未初始化就调用 `StepRound()` / `RunToEnd()` 抛 `InvalidOperationException`。
     - `bool StepRound()`：执行 **1 个大回合**；若 `Outcome != Ongoing` 返回 `false`。
       - `CurrentRound++`；
       - 本回合开始时各自按 `SlotIndex` 升序快照当前存活队列 `firstQueue`、`secondQueue`；
       - 对 `i = 0 .. Math.Max(firstQueue.Count, secondQueue.Count) - 1` 交替执行 `firstQueue[i]` 与 `secondQueue[i]`（出手前再次检查 `actor.IsAlive`）；
       - 单次出手流程：`TrySelectTarget` → 若无目标跳过 → `actor.OnTurnStart()` → 对应阵营小回合 `+1` → `CalculateDamage` → `target.TakeDamage` → 写入 `ActionLog` 并触发 `ActionExecuted` → `actor.OnTurnEnd()` → 立即检查全灭并更新 `Outcome`（若结束立即触发 `BattleEnded` 并中止本大回合，返回 `true`）；
       - 本大回合全部出手完仍 `Ongoing` 时，若 `MaxRounds > 0 && CurrentRound >= MaxRounds`，置 `Outcome = MaxRoundsReached` 并触发 `BattleEnded`。
     - `BattleResult RunToEnd()`：循环调用 `StepRound()` 直到 `Outcome != Ongoing`，返回不可变 `BattleResult`。

4. `Assets/Tests/EditMode/BattlePipelineTests.cs`（由 **WorkBuddy** 在 Neon 完成后编写，命名空间 `StarGrid.Tests.EditMode`）。

## 5. 明确排除项（Out of Scope）
- 不实现 3 关关卡流转、波次切换或 Boss 三阶段状态机（属于 **T05**）。
- 不实现随机选精灵或 3 选 1 永久 Buff 叠加（属于 **T06**）。
- 不实现 Unity UI、飘字动画、受击闪白或 `MonoBehaviour`（属于 **T07**）。
- 不修改 `CharacterBase`、`GameConfig`、`GridFormation`、`ITargetSelector`、`RowPriorityTargetSelector`。
- **WorkBuddy 写单测时禁止修改 Neon 的业务实现**；若发现真 Bug 必须列出汇报。

## 6. 黄金验收真值表（防过拟合硬断言）

| 场景编号 | 前置状态（默认 3×3，除非注明） | 操作 | 预期结果 | 验证规则 |
| :--- | :--- | :--- | :--- | :--- |
| B01 | P: 槽位1 SPD=10；E: 槽位1 SPD=12 | `Initialize` | `FirstMover == Enemy` | 存活 SPD 总和高者先手 |
| B02 | P: 槽位1 SPD=10；E: 槽位1 SPD=10 | `Initialize` | `FirstMover == Player` | SPD 总和相同时我方先手 |
| B03 | P: 槽位1(活,SPD=4)+槽位2(死,SPD=100)；E: 槽位1(活,SPD=6) | `Initialize` | `FirstMover == Enemy` | 先手统计必须剔除阵亡单位 SPD |
| B04 | P: 槽位3(活), 槽位8(活)；E: 槽位2(活), 槽位5(活)（P 先手） | `StepRound()` | 出手顺序严格为 `P3 → E2 → P8 → E5` | 压缩顺位 + 槽位升序 + 交替出手 |
| B05 | P: 槽位1(ATK=50,HP=100)；E: 槽位1(HP=20,DEF=5) | `StepRound()` | 仅 `P1` 出手 1 次，`E1` 阵亡且**未反击**；`Outcome=PlayerWin, TotalRounds=1, PlayerTurns=1, EnemyTurns=0` | 回合内被击杀跳过出手 + 即时判胜 |
| B06 | P: 槽位1(ATK=5,DEF=10)；E: 槽位1(HP=10,DEF=20) | `StepRound()` | `RawDamage=1, ActualDamage=1, TargetRemainingHp=9` | 默认伤害保底 1 点防死锁 |
| B07 | P: 槽位1(HP=100,ATK=10,DEF=0)；E: 槽位1(HP=100,ATK=10,DEF=0)（P 先手） | `StepRound()` 后检查双轨计数 | `CurrentRound=1, PlayerTurnCount=1, EnemyTurnCount=1, ActionLog.Count=2` | 双轨回合计数独立准确 |
| B08 | 双方各 1 名高血低攻单位，配置 `MaxRounds=3` | `RunToEnd()` | `Outcome=MaxRoundsReached, TotalRounds=3, PlayerTurns=3, EnemyTurns=3` | 预留 `MaxRounds` 上限生效 |
| B09 | P 空或全死，E 有存活；或相反 | `Initialize` | 直接判定 `EnemyWin` / `PlayerWin`，`TotalRounds=0`，后续 `StepRound()` 返回 `false` | 开战即全灭边界 |
| B10 | 同阵营两单位占同一槽位 `3`；或跨阵营 `InstanceId` 重复；或阵营放错列表 | `Initialize` | 抛出 `ArgumentException` | 固化 T03 前置条件与输入校验 |
| B11 | 未调用 `Initialize` | `StepRound()` / `RunToEnd()` | 抛出 `InvalidOperationException` | 防御非法调用时序 |
| B12 | P1（3×3 未锁定）开战后尝试 `SetSlotIndex` | `Initialize` 后修改槽位 | `IsSlotLocked == true`，`SetSlotIndex` 抛 `InvalidOperationException` | 开战自动锁定站位 |
| B13 | 监听 `OnTurnStart` / `OnTurnEnd` / `Died` / `ActionExecuted` / `BattleEnded` | `RunToEnd()` | 事件顺序准确、阵亡单位不触发 `TurnStarted/TurnEnded`、`BattleEnded` 仅触发 1 次 | 与 `CharacterBase` 生命周期闭环 |
| B14 | 双方人数不等（如 P 3 人、E 1 人） | `StepRound()` | P 第 1 顺位 → E 第 1 顺位 → P 第 2 顺位 → P 第 3 顺位 | 非对称人数顺位自然延续 |

## 7. 不变量测试点（固定种子随机循环 200 场）
使用 `SeededRandomSource` 随机生成双方 1–5 名单位（随机合法不重复槽位、HP 20–120、ATK 5–40、DEF 0–20、SPD 1–20），跑完 `RunToEnd()` 并断言：
1. 每场均必然终止（`Outcome` 为 `PlayerWin` 或 `EnemyWin`）；
2. `PlayerWin` 时敌方全灭且我方至少 1 人存活；`EnemyWin` 时我方全灭且敌方至少 1 人存活；
3. `ActionLog.Count == PlayerTurnCount + EnemyTurnCount`；
4. 所有 `ActionLog` 记录中：`ActorTeam != Target` 阵营、`RawDamage >= 1`、`ActualDamage >= 0`、`ActualDamage <= RawDamage`；
5. `BattleEnded` 每场恰好触发 1 次，且在终局时 `PlayerUnits` 与 `EnemyUnits` 全员 `IsSlotLocked == true`。

## 8. 变异抽查清单（WorkBuddy 在临时改动中验证能否抓红灯）
逐项临时改坏以下 5 处，跑 `EditMode` 测试确认**必须失败**，测完立即还原：
1. 先手判断中 `playerSpd >= enemySpd` 改为 `playerSpd > enemySpd`（平局变敌先）→ 必须抓红灯（B02）；
2. 先手 SPD 求和去掉存活过滤（把死单位 SPD 算进去）→ 必须抓红灯（B03）；
3. 回合内出手前去掉 `actor.IsAlive` 二次检查（已死单位仍反击）→ 必须抓红灯（B05 / 不变量）；
4. `DefaultDamageCalculator` 去掉 `Math.Max(1, ...)` 保底（允许 0 或负伤害）→ 必须抓红灯（B06 / 不变量 4）；
5. `Initialize` 去掉同阵营 `SlotIndex` 重复校验 → 必须抓红灯（B10）。

## 9. 验收标准与 Git 提交规范
- Unity `6000.3.18f1` 批处理 `EditMode` 全绿（含 T01 71 + T02 54 + T03 41 + T04 新增用例，零编译 Warning）。
- 确认 `Assets/Scripts/StarGrid.Core.asmdef` 保持 `noEngineReferences: true`。
- **Git 提交建议**（不要暂存 `ProjectSettings.asset`）：
  - `feat(core): add BattlePipeline and DefaultDamageCalculator`
  - `test(core): add EditMode tests and mutation checks for T04`
  - （可选顺手提交此前更新的 `AGENTS.md` / `MVP_开发计划与任务看板_v1.0.md` 与 `docs/tasks/T04_BattlePipeline.md`）
- 收尾汇报格式：`新建/修改文件清单`、`测试结果（通过/失败数）`、`5 项变异抽查是否全部抓红`、`发现的隐患或 Bug`、`Git commit hash`。
