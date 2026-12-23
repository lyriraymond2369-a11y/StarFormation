# T07.5：统一九宫格为列主序（对齐 Axure / UI 前中后排）

> **快捷导航**：[返回看板](../design/MVP_开发计划与任务看板_v1.0.md) | [AGENTS.md](../../AGENTS.md) | [T07 UI 任务包](./T07_UI_Presentation_Shell.md)

## 1. 任务目标与根因
- **根因**：`StarGrid.Core` 中 `GridCoord`（`Config.cs`）与 `CharacterBase.Row/Col`（`CharacterBase.cs`）采用**行主序**（`1,2,3` 为第 0 行，`4,5,6` 为第 1 行，`7,8,9` 为第 2 行），而 Axure 线框与 UI 棋盘（`GridSlotMapping.cs`）采用**列主序**（前排 `1,2,3`、中排 `4,5,6`、后排 `7,8,9`；即视觉横排为 `1-4-7`、`2-5-8`、`3-6-9`）。
- **导致现象**：实机战斗中敌方 `5`、`8` 号位直接跳过我方画面同一横排最前的 `2` 号位坦克，打到了中/后排的 `5`、`8` 号位。
- **修复目标**：将 `StarGrid.Core` 统一改为**列主序（前排 1/2/3、中排 4/5/6、后排 7/8/9）**，使逻辑横排与画面横排 100% 一致。

## 2. 修改范围（极简，严禁扩大）
1. **`Assets/Scripts/Core/Config/Config.cs` — `GridCoord`**：
   - 将 `Row` / `Col` 计算由行主序改为列主序（以 `rows = 3` 为默认竖排格数，或保留向后兼容构造参数）：
     - `Row = (slotIndex - 1) % rows`（`0` = 上排 `1/4/7`，`1` = 中排 `2/5/8`，`2` = 下排 `3/6/9`）
     - `Col = (slotIndex - 1) / rows`（`0` = 前排 `1/2/3`，`1` = 中排 `4/5/6`，`2` = 后排 `7/8/9`）
   - 同步更新 `GridCoord` 注释。
2. **`Assets/Scripts/CharacterBase/CharacterBase.cs` — `Row` / `Col` 属性**：
   - 与 `GridCoord` 保持完全一致：
     - `Row => (_slotIndex - 1) % GridRows`
     - `Col => (_slotIndex - 1) / GridRows`
3. **`Assets/Scripts/Core/Combat/RowPriorityTargetSelector.cs`**：
   - 校验：列主序下同一横排内 `SlotIndex` 升序本身即前排→中排→后排（`1 < 4 < 7`、`2 < 5 < 8`、`3 < 6 < 9`），`RowPriorityTargetSelector` 只需确认与新 `GridCoord` 构造函数参数语义一致（传 `rows` 或显式 `new GridCoord(slotIndex, _rows)`）。
4. **`Assets/Scripts/Core/Buff/BuffSystem.cs`**：
   - 曼哈顿距离 `== 1` 在转置下不变，仅确认 `GridCoord` 构造参数与新语义一致。

## 3. 明确排除项（Out of Scope）
- 不修改 UI 布局、不修改 `GridSlotMapping.cs`（UI 已经是正确的列主序）。
- 不修改 Buff 池内容、不修改 `SeededRandomSource` / `BuffSystem.RollChoices`。
- `StarGrid.Core.asmdef` 继续保持 `noEngineReferences: true`。

## 4. 黄金验收真值表

| `SlotIndex` | 期望 `Row`（0上/1中/2下） | 期望 `Col`（0前/1中/2后） | 语义 |
| :---: | :---: | :---: | :--- |
| 1 | 0 | 0 | 上排前排 |
| 2 | 1 | 0 | 中排前排 |
| 3 | 2 | 0 | 下排前排 |
| 4 | 0 | 1 | 上排中排 |
| 5 | 1 | 1 | 中排中排 |
| 6 | 2 | 1 | 下排中排 |
| 7 | 0 | 2 | 上排后排 |
| 8 | 1 | 2 | 中排后排 |
| 9 | 2 | 2 | 下排后排 |

- **索敌关键用例**：敌方 `5`（中排中）攻击我方存活 `[2, 5, 8]` 时，**必须先打 `2`（前排）**，严禁跳过 `2` 直打 `5` 或 `8`。
- **全量回归**：同步更新受旧行主序断言影响的 EditMode 测试（`CharacterBaseTests` / `RowPriorityTargetSelectorTests` / `GameConfigAndGridFormationTests` 等），全量 `433+` 测试全绿。
- **Git 提交规范**（WorkBuddy）：
  - `fix(core): switch GridCoord and CharacterBase Row/Col to column-major`
  - `test(core): update Row/Col and targeting tests for column-major grid`
