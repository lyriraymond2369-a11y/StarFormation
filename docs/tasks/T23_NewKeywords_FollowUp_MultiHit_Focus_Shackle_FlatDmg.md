# T23 任务包：新增 10 项核心战斗词条与结算机制（`T23_NewKeywords_FollowUp_MultiHit_Focus_Shackle_FlatDmg`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T21.1 任务包](./T21_1_ElementReactionRefinement.md) | [角色创建模板](../design/Character_Creation_Template.md)
> **基准基线**：T22 全部完成并入库（最新提交 `f58fbcc`，EditMode `761/761` 全绿，词条总数 `41` 项，`StarGrid.Core` 保持 `noEngineReferences: true`）。

---

## 1. 任务目标

新增 **10 项** 核心战斗词条（`KeywordCatalog` 总数 `41 -> 51`），并补齐词条解析、单位状态模型与 `BattlePipeline` 战斗结算钩子：

1. **`【连携】`**（`kw_assist_attack`）
2. **`【连携储备】`**（`kw_assist_reserve`）
3. **`【连击】`**（`kw_multi_hit`）
4. **`【群攻】`**（`kw_aoe_extra`）
5. **`【集中】`**（`kw_focus_redirect`，支持 `【集中-全体】` / `【集中-横向】` / `【集中-纵向】`）
6. **`【点数储备】`**（`kw_point_reserve`）
7. **`【灵力枷锁】`**（`kw_spirit_shackle`）
8. **`【枷锁抵抗】`**（`kw_shackle_resist`）
9. **`【固伤提升】`**（`kw_flat_dmg_up`）
10. **`【固伤降低】`**（`kw_flat_dmg_down`）

---

## 2. 硬性铁律（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core` 保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` / `UnityEditor`。
3. **封装与向后兼容**：可变字段一律 `private`；新增构造参数一律默认值/保留旧重载，**不得破坏既有 `761/761` EditMode 测试**。
4. **九宫格列主序**：前排 `1/2/3`、中排 `4/5/6`、后排 `7/8/9`：
   - **纵向（同列 / 同排位线）**：`{1,2,3}`（前排） / `{4,5,6}`（中排） / `{7,8,9}`（后排）——需与 `GridCoord` 列/排索引保持一致，代码注释显式标注。
   - **横向（同行）**：`{1,4,7}`（上行） / `{2,5,8}`（中行） / `{3,6,9}`（下行）。
5. **UI 符号规范**：统一使用 ASCII `>` 或中文文本，**严禁使用 `\u25B6`**。
6. **Git 排除项**：`ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声默认不提交。

---

## 3. 精确词条与机制契约

| # | 词条 ID | 中文名 | 叠层/上限 | 精确规则与边界处理 |
| :-: | :--- | :--- | :--- | :--- |
| 1 | `kw_assist_attack` | **`连携`** | 瞬时触发 | 在当前小回合**立即追加攻击 1 次**（反击与拉人统一使用此词条）。需设单小回合连携深度/次数上限（如 `MaxAssistDepth = 8`）防死循环。 |
| 2 | `kw_assist_reserve` | **`连携储备`** | 可叠加 | 自己出手**后**，若自身存在 `【连携储备】>= 1` 层，则消耗 `1` 层并立即获得 1 次 **`【连携】`**。 |
| 3 | `kw_multi_hit` | **`连击`** | 参数化（仅自身） | 仅对自身生效；`【连击-N】` 表示本次攻击额外对当前主目标追加攻击 `N` 次（`N=1` 即额外连击 1 次）。 |
| 4 | `kw_aoe_extra` | **`群攻`** | 参数化（仅自身） | 仅对自身生效；`【群攻-N】` 表示除当前主命中目标外，再从存活敌方中**无放回随机**攻击 `N` 个其他角色；若 `N > 敌方存活总人数 - 1`，超出部分改为再次攻击敌方**最前方（按 `RowPriorityTargetSelector` 顺位）**存活角色。 |
| 5 | `kw_focus_redirect` | **`集中`** | 同阵最多 1 个 | 将队友即将承受的伤害**全部转移到持有者身上**，支持 3 种参数形式：**`【集中-全体】`** / **`【集中-横向】`** / **`【集中-纵向】`**。同一阵营同一时间仅允许 1 个单位持有 `【集中】`（新施加时覆盖/移除旧持有者的 `【集中】`）；持有者阵亡时自动移除。 |
| 6 | `kw_point_reserve` | **`点数储备`** | 最多 1 层 | 在持有者**出手前**，消耗 `1` 层直接将其大招点数**充满至 `MaxUltimatePoints`**（上限钳制为 1 层）。 |
| 7 | `kw_spirit_shackle` | **`灵力枷锁`** | 最多 1 层 | 效果等同于**没有冰元素附着**的 `【冻结】`：下次轮到该单位出手时**取消本次出手并解除**，但在元素反应判定中**不**视同 `Cryo` 冰底。 |
| 8 | `kw_shackle_resist` | **`枷锁抵抗`** | 可叠加 | 受到 `【灵力枷锁】` 施加时，若持有层数 `>= 1`，则自动消耗 `1` 层**完全免疫/抵抗**本次 `【灵力枷锁】`。 |
| 9 | `kw_flat_dmg_up` | **`固伤提升`** | 参数化 | 造成（攻击端）或获得（防御端上下文支持时）的伤害**固定增加 `X` 点**（`【固伤提升-X】`）。建议按明确管线阶段叠加并在 `DamageModifierContext` 留清晰注释。 |
| 10 | `kw_flat_dmg_down` | **`固伤降低`** | 参数化 | 造成（攻击端）或获得（受击端）的伤害**固定降低 `X` 点**（`【固伤降低-X】`，最低钳制为 `0`，不出现负伤害）。 |

---

## 4. 模块改造范围

### 4.1 `KeywordCatalog.cs` & `KeywordTextParser.cs`
- 在 `KeywordCatalog.CreateDefault()` 注册全部 **10 项新词条**（总词条数 `41 -> 51`）。
- 扩展 `KeywordTextParser` 支持中文模式参数：
  - `【集中-全体】` / `【集中-横向】` / `【集中-纵向】`
  - 既有整数参数解析（`【连击-1】`、`【群攻-1】`、`【固伤提升-20】`、`【固伤降低-15】`）保持兼容。

### 4.2 `CharacterBase` / `ICharacterBase`（单位状态）
- 新增 `private` 状态与只读属性/受控方法（严禁公开 setter）：
  - `AssistReserveStacks`（可叠加，`AddAssistReserve` / `ConsumeAssistReserve`）
  - `FocusMode` 枚举（`None / All / Horizontal / Vertical`）及 `ApplyFocus` / `ClearFocus`
  - `HasPointReserve`（上限 1 层，`ApplyPointReserve` / `ConsumePointReserveOnTurnStart`）
  - `IsSpiritShackled`（上限 1 层，`ApplySpiritShackle` / `ConsumeSpiritShackleOnTurnStart`，内部先判定 `ShackleResistStacks > 0` 则消耗抵抗并拒绝挂载）
  - `ShackleResistStacks`（可叠加，`AddShackleResist`）
- 阵亡清理时同步清空上述战斗状态。

### 4.3 `DamageModifierContext` / `EffectDefinition` / `KeywordDamageModifier`
- 新增 `FlatDamageUp`（`kw_flat_dmg_up`）与 `FlatDamageDown`（`kw_flat_dmg_down`）固定数值加减通道：
  - 在最终乘区计算后执行 `+ flatUp - flatDown`，并 `Math.Max(0, ...)` 钳制（仍允许 0 伤害）。
  - 明确区分攻击方/受击方来源，保留 `T13/T14` 既有伤害结算测试零回归。

### 4.4 `BattlePipeline` / `BattleModels`
- **行动前检查**：
  1. 若 `IsFrozen` 或 `IsSpiritShackled` → 跳过本次出手并解除对应状态（`IsSpiritShackled` 不触发冰底元素反应）。
  2. 若 `HasPointReserve` → 消耗 1 层并将 `UltimatePoints` 充满至 `MaxUltimatePoints`。
- **伤害重定向（`【集中】`）**：
  - 在扣血前查询受击目标所属阵营当前唯一持有 `【集中】` 的存活队友；若符合 `All / Horizontal / Vertical` 覆盖范围且不是自身，则将本次伤害重定向至该 `【集中】` 持有者。
- **攻击附加阶段**：
  - `【连击-N】`：额外对主目标执行 `N` 次攻击结算。
  - `【群攻-N】`：从其余存活敌方无放回随机选目标（不足时超出次数改打最前方存活敌方）。
  - `【连携】`：立即执行 1 次追加攻击（受 `MaxAssistDepth = 8` 保护）。
- **行动后阶段**：
  - 若 `AssistReserveStacks > 0` → 消耗 `1` 层并触发 1 次 `【连携】`。
- `BattleCombatEvent` / `BattleActionRecord` 记录简洁 tag（如 `连携` / `连击` / `群攻` / `集中转移` / `灵力枷锁` / `枷锁抵抗` / `点数储备`）。

---

## 5. 验收标准（WorkBuddy EditMode 单测 + 变异抽查）

1. `StarGrid.Core` 保持 `noEngineReferences: true`；无 `\u25B6`。
2. 词条总数更新为 **51 项**（同步更新 `T12` / `T14.5` / `T20` / `T21` 中硬编码旧词条数的断言）。
3. 新增 `T23NewKeywordsTests.cs`，覆盖全部 10 项词条：
   - `KeywordTextParser` 正确解析 `【集中-全体/横向/纵向】`、`【连击-1】`、`【群攻-1】`、`【固伤提升-X】`、`【固伤降低-X】`。
   - `【连携储备】` 可叠加，自己出手后消耗 1 层并立即触发 1 次 `【连携】`（不死循环）。
   - `【连击-1】` 额外对主目标打 1 次。
   - `【群攻-1】` 随机打 1 个其他敌方；群攻数超出存活敌方数 `- 1` 时多余次数打最前方存活角色。
   - `【集中】` 三种范围（全体 / 横向 / 纵向）正确转移队友伤害；同阵营新施加覆盖旧持有者（同时最多 1 个）。
   - `【点数储备】` 最多 1 层，出手前消耗并充满大招点数。
   - `【灵力枷锁】` 最多 1 层、跳过下次出手并解除、**不**触发火融化等冰反应；`【枷锁抵抗】` 可叠加并在施加枷锁时消耗 1 层免疫。
   - `【固伤提升】` / `【固伤降低】` 精确加减且最低钳制为 0。
4. 至少执行 **4 处变异抽查**（如去掉 `【枷锁抵抗】` 免疫、允许同阵营双 `【集中】`、去掉 `【固伤降低】` 下限 0 钳制、让 `【灵力枷锁】` 误充当冰底）并确认全部捕获且已还原。
5. 全量 EditMode 绿灯，同步更新 `AGENTS.md` 至 **T23** 并提交（排除噪声文件）。
