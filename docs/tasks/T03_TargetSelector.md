# T03：横排顺位索敌器 ITargetSelector

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [文档索引](../CONTEXT_INDEX.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md)

## 1. 任务目标与关联版本
定义并实现纯 C# 的横排顺位索敌契约 `ITargetSelector` 及其默认实现 `RowPriorityTargetSelector`，作为 T04（战斗调度器与伤害结算管线）的目标选择组件。
- **关联策划案**：《策划执行单》v1.4（2.4 节 全自动破阵 AI 策略、03 节 槽位编号与剔除规则）
- **基线提交**：`83e5e8a` / `aab4164`（T02 已完成，125/125 EditMode 单测通过，4/4 变异捕获）

## 2. 本任务关联策划规则摘录（冷启动自包含）
1. **横排优先级索敌**：攻击/技能优先攻击同横排的敌方精灵；若同横排无存活敌人，则先攻击上方横排，再攻击下方横排。
   - **第一排（Row 0，槽位 1/2/3）**：`1 → 2 → 3`（即 `Row 0 → Row 1 → Row 2`）
   - **第二排（Row 1，槽位 4/5/6）**：`2 → 1 → 3`（即 `Row 1 → Row 0 → Row 2`）
   - **第三排（Row 2，槽位 7/8/9）**：`3 → 2 → 1`（即 `Row 2 → Row 1 → Row 0`）
2. **动态行数泛化规则（兼容非 3×3 配置）**：
   - 先同排：`attackerRow`；
   - 再上方排（**由近到远**）：`attackerRow - 1, attackerRow - 2, ..., 0`；
   - 再下方排（**由近到远**）：`attackerRow + 1, attackerRow + 2, ..., rows - 1`。
   - *注：3 排时恰好严格等价于 `1→2→3`、`2→1→3`、`3→2→1`，避免把第 3 排误写为 `3→1→2`。*
3. **同排内选敌顺序（确定性 Tie-Breaker）**：同一横排内存在多个存活敌方时，按九宫格槽位编号 `SlotIndex` **升序**（等价于 `Col` 从左到右 `0 → 1 → 2`）取首个存活目标。
4. **剔除规则**：自动剔除空位、`null` 引用、阵亡单位（`!IsAlive` 或 `CurrentHp <= 0`）、同阵营单位（`TeamSide == attacker.TeamSide`）及越界槽位（`SlotIndex < 1 || SlotIndex > rows * cols`）。
5. **取消项**：不处理移动逻辑、不处理防御协同。

## 3. 负责方与前置依赖
- **实现主责**：**Neon**（纯 C# 核心逻辑）
- **单测 / 变异验证 / 规范审查 / Git 提交**：**WorkBuddy**
- **验收与看板同步**：**Gemini**
- **前置依赖**：T00、T01、T02（已完成，`StarGrid.Core.asmdef` 已启用 `noEngineReferences: true`）

## 4. 硬性规范与接口契约 / 文件范围

### 硬性规范
- 保持 `StarGrid.Core.asmdef` 的 **`noEngineReferences: true`**，零 `UnityEngine` 依赖。
- **纯函数无副作用**：索敌不得修改攻击者或任何候选单位的 `HP`、`SlotIndex`、`IsSlotLocked` 或事件状态，也不得修改或重排传入的 `candidates` 集合。
- **坐标计算统一复用 `StarGrid.Core.Grid.GridCoord`**（基于 `unit.SlotIndex` 与配置的 `cols` 换算 `Row / Col`，默认 3×3 下与 `ICharacterBase.Row / Col` 完全一致）。
- **不要改动** `Assets/Scripts/CharacterBase/`、`Assets/Scripts/Core/Config/`、`Assets/Scripts/Core/Grid/` 下已有文件。

### 允许新建的文件
- `Assets/Scripts/Core/Combat/ITargetSelector.cs`（命名空间 `StarGrid.Core.Combat`）
  ```csharp
  using System.Collections.Generic;

  namespace StarGrid.Core.Combat
  {
      /// <summary>
      /// 战斗目标选择器对外契约，基于攻击者与候选池选择首个合法攻击目标。
      /// </summary>
      public interface ITargetSelector
      {
          /// <summary>
          /// 为指定攻击者选择单个存活的敌方目标；无合法目标时返回 null。
          /// </summary>
          ICharacterBase SelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates);

          /// <summary>
          /// 尝试为指定攻击者选择单个存活的敌方目标；找到返回 true，否则 target 为 null 并返回 false。
          /// </summary>
          bool TrySelectTarget(ICharacterBase attacker, IReadOnlyList<ICharacterBase> candidates, out ICharacterBase target);
      }
  }
  ```
- `Assets/Scripts/Core/Combat/RowPriorityTargetSelector.cs`（命名空间 `StarGrid.Core.Combat`，实现 `ITargetSelector`）
  - **构造函数**：
    - `public RowPriorityTargetSelector()`：内部使用默认 `3×3`（或 `GameConfig.Default`）。
    - `public RowPriorityTargetSelector(IGameConfig config)`：`config == null` 抛 `ArgumentNullException`；缓存 `private readonly int _rows` 与 `private readonly int _cols`。
  - **关键边界语义**：
    - `attacker == null` 或 `!attacker.IsAlive` 或 `attacker.CurrentHp <= 0` 或攻击者 `SlotIndex` 越界（`< 1 || > _rows * _cols`）→ 返回 `null` / `false`。
    - `candidates == null` 或 `candidates.Count == 0` → 返回 `null` / `false`。
    - 候选过滤条件：非 `null`、与攻击者不同阵营（`candidate.TeamSide != attacker.TeamSide`）、存活（`candidate.IsAlive && candidate.CurrentHp > 0`）、槽位在 `[1, _rows * _cols]` 内。
    - 命中规则：按横排优先级顺序遍历；在首个存在合法候选的横排中，选出 `SlotIndex` 最小者返回。
    - 候选列表存在重复对象引用或乱序输入时，不抛异常且结果完全稳定一致。
- `Assets/Tests/EditMode/RowPriorityTargetSelectorTests.cs`（由 **WorkBuddy** 在 Neon 完成后编写，命名空间 `StarGrid.Tests.EditMode`）。

## 5. 明确排除项（Out of Scope）
- 不实现先手判定（存活 SPD 之和）、交替出手管线、伤害计算或回合计数（属于 **T04**）。
- 不实现关卡流转或 Boss 阶段/技能特殊目标机制（属于 **T05**）。
- 不实现 Unity UI、选中高亮或 `MonoBehaviour`（属于 **T07**）。
- 不修改已有 `CharacterBase`、`GameConfig`、`GridFormation` 及 `Config.cs`。
- **WorkBuddy 写单测时禁止修改 Neon 的业务实现**；若发现真 Bug 必须列出汇报。

## 6. 黄金验收真值表（防过拟合硬断言）

> 默认 `3×3` 网格：第 1 排（`Row 0`）槽位 `1, 2, 3`；第 2 排（`Row 1`）槽位 `4, 5, 6`；第 3 排（`Row 2`）槽位 `7, 8, 9`。除 T14 外均为我方（`Player`）攻击敌方（`Enemy`）。

| 场景编号 | 攻击者槽位 | 候选池状态（槽位: 阵营/存活） | 预期命中槽位 | 验证规则 |
| :--- | :--- | :--- | :--- | :--- |
| T01 | `1`（Row 0） | `3:E/活`, `2:E/活`, `4:E/活` | `2` | 第 1 排同排优先 + 同排 `SlotIndex` 升序 |
| T02 | `5`（Row 1） | `1:E/活`, `6:E/活`, `4:E/活`, `7:E/活` | `4` | 第 2 排同排优先 + 同排 `SlotIndex` 升序 |
| T03 | `9`（Row 2） | `1:E/活`, `4:E/活`, `8:E/活`, `7:E/活` | `7` | 第 3 排同排优先 + 同排 `SlotIndex` 升序 |
| T04 | `1`（Row 0） | `6:E/活`, `5:E/活`, `7:E/活` | `5` | 1 排空 → 选 2 排（`1→2→3`），同排升序取 `5` |
| T05 | `3`（Row 0） | `9:E/活`, `8:E/活`（1/2 排空） | `8` | 1、2 排空 → 回落 3 排，升序取 `8` |
| T06 | `5`（Row 1） | `7:E/活`, `3:E/活`（2 排空） | `3` | 2 排空 → 先上后下（`2→1→3`），取 1 排的 `3` |
| T07 | `4`（Row 1） | `9:E/活`（1/2 排空） | `9` | 1、2 排空 → 回落 3 排，取 `9` |
| T08 | `7`（Row 2） | `1:E/活`, `6:E/活`（3 排空） | `6` | 3 排空 → 先上近排（`3→2→1`），取 2 排的 `6` |
| T09 | `8`（Row 2） | `2:E/活`（2/3 排空） | `2` | 2、3 排空 → 回落 1 排，取 `2` |
| T10 | `1`（Row 0） | `1:E/死`, `2:E/活`, `4:E/活` | `2` | 剔除同排阵亡单位，取同排下一存活 |
| T11 | `1`（Row 0） | `1:P/活`, `2:P/活`, `4:E/活` | `4` | 剔除同阵营友军，跨排命中敌方 |
| T12 | `1`（Row 0） | `null`, `0:E/活`(越界), `10:E/活`(越界), `5:E/活` | `5` | 安全跳过 `null` 与越界槽位，不抛异常 |
| T13 | `null` / 阵亡 / 越界 | 任意候选；或攻击者合法但候选为 `null`/空/全死 | `null`（`Try` 返回 `false`） | 异常/空集合安全兜底 |
| T14 | `6`（Row 1，Enemy） | `7:P/活`, `3:P/活`, `5:E/活` | `3` | 敌方视角完全对称：跳过同为 `Enemy` 的 `5`，按 `2→1→3` 取 `3` |
| T15 | `1`（Row 0） | 与 T04 相同但倒序传入 `[7, 6, 5]` | `5` | 结果与候选输入顺序无关 |

## 7. 不变量测试点（固定种子随机循环 200 步）
使用 `SeededRandomSource` 随机生成攻击者（槽位 `1..9`、阵营随机、默认存活）与随机候选池（混合友军/敌军、存活/阵亡、随机槽位及偶发 `null`），每一步断言：
1. 若返回值 `target != null`，必满足：`target.IsAlive == true`、`target.CurrentHp > 0`、`target.TeamSide != attacker.TeamSide`、`target.SlotIndex` 在 `[1, rows * cols]` 内；
2. 选出目标所在横排的优先级，严格高于或等于候选池中所有其他合法敌方目标所在横排；
3. 在选出目标所在横排内，不存在 `SlotIndex` 更小的合法敌方目标；
4. **顺序无关性**：将同一候选池洗牌后再次调用，返回结果的 `InstanceId` 严格相同；
5. **纯函数性**：调用前后攻击者与所有候选单位的 `CurrentHp`、`SlotIndex`、`IsSlotLocked` 以及原候选列表元素顺序均未改变。

## 8. 变异抽查清单（WorkBuddy 在临时改动中验证能否抓红灯）
逐项临时改坏以下 5 处，跑 `EditMode` 测试确认**必须失败**，测完立即还原：
1. 将第 2 排搜索顺序从 `2 → 1 → 3` 改为 `2 → 3 → 1`（先下后上）→ 必须抓红灯（T06 / T14 / 不变量 2）；
2. 将第 3 排搜索顺序从 `3 → 2 → 1` 改为 `3 → 1 → 2`（上方排从远到近）→ 必须抓红灯（T08 / 不变量 2）；
3. 去掉存活判断（允许 `CurrentHp <= 0` 或 `!IsAlive` 入选）→ 必须抓红灯（T10 / T13 / 不变量 1）；
4. 去掉同阵营过滤（允许友军入选）→ 必须抓红灯（T11 / 不变量 1）；
5. 将同排选敌从 `SlotIndex` 升序改为取候选列表首个匹配（依赖输入顺序）→ 必须抓红灯（T01 / T04 / T05 / T15 / 不变量 3 / 不变量 4）。

## 9. 验收标准与 Git 提交规范
- Unity `6000.3.18f1` 批处理 `EditMode` 全绿（含 T01 的 71 项 + T02 的 54 项 + T03 新增用例，零编译 Warning）。
- 确认 `Assets/Scripts/StarGrid.Core.asmdef` 保持 `noEngineReferences: true`。
- **Git 提交建议**（不要暂存 `ProjectSettings.asset`）：
  - `feat(core): add ITargetSelector and RowPriorityTargetSelector`
  - `test(core): add EditMode tests and mutation checks for T03`
- 收尾汇报格式：`新建/修改文件清单`、`测试结果（通过/失败数）`、`5 项变异抽查是否全部抓红`、`发现的隐患或 Bug`、`Git commit hash`。
