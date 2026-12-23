# T06.6：极简小补丁（角色池关间追加 + 关间解锁重摆）

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md) | [T06 任务包](./T06_Draft_And_BuffSystem.md) | [T06.5 小修单](./T06_5_CorePolish.md)

## 1. 任务目标
在进入 **T07（Unity UI 薄壳）** 前，补齐最后两个轻量能力，使纯 C# 核心层完全满足作者确认的完整玩法构想：
1. **角色池（Roster）关间追加**：开局 8+ 角色直接进入持有池，每通关 1 关可向池中追加新角色（原池保留，防重复 `UnitId`）。
2. **关间重新布阵 / 换人**：战斗结束后支持解锁阵型容器，重新调整站位或替换上阵角色（仍受 `MaxDeployedUnits` 上限与防重规则约束）。

## 2. 改动范围（仅 2 个文件，约 20 行）
1. `Assets/Scripts/Core/Grid/GridFormation.cs`
   - 新增 `public void UnlockFormation()`：幂等置 `_isLocked = false`，仅用于关间重新布阵/换人（不改动 `IGridFormation` 接口签名，保证 T02 兼容性）。
2. `Assets/Scripts/Core/Draft/SpriteDraftService.cs`
   - 新增只读属性 `public IReadOnlyList<UnitTemplate> Roster => Array.AsReadOnly(_pool.ToArray());`（对外导出当前完整持有角色池只读快照）。
   - 新增 `public bool TryAddToPool(UnitTemplate template)`：
     - `template == null` 抛 `ArgumentNullException`；
     - `UnitId` 已存在时返回 `false`（不覆盖原快照数值，遵守“ID 对应固定数值”定案）；
     - 否则加入 `_pool` 与 `_poolById` 并返回 `true`。

## 3. 硬性约束
- `StarGrid.Core.asmdef` 保持 **`noEngineReferences: true`**。
- 不改动 `IGridFormation`、`CharacterBase`、`BattlePipeline`、`BossPhaseController`、`StageManager`、`BuffSystem`。
- 先手判定（开战算一次全程固定不变）、单人交替出手、完整大回合（等双方存活单位出完）、允许 0 伤害 + `MaxRounds` 兜底均已核对一致，**本单不动**。

## 4. 验收点与变异抽查（WorkBuddy）
1. `GridFormationTests` 补充：`LockFormation()` 后 `TryRemove` / `TryDeploy` 均 `false` → 调用 `UnlockFormation()` 后可正常移除旧单位、换入新单位或调整槽位 → 再次 `LockFormation()` 后重新禁改。
2. `DraftAndBuffTests` 补充：
   - 初始 8 只角色均可在 `Roster` 读取；
   - `TryAddToPool(newUnit)` 返回 `true` 且 `Roster.Count` 变为 `9`，原 8 只角色快照不变；
   - `TryAddToPool(duplicateIdUnit)` 返回 `false`，不覆盖原数值；
   - 新增角色可立即被 `TryPick` 选入上阵。
3. **2 项变异抽查**：
   - `UnlockFormation()` 留空不改 `_isLocked` → 必须抓红；
   - `TryAddToPool` 去掉重复 `UnitId` 检查 → 必须抓红。
4. Git 提交（不要暂存 `ProjectSettings.asset`）：
   - `feat(core): add UnlockFormation and Roster growth support`
   - `test(core): add EditMode tests and mutations for T06.6`
