# T08 任务包：扩充 Buff 池与战斗可读性（`T08_BuffPool_And_CombatReadability`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [MVP 开发计划与任务看板 v1.0](../design/MVP_开发计划与任务看板_v1.0.md)  
> **基准基线**：T00–T07.5 已完成（EditMode `436/436` 绿灯，`StarGrid.Core` 保持 `noEngineReferences: true`，九宫格统一为列主序：前排 `1/2/3`、中排 `4/5/6`、后排 `7/8/9`；`MainBattle.unity` 已接 MP4 动态背景、去黑底发光棋盘并跑通 3 关试玩）。

---

## 1. 任务目标与关联版本

- **目标版本**：MVP-v1.1 / Task `T08`
- **核心目标**：
  1. **扩充 Buff 池（Core）**：在现有 T06 `BuffSystem` 基础上，将战后 3 选 1 永久 Buff 池扩充至具有清晰流派区分度与站位协同（列主序前/中/后排）的组合，并对外暴露可读的 Buff 元数据与触发标记。
  2. **战斗可读性（Core 事件契约 + UI 薄壳）**：补齐战斗事件中的可读性字段（伤害/0 伤/治疗/Buff 触发标签/先手与行动顺位/Boss 阶段与 P3 过载层数），并在 `MainBattle.unity`（PC `16:10`，`1920×1200`）落地飘字、行动顺位提示、站位索敌高亮、已选 Buff 栏与可折叠战斗日志。
- **验收目标**：不破坏既有 T00–T07.5 全部 `436` 项测试；新增 T08 EditMode 单测全绿 + 变异抽查全捕获；人工在 Unity Play 模式下可直观分辨“谁先手、谁打谁、为何打出 0 伤/额外伤、Boss 何时切阶段与叠过载、当前叠加了哪些永久 Buff”。

---

## 2. 本任务关联策划规则摘录（冷启动自包含）

1. **造选手与属性**：单个实例 ID 对应一组数值（生成时带随机浮动，生成后保持不变）；永久 Buff 按规则叠加，不得破坏原实例不可变引用契约。
2. **伤害与防死循环**：允许 `0` 伤害（基础公式 `Math.Max(0, atk - def)`）；依赖 `MaxRounds` 安全上限兜底，**新增 Buff 不得制造无限循环或负生命/负防御异常**。
3. **阵亡与复活预留**：HP 归 `0` 不销毁对象，保持待机/隐身态（跳过行动、索敌、先手 SPD 求和），为后续 `Revive(int hp)` 预留兼容；持续类/条件类 Buff 在结算时必须跳过阵亡单位。
4. **先手与交替出手**：开战时按存活单位 SPD 总和定先手（同分我方先），**战斗全程先手不变**；保持单人交替出手（`P1→E1→P2→E2→...`）；完整大回合需等双方存活单位全部出手完毕（除非中途一方全灭）。
5. **九宫格列主序与索敌**：前排 `1/2/3`、中排 `4/5/6`、后排 `7/8/9`；横排同排优先，无存活时先上后下（`1→2→3`，`2→1→3`，`3→2→1`），例如敌方 `5` 打我方 `[2,5,8]` 必先命中 `2`。
6. **角色池与关间重摆**：每关通关后向 `Roster` 追加新角色（原池保留），允许重摆与替换上阵（上限 `5` 人）；**已选永久 Buff 必须对现有及后续入队/上阵单位保持一致且可预测的生效范围**（明确标注是“全队/Roster 永久”还是“仅前/中/后排生效”）。
7. **纯随机与确定性**：战后 3 选 1 抽取必须复用 `IRandomSource`，同一轮 3 个候选 Buff **ID 不得重复**；严禁引入 `UnityEngine.Random`。
8. **Boss 三阶段**：Stage 3 Boss 按血量阈值切换 P1/P2/P3；P3 过载每回合仅叠 `1` 层且按各自 `MaxHp` 独立算伤，新增 Buff 触发日志不得混淆普通攻击伤害与过载伤害。

---

## 3. 负责方与前置依赖

| 角色 | 本任务职责 | 明确边界 |
| :--- | :--- | :--- |
| **Gemini** | 任务包定稿、契约审查、验收核对、更新看板与 Git 基线记录 | 不替代编写大段重复单测与编辑器手工连线 |
| **Neon** | ① 在 `StarGrid.Core` 扩充 `BuffSystem` 与可读性事件/日志字段；② 编写 T08 UI 表现层脚本（飘字、顺位条、Buff 栏、索敌高亮、日志面板） | 保持 `StarGrid.Core` `noEngineReferences: true`；对齐现有命名，不擅自推翻 T02–T07.5 已有公共接口 |
| **Unity AI Assistant** | 在 `MainBattle.unity` 搭建/连线 UI 节点（飘字容器、行动顺位条、Buff 展示栏、日志滚动面板）、核对 `1920×1200` 16:10 锚点与 Console 报错排查 | **严禁修改 `StarGrid.Core` 及 `Assets/Scripts/Core/` 下任何代码** |
| **WorkBuddy** | 编写 T08 EditMode 单元测试（Buff 池、站位协同、叠加/确定性、事件字段、60 局冒烟回归）、执行变异测试抽查、规范审查并提交 Git | 不拍板玩法规则变更 |

**前置依赖**：`T00`–`T07.5` 全部已合入并通过 `436/436` EditMode 测试。

---

## 4. 硬性规范与接口契约 / 文件范围

### 4.1 架构红线
- `StarGrid.Core`（`Assets/Scripts/StarGrid.Core.asmdef`）必须继续保持 **`noEngineReferences: true`**，零 `UnityEngine` 引用。
- 可变状态字段一律 **`private`**，外部通过只读属性/接口交互（`ICharacterBase`、`IAttribute`、`IGameConfig`、`IGridFormation`、`ITargetSelector`）。
- 仅对齐并向后兼容现有 `Assets/Scripts/Core/Buff/BuffSystem.cs`、`Assets/Scripts/Core/Combat/BattleModels.cs` 与 `BattlePipeline.cs`（开工前 Neon 需先核对现有类型名与事件签名，避免重复造轮子）。

### 4.2 A 部分：扩充 Buff 池（`StarGrid.Core`）

建议将 Buff 池扩充至 **至少 12 个可独立抽取的永久 Buff**（保留 T06 既有 Buff 不破坏旧测试断言），覆盖 4 类清晰定位：

1. **基础数值类（Flat / Percent）**
   - 攻击强化（固定值 / 百分比，如 `ATK +X` 或 `ATK +X%`）
   - 生命强化（`MaxHp +X` 或 `+X%`，同时按语义同步或明确开战满血规则）
   - 防御强化（`DEF +X`）
   - 速度强化（`SPD +X`，影响开战先手 SPD 总和比较）
2. **列主序站位协同类（依赖 `CharacterBase.Row/Col`）**
   - **前排壁垒**：仅对前排（槽位 `1/2/3`）存活单位提供 `DEF` 或减伤加成
   - **中排策应**：仅对中排（槽位 `4/5/6`）存活单位提供 `ATK` 或速度加成
   - **后排齐射**：仅对后排（槽位 `7/8/9`）存活单位提供额外 `ATK` 加成
   - *不变量*：关间重摆（T06.6）后，站位类 Buff 必须依据**新站位**动态重算，不得残留旧槽位加成。
3. **条件触发 / 节奏类**
   - **先手突袭**：开战首个大回合（或我方处于 `FirstMover` 时）攻击附加额外伤害
   - **坚韧反击 / 低血护体**：单位当前 HP 低于设定阈值（如 `≤ 50% MaxHp`）时获得固定减伤或攻击加成
   - **回合续航**：每个完整大回合开始或单位行动前恢复少量 `HP`（不超过 `MaxHp`，**阵亡单位禁止回血**）
4. **反制 / 破防类**
   - **破甲锋芒**：结算伤害时忽略目标部分 `DEF`（下限仍为 `0`，不得出现负防御反增伤越界）
   - **战意叠层**：每次触发普攻造成 `> 0` 伤害时提供可控、有上限的增益（避免无上限滚雪球）

**Buff 元数据与抽取契约（UI 可读）**：
- 每条 Buff 定义需提供只读描述字段：`Id`、`DisplayName`、`Category`、`ScopeText`（如“全队”/“前排 1/2/3”）、`Description`、`MaxStacks`（如无上限则显式约定）与可选 `TriggerTag`。
- 战后 3 选 1 接口：
  - 使用注入的 `IRandomSource` 抽取；
  - 若可用候选 ≥ 3，返回的 3 个 Buff `Id` 必须互不相同；
  - 达到 `MaxStacks` 的 Buff 应从后续抽取池自动剔除；
  - 当候选不足 3 个时安全返回实际剩余数量，不死循环、不抛异常。

### 4.3 B 部分：战斗可读性（Core 事件契约 + UI 薄壳）

**Core 层（`BattleModels.cs` / `BattlePipeline.cs`）**：
- 在既有战斗日志/事件结构中补充可读字段（或新增只读 DTO/事件载荷，保持向后兼容）：
  - `RoundIndex`（大回合号）、`TurnIndex`（回合内行动序号）、`FirstMover`（本场固定先手阵营）
  - `AttackerSide` / `AttackerSlot`（`1..9`）、`TargetSide` / `TargetSlot`（`1..9`）
  - `EventKind`（如：`Attack` / `ZeroDamage` / `Heal` / `BuffTriggered` / `BossPhaseChanged` / `OverloadTick` / `UnitDefeated`）
  - `RawAmount`、`FinalAmount`、`RemainingHp`、`MaxHp`
  - `TriggerTags`（本步触发的 Buff ID / 名称列表，无则为空集合）
  - `OverloadStacks`（仅 `OverloadTick` 或 Boss P3 相关事件携带）

**UI 薄壳层（`Assets/Scripts/UI/` 及 `MainBattle.unity`）**：
- 维持 `16:10`（`1920×1200`）Axure 线框布局与 `#0F172A` / `#1E293B` 极简几何发光风格（兼容已接入的 MP4 动态背景与去黑底棋盘）。
- **已定稿 Axure 页面与 T08 落地要求**（仅订阅事件与读取只读接口）：
  1. **`combatpage`（战斗中界面）**：
     - 顶部三段式：**我方角色攻击队列**（左） | **完整大回合数计数 `R{n}`**（中，可同步带先手方标识） | **敌方角色攻击队列**（右），高亮当前行动单位并剔除阵亡单位；
     - 棋盘层：双列主序九宫格（我方 `7-4-1 / 8-5-2 / 9-6-3`，敌方 `1-4-7 / 2-5-8 / 3-6-9`）、**攻击/受击槽位高亮**与**分类飘字**（普通伤害 / `0` 伤灰白格挡 / 青绿治疗 / Buff 短标签 / Boss 阶段与过载 `xN`）；
     - **悬停角色描述浮动窗（Hover Tooltip）**：`combatpage` 不摆常驻两侧 Buff 描述栏，改为鼠标悬停到任一角色单格时弹出浮动窗（显示角色基础属性与当前生效的 Buff/Debuff 名称、层数与说明）；
     - 右下角保留 **跳过** 按钮。
  2. **`choosebuffpage`（战后 3 选 1 永久 Buff 弹窗）**：居中标题“选择Buff” + 三张并列卡片（`Buff名称`、`ScopeText/Category`、`Buff描述`、当前/上限层数）+ 右上角关闭 `×`（*实现前确认：`×` 是否允许跳过本轮 Buff 选牌，否则默认隐藏或改为必选*）。
  3. **`combatoverpage`（战斗结果弹窗）**：居中显示“战斗结果 Win/Lose”及两个纵向按钮（Win：`下一关 / 返回主界面`；Lose：`重新开始 / 返回主界面`）。
  4. **`levelrulepage`（关卡规则弹窗）**：由 `mainpage` 右下角“关卡规则”按钮打开，显示当前“关卡名 / 关卡描述”与右上角 `×` 关闭。
  5. **`deploypage`（玩家布阵界面）**：左侧“我方 Buff 及 Debuff”竖栏、棋盘上方“我方速度”与“**上阵人数计数 `X / 5`**”、左侧列主序九宫格、下方明确 **保存** 按钮、右侧可滚动 4×4 角色池（支持拖拽/点选）、右上角 **退出 `×`**（不保存直接退出或按确认提示）。

### 4.4 允许修改的文件范围
- **Core（仅 Neon）**：`Assets/Scripts/Core/Buff/`、`Assets/Scripts/Core/Combat/`（以及必要的 `Assets/Scripts/Core/Stage/` 只读事件透传，如 Boss 阶段/过载日志字段）。
- **UI（Neon 脚本 + Unity AI Assistant 场景连线）**：`Assets/Scripts/UI/`、`Assets/Scenes/MainBattle.unity`、必要的 UI Prefab（存放于 `Assets/Prefabs/UI/`）。
- **Tests（仅 WorkBuddy）**：`Assets/Tests/EditMode/`（新增 `T08BuffPoolAndReadabilityTests.cs` 或扩展 `DraftAndBuffTests.cs` + `FullLoopSimulationTests.cs`）。
- **Docs**：`docs/tasks/T08_BuffPool_And_CombatReadability.md`（本文件）、任务收口后更新 `AGENTS.md` 与 `docs/design/MVP_开发计划与任务看板_v1.0.md`。

---

## 5. 明确排除项（Out of Scope）

- 不接入音效、BGM、配音或震屏特效（留给后续表现打磨任务）。
- 不替换角色正式立绘、复杂 Spine/粒子 Shader 或新棋盘贴图。
- 不实现 `Revive` 复活玩法（仅保持待机态兼容与阵亡跳过语义）。
- 不新增 Stage 4+ 或新 Boss，不改动 T03 列主序索敌优先级与 T04 交替出手核心规则。
- 不做存档/读档持久化、联机或多语言本地化框架。
- 不在 T08 中做大规模数值重平衡（只要求 60 局冒烟无死循环、无崩溃、胜率处于健康可玩区间）。

---

## 6. 验收清单（真值表 / 不变量 / 变异抽查 / Git）

### 6.1 黄金验收真值表

| 编号 | 场景输入 | 预期结果 |
| :--- | :--- | :--- |
| G1 | 单次战后抽取 3 选 1（候选 ≥ 3） | 返回 3 个互不相同的 Buff ID；固定种子多次重放结果完全一致 |
| G2 | 某 Buff 已达 `MaxStacks` | 后续 3 选 1 抽取中不再出现该 Buff |
| G3 | 选择“前排壁垒”后，在关间将单位从槽位 `1` 移至槽位 `7` | 开战结算时原单位不再享受前排壁垒，新移入 `1/2/3` 的单位获得前排壁垒 |
| G4 | `ATK <= DEF`（且无足够破甲）导致伤害为 `0` | 实际扣血 `0`，事件标记为 `ZeroDamage`（或等价 `FinalAmount == 0`），不触发错误负伤回血 |
| G5 | 单位已阵亡（`HP == 0`） | 回合续航 Buff 不对其回血，不触发其攻击/条件 Buff，且顺位条不再将其列为待行动 |
| G6 | Stage 3 Boss 进入 P3 并触发过载 | 每回合过载仅叠 `1` 层，按各自 `MaxHp` 独立算伤，事件独立标记 `OverloadTick` 与 `OverloadStacks` |
| G7 | 选满多个永久 Buff 跑 60 局全流程冒烟（含 Stage 1→2→3） | `0` 死循环、`0` 异常、`0` 负 HP/负 DEF；每次命中均产生完整可读事件记录 |
| G8 | Unity `MainBattle.unity` Play 模式（`1920×1200`） | 飘字、先手/顺位条、高亮、Buff 栏、可折叠日志均不遮挡发光棋盘主体，Console 0 Error |

### 6.2 核心不变量测试点（WorkBuddy）
- `StarGrid.Core.asmdef` 保持 `noEngineReferences: true`，`Assets/Scripts/Core/` 无 `using UnityEngine;`。
- 任意 Buff 叠加后：`MaxHp > 0`、`0 <= Hp <= MaxHp`、`Def >= 0`、`Spd >= 0`（或符合现有模板下限约束）。
- 相同随机种子下，整局抽取与战斗事件序列完全可复现。
- 所有可读事件中 `RoundIndex >= 1`、`AttackerSlot`/`TargetSlot` 在合法范围（`1..9`）或 Boss/系统事件显式语义内。
- 既有 `436/436` 测试零回退。

### 6.3 变异抽查点（至少捕获 4/4）
1. **抽取去重变异**：移除 3 选 1 去重判断 → 测试必须失败。
2. **站位重算变异**：让站位协同 Buff 缓存旧槽位而非实时读取 `Row/Col` → G3 测试必须失败。
3. **阵亡跳过变异**：允许回合续航 Buff 对 `HP == 0` 单位回血 → G5 测试必须失败。
4. **0 伤语义变异**：将 `Math.Max(0, raw)` 改为 `Math.Max(1, raw)` 或漏标 `ZeroDamage` → G4 测试必须失败。

### 6.4 Git 提交规范（仅 WorkBuddy 执行）
- Core 实现：`feat(core): expand buff pool and add combat readability events (T08)`
- UI 与场景连线：`feat(ui): add floating text, turn order, buff strip and battle log (T08)`
- 单测与回归：`test(editmode): add T08 buff pool and readability tests`
- 收口看板与文档：`docs(t08): mark T08 complete and update baseline`
