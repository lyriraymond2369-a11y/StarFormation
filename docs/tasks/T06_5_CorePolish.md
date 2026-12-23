# T06.5：核心小修单（允许 0 伤害 + P3 过载拆耦）与模拟案例测试流线表

> **快捷导航**：[AGENTS.md](../../AGENTS.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md) | [MVP 任务看板](../design/MVP_开发计划与任务看板_v1.0.md) | [T06 任务包](./T06_Draft_And_BuffSystem.md)

## 1. 任务目标
在进入 **T07（Unity UI 薄壳）** 前，收口闭环回放暴露的最后两处核心小偏差，并提供一张**模拟案例测试流线表**，方便作者逐项核对纯 C# 完整链路是否符合原始构想。
- **基线提交**：`7c682dd` / `abaaec3` / `940a15d`（T06 已完成，371/371 通过，5/5 变异捕获，60 局冒烟 78.3% 胜率）
- **硬性约束**：`StarGrid.Core.asmdef` 保持 **`noEngineReferences: true`**；改动范围严格限定在下述 2 个实现文件及对应测试文件。

## 2. 小修清单（仅 2 处）

### 小修 1：`DefaultDamageCalculator` 落实“允许 0 伤害”定案
- **目标文件**：`Assets/Scripts/Core/Combat/IDamageCalculator.cs`
- **改动**：
  - 将第 35 行 `return Math.Max(1, attacker.Attack - defender.Defense);` 改为 `return Math.Max(0, attacker.Attack - defender.Defense);`。
  - 同步更新 XML 注释：说明默认允许 0 伤害，依赖数值端“攻击略大于防御”及 `IGameConfig.MaxRounds` 安全兜底防止无限战斗死锁。
- **配套单测更新**（WorkBuddy）：
  - `BattlePipelineTests.cs` 中原 B06（`ATK=5, DEF=20`）及 `DefaultDamageCalculator` 单测断言从保底 `1` 改为允许 `0`（`RawDamage=0, ActualDamage=0, TargetRemainingHp=10`）；
  - 新增/保留一条“全 0 伤害互殴 + `MaxRounds=5`”测试，验证触发 `BattleOutcome.MaxRoundsReached` 而不会死循环；
  - 200 场随机战斗不变量测试兼容 `RawDamage >= 0`（并显式配置安全 `MaxRounds=50` 防极端随机高防组合）。

### 小修 2：`BossPhaseController` 拆分 P3 过载“叠层”与“纯查询算伤”
- **目标文件**：`Assets/Scripts/Core/Stage/BossPhaseController.cs`
- **改动**：
  - 新增 `public int AdvanceOverloadStack()`：
    - 仅 `_currentPhase == BossPhase.Phase3` 时执行 `_overloadStacks++`；
    - 返回当前 `_overloadStacks`（非 `Phase3` 不叠层，直接返回原值）。
  - 新增 `public int ComputeOverloadTickDamage(ICharacterBase target)`：
    - **纯查询，绝不修改 `_overloadStacks`**；
    - `target == null` 抛 `ArgumentNullException`；
    - 若 `_currentPhase != BossPhase.Phase3` 或 `target.MaxHp <= 0` 或 `_overloadStacks <= 0` 返回 `0`；
    - 否则按 `target.MaxHp * 0.05 * _overloadStacks` 计算，保留 `int.MaxValue` 溢出保护。
  - 保留原有 `AdvanceOverloadAndComputeTickDamage(ICharacterBase target)` 作为兼容封装（内部顺序：非 `Phase3` 返回 `0` → 判 `null` → `AdvanceOverloadStack()` → `ComputeOverloadTickDamage(target)`），保证 T05 旧用例零破坏；后续运行时与模拟统一使用拆分后的两个方法。
- **配套更新**（WorkBuddy）：
  - `StageFlowAndBossTests.cs` 新增测试：同一回合调用 `AdvanceOverloadStack()` 1 次后，对 5 名不同 `MaxHp` 的存活单位分别调用 `ComputeOverloadTickDamage`，验证 `OverloadStacks` 仍为 `1` 且每人按各自 `MaxHp` 结算；
  - `FullLoopSimulationTests.cs` 切换为直接调用默认 `DefaultDamageCalculator`（0 伤害）与拆分后的 `AdvanceOverloadStack()` + `ComputeOverloadTickDamage(target)`。

## 3. 模拟案例测试流线表（供作者核对构想）

> 以 **1 局完整标准跑局（3×3，限 5 人，允许 0 伤害，安全兜底 `MaxRounds = 50`）** 为主线，逐节点核对你的原始设计意图：

| 流程节点 | 模拟案例输入 | 预期行为（对照你的构想） | 对应模块 | 状态 / 备注 |
| :--- | :--- | :--- | :--- | :--- |
| **1. 造选手（开局抽选）** | 从 8+ 唯一 ID 池中抽取 5 只不重复精灵 | **ID 对应固定数值**：生成时按模板浮动定型为快照，选定后整局不再二次变动；禁止重复 ID，上限 5 只 | `SpriteDraftService` + `CharacterBase` | 待你核对 |
| **2. 九宫格自由布阵** | 将 5 只精灵自由摆入 `1..9` 号格（如 `1, 2, 3, 4, 5`） | 允许 1–9 格任意摆放，无阵型约束；禁止同槽叠加与重复单位；开战调用 `LockFormation()` / `LockSlot()` 后禁改 | `GridFormation` + `GameConfig` | 待你核对 |
| **3. 开战先手判定** | 对比敌我双方**存活单位** `SPD` 之和 | 总和高者先手；总和相同时**我方先手**；已阵亡单位 `SPD` 不计入 | `BattlePipeline` | 待你核对 |
| **4. 压缩顺位与交替出手** | 例：我方存活在 `3, 8`，敌方存活在 `2, 5`（我方先手） | 按 `SlotIndex` 升序压缩队列，交替出手 `P3 → E2 → P8 → E5`；空位与阵亡不占顺位；回合内被击杀跳过反击 | `BattlePipeline` | 待你核对 |
| **5. 横排顺位索敌** | 第 1/2/3 排分别索敌 | 同排优先，无存活先上后下（`1→2→3`，`2→1→3`，`3→2→1`）；同排升序取最左存活；跳过友军/阵亡/空位 | `RowPriorityTargetSelector` | 待你核对 |
| **6. 伤害结算（允许 0 伤）** | 常规 `ATK > DEF` 与极端 `ATK <= DEF` | 允许算出 **`0` 伤害**（不强行保底 `1` 点）；常规数值保证攻击略大于防御；极端打不动局靠 `MaxRounds=50` 安全判停不死循环 | `DefaultDamageCalculator` + `BattlePipeline` | **本单落实** |
| **7. 阵亡保留（隐身待机）** | 某单位 `HP` 首次归 `0` | **不销毁对象**，触发一次 `Died`；战斗行动、索敌、先手跳过它；对象留在队里，后续可接入显式 `Revive(hp)` | `CharacterBase` | 已预留口子 |
| **8. 战后 3 选 1 永久 Buff** | Stage1 / Stage2 通关后摇出 3 个不重复 Buff | 只能选当前 3 项之一，**永久叠加、不可撤销/替换**；防同轮连点重复领；相邻 DEF+2 按上下左右（曼哈顿距离=1）算 | `BuffSystem` | 待你核对 |
| **9. Stage3 Boss 三阶段** | Boss【九重齿轮主脑】从 100% → 66% → 33% → 0% | **P1**（>66%）→ **P2**（34–66%，偶数回合闪避）→ **P3**（≤33%，**每回合仅叠 1 层过载**，存活我方**每人按自身 `MaxHp` 独立算跳伤**） | `BossPhaseController` | **本单拆耦** |
| **10. 终局与状态流转** | `Stage1 → 2 → 3 → Win` 或任一关全灭 / 超 `MaxRounds` → `GameOver` | 双轨回合计数（大回合 + 双方小回合）准确；全灭即时结束；无异常、无死循环；可干净重开 `StartRun()` | `StageManager` + `BattlePipeline` | 待你核对 |

## 4. 验收标准与 Git 提交规范
- **变异抽查（3 项）**：
  1. `DefaultDamageCalculator` 改回 `Math.Max(1, ...)` → 抓红（B06 / 0 伤害用例）；
  2. `ComputeOverloadTickDamage` 内误加 `_overloadStacks++` → 抓红（单回合多人算伤层数不变用例）；
  3. `AdvanceOverloadStack` 在 `Phase1/2` 误叠层 → 抓红（非 P3 不叠层用例）。
- Unity `6000.3.18f1` 批处理 `EditMode` 全绿（0 warning），`StarGrid.Core.asmdef` 保持 `noEngineReferences: true`。
- **Git 提交建议**（不要暂存 `ProjectSettings.asset`）：
  - `fix(core): allow zero damage and split Boss P3 overload APIs`
  - `test(core): update tests and full-loop simulation for T06.5`
  - `docs: add T06.5 polish checklist and update T06 baseline`
