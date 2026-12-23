# T06：纯随机选精灵与 3 选 1 永久 Buff（Thin Slice）+ 整局闭环文字回放

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [文档索引](../CONTEXT_INDEX.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md)

## 1. 任务目标与设计原则
实现纯 C# 最小可跑的 **随机选精灵（限 5 只、不重复 ID）** 与 **战后 3 选 1 永久 Buff 叠加系统**，收口 MVP 全部纯 C# 核心层，并立刻通过 **固定种子整局闭环文字回放** 验证整体玩法节奏与数值。
- **关联策划案**：《策划执行单》v1.4（2.1 节 选精灵、2.2 节 选 Buff）
- **基线提交**：`6d221ce` / `db94d35` / `4cae8b6`（T05 已完成，281/281 通过，5/5 变异捕获）
- **核心原则（Thin Slice）**：不引入复杂条件解锁树或 SP 资源系统；聚焦 **ID 不重复随机抽取、生成后数值固定快照、永久叠加无撤销、纯函数加成计算**。

## 2. 本任务关联策划规则摘录（冷启动自包含）
1. **选精灵**：每局最多选 `maxDeployedUnits`（默认 `5`）只精灵，**不可重复选择同一 ID 精灵**。
2. **ID 对应固定数值**：生成时按模板/随机浮动定型为快照，一旦进入本局选择池后不再重新浮动。
3. **战后 3 选 1 永久 Buff**：
   - 每通关 1 关随机提供 **3 个不重复** 的强化项（例：全体 SPD+15%、全体 ATK/DEF 提升、九宫格相邻单位 DEF+2）。
   - Buff **永久生效、全局叠加、不可撤销或替换**。
4. **已定案项目规则（2026-12-23 用户确认）**：
   - 允许 0 伤害（`Math.Max(0, atk - def)`）+ 安全兜底 `MaxRounds`（如默认 `50`）。
   - 阵亡单位 HP 归 0 不销毁对象，保持隐身待机态（预留后续复活口子）。

## 3. 负责方与前置依赖
- **实现主责**：**Neon**（纯 C# 核心逻辑）
- **单测 / 变异验证 / 整局闭环文字回放 / Git 提交**：**WorkBuddy**
- **验收与看板同步**：**Gemini**
- **前置依赖**：T00–T05（已完成，`StarGrid.Core.asmdef` 保持 `noEngineReferences: true`）

## 4. 硬性规范与接口契约 / 文件范围
- 保持 `StarGrid.Core.asmdef` 的 **`noEngineReferences: true`**，零 `UnityEngine` 依赖。
- 所有内部可变集合一律 `private`，对外返回只读快照/视图。
- **不要改动**已有 `CharacterBase/`、`Core/Config/`、`Core/Grid/`、`Core/Combat/`、`Core/Stage/` 文件。

### 允许新建的文件
1. `Assets/Scripts/Core/Draft/SpriteDraftService.cs`（命名空间 `StarGrid.Core.Draft`）
   - `public sealed class UnitTemplate`（只读：`string UnitId`, `RoleType RoleType`, `int MaxHp`, `int Attack`, `int Defense`, `int Speed`）
   - `public sealed class SpriteDraftService`
     - 构造：`SpriteDraftService(IReadOnlyList<UnitTemplate> pool, IRandomSource random = null, IGameConfig config = null)`（`pool` 为 `null` 抛 `ArgumentNullException`；`pool` 内存在重复 `UnitId` 抛 `ArgumentException`）
     - 属性：`IReadOnlyList<UnitTemplate> SelectedUnits { get; }`、`int MaxSelectionCount { get; }`
     - `IReadOnlyList<UnitTemplate> RollUniqueCandidates(int count)`：从尚未选中的池中无放回随机抽取 `min(count, 可用数)` 个不重复 `UnitId` 候选。
     - `bool TryPick(string unitId)`：未满 `MaxSelectionCount`、在池内且未被选过时加入并返回 `true`；否则返回 `false`。
     - `bool TryRemove(string unitId)`、`void Clear()`。
2. `Assets/Scripts/Core/Buff/BuffSystem.cs`（命名空间 `StarGrid.Core.Buff`）
   - `public enum BuffEffectType { GlobalSpeedPercent, GlobalAttackFlat, GlobalDefenseFlat, GlobalMaxHpPercent, AdjacentDefenseFlat }`
   - `public sealed class BuffDefinition`（只读：`string BuffId`, `string DisplayName`, `BuffEffectType EffectType`, `double Value`, `string Description`）
   - `public readonly struct StatBonus`（只读：`int AttackFlat`, `int DefenseFlat`, `double SpeedPercent`, `double MaxHpPercent`）
   - `public sealed class BuffSystem`
     - 构造：`BuffSystem(IReadOnlyList<BuffDefinition> pool, IRandomSource random = null)`（`pool == null` 抛 `ArgumentNullException`；重复 `BuffId` 抛 `ArgumentException`）
     - 属性：`IReadOnlyList<BuffDefinition> ActiveBuffs { get; }`、`IReadOnlyList<BuffDefinition> CurrentChoices { get; }`（**无撤销/删除 API**）
     - `IReadOnlyList<BuffDefinition> RollChoices(int count = 3)`：从池中无放回随机抽取 `min(count, pool.Count)` 个候选并缓存在 `CurrentChoices`。
     - `bool ApplyChoice(string buffId)`：仅当 `buffId` 存在于 `CurrentChoices` 时，永久追加进 `ActiveBuffs` 并清空 `CurrentChoices` 返回 `true`（防同一轮连点重复领取）。
     - `StatBonus ComputeUnitBonus(int slotIndex, IReadOnlyDictionary<int, string> deployedSnapshot, int cols = 3)`：
       - 计算全局叠加加成；
       - `AdjacentDefenseFlat` 按 `GridCoord` 曼哈顿距离 `|r1-r2| + |c1-c2| == 1` 判断：每存在 1 个相邻已部署友军，叠加一次 `Value` 到 `DefenseFlat`（斜角不计入相邻）。
3. `Assets/Tests/EditMode/DraftAndBuffTests.cs`（由 **WorkBuddy** 编写，命名空间 `StarGrid.Tests.EditMode`）。
4. `Assets/Tests/EditMode/FullLoopSimulationTests.cs`（由 **WorkBuddy** 编写，纯 C# 整局闭环文字回放与冒烟统计）。

## 5. 黄金验收真值表
| 编号 | 场景 | 操作 | 预期结果 |
| :--- | :--- | :--- | :--- |
| D01 | 池含 8 个唯一 ID | `RollUniqueCandidates(5)` | 返回 5 个，ID 互不重复 |
| D02 | 同一 `unitId` | 连续 `TryPick(id)` 两次 | 第 1 次 `true`，第 2 次 `false`，已选 1 个 |
| D03 | 已选满 5 个 | `TryPick(第 6 个)` | `false`，已选仍为 5 个 |
| D04 | 池含重复 `UnitId` | 构造 `SpriteDraftService` | 抛 `ArgumentException` |
| D05 | 同 `IRandomSource` 固定种子 | 两次独立抽取 | 返回序列完全一致 |
| B01 | 池含 5 个 Buff | `RollChoices(3)` | 返回 3 个不重复 `BuffId` |
| B02 | 当前候选为 `[A, B, C]` | `ApplyChoice("A")` 后再 `ApplyChoice("A")` 或 `"B"` | 第 1 次 `true`（`ActiveBuffs` 含 A，候选清空）；第 2 次 `false` |
| B03 | 连续两轮选了两个 `GlobalSpeedPercent(0.15)` | `ComputeUnitBonus` | `SpeedPercent == 0.30`（永久叠加） |
| B04 | `AdjacentDefenseFlat(2)`，槽位 5 周围有 2 个友军（槽位 2、4） | `ComputeUnitBonus(5, snap)` | `DefenseFlat == 4`（斜角如 1 不算相邻） |
| B05 | 无任何 `Buff` 被选中 | `ComputeUnitBonus` | 全 0 |

## 6. 变异抽查清单（WorkBuddy 临时改坏验证抓红）
1. `TryPick` 去掉重复 `unitId` 检查 → 抓红（D02）；
2. `TryPick` 去掉 `>= MaxSelectionCount` 检查 → 抓红（D03）；
3. `ApplyChoice` 成功后不清空 `CurrentChoices`（允许同轮重复领）→ 抓红（B02）；
4. `AdjacentDefenseFlat` 把曼哈顿距离 `== 1` 改为切比雪夫距离 `<= 1`（把斜角算相邻）→ 抓红（B04）；
5. `ComputeUnitBonus` 叠加写成赋值覆盖而非累加 → 抓红（B03）。

## 7. 纯 C# 整局闭环文字回放验收点（`FullLoopSimulationTests.cs`）
1. 串起完整链路：`SpriteDraftService`（选 5 只不重复精灵）→ `GridFormation`（1–9 格自由布阵）→ `StageManager`（`Stage1 → Stage2 → Stage3 → Win/GameOver`）→ 每关 `BattlePipeline`（**测试层注入允许 0 伤害的 `Math.Max(0, atk - def)` 计算器 + `MaxRounds = 50` 兜底**）→ 通关后 `BuffSystem`（3 选 1 永久叠加）→ Stage3 挂载 `BossPhaseController`（记录 P1/P2/P3 阶段切换、闪避与过载）。
2. 输出 1–2 局可读文字战报（`TestContext.WriteLine`）：
   - 开局 5 只精灵（ID / 槽位 / 最终固定属性）；
   - 每关先手方、大回合数、双方小回合数、胜负原因（是否触发 `MaxRounds`）；
   - Boss 阶段切换节点（进入 P2/P3 的回合、闪避触发次数、过载层数）；
   - 每关战后摇出的 3 个 Buff 与实际选中项；
   - 终局状态与存活/阵亡（隐身待机）单位名单。
3. 批量冒烟统计：3 组固定种子各跑 20 局，断言 **0 异常、0 死循环（全部终止）**，汇报胜率与平均回合数。

## 8. 明确排除项
- 不实现稀有 Buff 解锁条件、SP 能量系统或 Unity UI（属于 **T07**）。
- **WorkBuddy 写单测时禁止修改 Neon 的业务实现**；若发现真 Bug 必须列出汇报。

## 9. Git 提交规范
- `feat(core): add SpriteDraftService and BuffSystem`
- `test(core): add EditMode tests, mutations, and full-loop simulation for T06`
- 不要暂存 `ProjectSettings.asset`。
- 收尾汇报格式：`新建/修改文件清单`、`测试结果（通过/失败数）`、`5 项变异抽查是否全部抓红`、`1 局完整文字战报节选 + 60 局冒烟统计`、`发现的隐患或 Bug`、`Git commit hash`。
