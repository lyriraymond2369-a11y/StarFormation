# T02：GameConfig 与 GridFormation 实现

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [文档索引](../CONTEXT_INDEX.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md)

## 1. 任务目标与关联版本
实现 `Assets/Scripts/Core/Config/Config.cs` 中已定义的 `IGameConfig` 与 `IGridFormation` 纯 C# 运行时类，作为九宫格自由布阵与全局可配置规则的基础模块。
- **关联策划案**：《策划执行单》v1.4（2.3 节、04 节）
- **基线提交**：`b058f4f`（T01 已完成，71/71 EditMode 单测通过）

## 2. 本任务关联策划规则摘录（冷启动自包含）
1. **九宫格结构**：默认 `rows = 3`、`cols = 3`，槽位编号 `1..9`（从左到右、从上到下）；坐标换算复用 `GridCoord`（`Row = (slotIndex - 1) / cols`，`Col = (slotIndex - 1) % cols`）。
2. **完全自由布阵**：取消阵型约束，允许在 `1..Rows*Cols` 内任意空位部署，最多部署 `maxDeployedUnits`（默认 `5`）个单位。
3. **禁止重复部署**：同一 `unitInstanceId` 不能同时占据两个槽位；同一槽位不能同时放置两个单位。
4. **战斗期锁定**：调用 `LockFormation()` 后进入锁定态，后续 `CanDeploy` / `TryDeploy` / `TryRemove` 一律拒绝修改，防止战斗中换位或增删。
5. **可配置参数**：`maxDeployedUnits`（默认 `5`）、`rows`（默认 `3`）、`cols`（默认 `3`）、`totalStages`（默认 `3`）、`maxRounds`（默认 `0`，`<= 0` 表示无回合上限）。

## 3. 负责方与前置依赖
- **实现主责**：**Neon**（纯 C# 核心逻辑）
- **单测 / 变异验证 / 规范审查 / Git 提交**：**WorkBuddy**
- **验收与看板同步**：**Gemini**
- **前置依赖**：T00、T01（已完成，`StarGrid.Core.asmdef` 已启用 `noEngineReferences: true`）

## 4. 硬性规范与接口契约 / 文件范围

### 硬性规范
- 保持 `StarGrid.Core.asmdef` 的 **`noEngineReferences: true`**，零 `UnityEngine` 依赖。
- 所有内部状态字段与集合一律 `private`；`GetDeployedSnapshot()` 必须返回**只读拷贝/快照**，外部强转或修改原字典均不得污染内部状态。
- **不要改动** `Assets/Scripts/CharacterBase/` 下已有文件；**不要修改** `Config.cs` 中既有接口签名。

### 允许新建的文件
- `Assets/Scripts/Core/Config/GameConfig.cs`（命名空间 `StarGrid.Core.Config`，实现 `IGameConfig`）
  - 构造参数带默认值：`rows = 3, cols = 3, maxDeployedUnits = 5, totalStages = 3, maxRounds = 0`。
  - 参数校验：`rows <= 0`、`cols <= 0`、`maxDeployedUnits <= 0`、`maxDeployedUnits > rows * cols`、`totalStages <= 0` 时抛 `ArgumentOutOfRangeException`；`maxRounds` 允许 `<= 0`（表示无限制）。
  - 提供静态默认实例或便捷工厂（可选）：`GameConfig.Default`。
- `Assets/Scripts/Core/Grid/GridFormation.cs`（命名空间 `StarGrid.Core.Grid`，实现 `IGridFormation`）
  - 推荐构造函数：`public GridFormation(IGameConfig config)`（`config == null` 抛 `ArgumentNullException`），也可提供 `GridFormation(int rows, int cols, int maxDeployedUnits)` 重载。
  - 提供只读属性 `IsLocked`（可选扩展，不破坏 `IGridFormation`）。
  - **关键方法语义**：
    - `CanDeploy(string unitInstanceId, int slotIndex)`：仅校验，不修改状态。以下任一情况返回 `false`：已锁定、`string.IsNullOrWhiteSpace(unitInstanceId)`、`slotIndex < 1 || slotIndex > Rows * Cols`、该槽位已被占用、该单位已在其他槽位部署、当前已部署人数 `>= MaxDeployedUnits`。
    - `TryDeploy(string unitInstanceId, int slotIndex)`：当 `CanDeploy(...)` 为 `true` 时写入并返回 `true`；否则不改动内部状态并返回 `false`。
    - `TryRemove(int slotIndex)`：已锁定、槽位越界或槽位为空时返回 `false`；否则移除并返回 `true`。
    - `LockFormation()`：幂等锁定，重复调用不抛异常。
    - `TryGetUnitAt(int slotIndex, out string unitInstanceId)`：越界或空位返回 `false` 且 `unitInstanceId = null`；占用则返回 `true`。
    - `GetDeployedSnapshot()`：返回当前已部署的 `slotIndex -> unitInstanceId` 只读快照（后续布阵变化不得影响已返回的快照对象）。
- `Assets/Tests/EditMode/GameConfigAndGridFormationTests.cs`（由 **WorkBuddy** 在 Neon 完成后编写，命名空间 `StarGrid.Tests.EditMode`）。

## 5. 明确排除项（Out of Scope）
- 不实现 `ITargetSelector` 横排索敌器（属于 **T03**）。
- 不实现先手判定、交替出手或伤害结算（属于 **T04**）。
- 不实现拖拽 UI 或 Unity `MonoBehaviour`（属于 **T07**）。
- 不修改 `CharacterBase` 的 `SetSlotIndex` 或 `RoleAttributeTemplates`。
- **WorkBuddy 写单测时禁止修改 Neon 的业务实现**；若发现真 Bug 必须列出汇报。

## 6. 黄金验收真值表（防过拟合硬断言）

| 场景编号 | 前置状态（默认 3×3，上限 5） | 操作 | 预期返回值 | 预期内部状态 |
| :--- | :--- | :--- | :--- | :--- |
| G01 | 新建 `GameConfig()` | 读取属性 | `Rows=3, Cols=3, MaxDeployedUnits=5, TotalStages=3, MaxRounds=0` | — |
| G02 | 构造非法配置 | `rows=0` / `cols=-1` / `maxDeployedUnits=0` / `maxDeployedUnits=10` / `totalStages=0` | 抛 `ArgumentOutOfRangeException` | — |
| G03 | 构造 `maxRounds=-1` | 读取 `MaxRounds` | `-1`（合法，表示无上限） | — |
| F01 | 空阵，未锁定 | `CanDeploy("u1", 0)` / `CanDeploy("u1", 10)` | `false` | 已部署 0 |
| F02 | 空阵，未锁定 | `CanDeploy(null, 1)` / `CanDeploy("  ", 1)` | `false` | 已部署 0 |
| F03 | 空阵，未锁定 | `TryDeploy("u1", 1)` | `true` | `{1: "u1"}` |
| F04 | `{1: "u1"}`，未锁定 | `TryDeploy("u2", 1)`（槽位已占） | `false` | 仍为 `{1: "u1"}` |
| F05 | `{1: "u1"}`，未锁定 | `TryDeploy("u1", 2)`（重复单位） | `false` | 仍为 `{1: "u1"}` |
| F06 | 已部署 5 个单位（槽位 1–5） | `CanDeploy("u6", 6)` / `TryDeploy("u6", 6)` | `false` | 仍为 5 个 |
| F07 | `{1: "u1", 5: "u5"}` | `TryRemove(5)` 后 `TryDeploy("u6", 5)` | `true`, `true` | `{1: "u1", 5: "u6"}` |
| F08 | `{1: "u1"}` | 重复 `TryRemove(1)` 两次 | 第 1 次 `true`，第 2 次 `false` | 空阵 |
| F09 | `{1: "u1"}`，已 `LockFormation()` | `CanDeploy("u2", 2)` / `TryDeploy("u2", 2)` / `TryRemove(1)` | 全部 `false` | 仍为 `{1: "u1"}` |
| F10 | `{1: "u1"}` | 取 `snap = GetDeployedSnapshot()`，再 `TryDeploy("u2", 2)` | `snap.Count == 1`，新快照 `Count == 2` | 快照隔离 |
| F11 | `GridCoord(slot, 3)` | `slot=1, 5, 9` | `(0,0), (1,1), (2,2)` | 与 `CharacterBase` 一致 |
| F12 | 非默认配置 `rows=2, cols=4, maxDeployedUnits=3` | `TryDeploy("u1", 8)`、`TryDeploy("u2", 9)` | `true`, `false` | 支持动态尺寸 |

## 7. 不变量测试点（固定种子随机循环 200 步）
使用 `SeededRandomSource` 随机交错执行 `TryDeploy` / `TryRemove` / `LockFormation`，每一步断言：
1. `GetDeployedSnapshot().Count <= MaxDeployedUnits`；
2. 所有已部署 `slotIndex` 均在 `[1, Rows * Cols]` 内；
3. 所有已部署 `unitInstanceId` 互不重复（值集合去重后数量等于 `Count`）；
4. 一旦调用过 `LockFormation()`，后续快照与锁定瞬间**完全一致**，且所有写操作均返回 `false`。

## 8. 变异抽查清单（WorkBuddy 在临时改动中验证能否抓红灯）
逐项临时改坏以下 4 处，跑 `EditMode` 测试确认**必须失败**，测完立即还原：
1. `CanDeploy` 去掉 `>= MaxDeployedUnits` 检查 → 必须抓红灯（F06 / 不变量 1）；
2. `CanDeploy` 去掉重复 `unitInstanceId` 检查 → 必须抓红灯（F05 / 不变量 3）；
3. `TryRemove` 去掉 `_isLocked` 检查 → 必须抓红灯（F09 / 不变量 4）；
4. `GetDeployedSnapshot()` 改为直接返回内部字典引用 → 必须抓红灯（F10）。

## 9. 验收标准与 Git 提交规范
- Unity `6000.3.18f1` 批处理 `EditMode` 全绿（含 T01 的 71 项 + T02 新增用例，零编译 Warning）。
- 确认 `Assets/Scripts/StarGrid.Core.asmdef` 保持 `noEngineReferences: true`。
- **Git 提交建议**（不要暂存 `ProjectSettings.asset`）：
  - 实现 + 单测分步或合并提交：
    - `feat(core): implement GameConfig and GridFormation`
    - `test(core): add EditMode tests and mutation checks for T02`
- 收尾汇报格式：`新建/修改文件清单`、`测试结果（通过/失败数）`、`4 项变异抽查是否全部抓红`、`发现的隐患或 Bug`、`Git commit hash`。
