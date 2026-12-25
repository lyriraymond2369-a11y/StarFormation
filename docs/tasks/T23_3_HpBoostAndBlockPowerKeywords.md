# T23.3 任务包：新增【生命提升-X】与【格挡之力-X】（`T23_3_HpBoostAndBlockPowerKeywords`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T23.2 任务包](./T23_2_CharacterCustomKeywords.md)
> **基准基线**：T23.2 全部完成并入库（最新提交 `0273347`，EditMode `841/841` 全绿，词条目录 `51` 项，`StarGrid.Core` 保持 `noEngineReferences: true`）。

---

## 1. 任务目标

新增 **2 项** 核心词条（`KeywordCatalog` 总数 `51 -> 53`），并补齐词条解析、审计器已实装集合与单位/管线结算逻辑：

| # | 词条 ID | 中文名 | 参数 | 精确规则与边界处理 |
| :-: | :--- | :--- | :--- | :--- |
| 1 | `kw_hp_boost` | **`生命提升`** | `X`（整数百分比，如 `【生命提升-20】`） | **当前生命与生命值上限同时提升 `X%`**（按基础/当前口径明确记录：增量 `delta = Round(MaxHp * X / 100.0)`，`MaxHp += delta`，`CurrentHp += delta`，结果不超出新 `MaxHp` 且不复活阵亡单位）。 |
| 2 | `kw_block_power` | **`格挡之力`** | `X`（整数百分比，如 `【格挡之力-30】`） | 获得 **格挡率提升 `X%`**（临时加成 `+ X / 100.0`，判定时钳制在 `[0.0, 1.0]`）；**受击后立即解除**（无论本次是否真正格挡成功，单次受击结算完成后清空该临时加成）。 |

---

## 2. 硬性铁律（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core` 保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` / `UnityEditor`。
3. **封装与向后兼容**：可变字段一律 `private`；新增方法/属性不破坏既有 `841/841` 测试。
4. **UI / 报告符号规范**：统一使用 ASCII `>` 或中文文本，**严禁使用 `\u25B6`**。
5. **Git 排除项**：`ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声默认不提交。

---

## 3. 代码改造落点

- **`KeywordCatalog.cs`**：新增 `kw_hp_boost`（`生命提升`，`Support` 或 `Defense`）与 `kw_block_power`（`格挡之力`，`Defense`），模板文案含 `{0}%`，词条总数 `51 -> 53`。
- **`CharacterKeywordAuditor.cs`**：将 `kw_hp_boost` 与 `kw_block_power` 纳入已实装内置机制集合（`RegisteredImplemented`）。
- **`CharacterBase` / `ICharacterBase`**：
  - 新增 `ApplyHpBoostPercent(int percent)`：仅存活单位生效；同步提升 `MaxHp` 与 `CurrentHp` 并触发对应事件。
  - 新增 `BlockPowerBonusRate` 只读属性（或 `private double _blockPowerBonusRate`）、`ApplyBlockPower(double bonusPercent)`、`ConsumeBlockPowerOnHit()`（受击后归零）。
  - 有效格挡率计算读取 `Math.Clamp(BlockRate + BlockPowerBonusRate, 0.0, 1.0)`；阵亡时清空 `BlockPowerBonusRate`。
- **`BattlePipeline`**：
  - 格挡判定使用目标有效格挡率（含 `BlockPowerBonusRate`）。
  - 受击结算完成后调用 `target.ConsumeBlockPowerOnHit()` 解除 `【格挡之力】`。
  - 事件/战报标签按需记录 `生命提升` / `格挡之力`。

---

## 4. 验收标准（WorkBuddy EditMode 单测 + 变异抽查）

1. `StarGrid.Core` 保持 `noEngineReferences: true`；无 `\u25B6`。
2. 词条总数更新为 **53 项**（同步 `T12` / `T14.5` / `T20` / `T21` / `T23` 旧总数断言）。
3. **新增 `T233HpBoostAndBlockPowerTests.cs`**，覆盖：
   - `KeywordTextParser` 正确解析 `【生命提升-20】` 与 `【格挡之力-30】`。
   - `CharacterKeywordAuditor` 将两者归类为 `RegisteredImplemented`。
   - `ApplyHpBoostPercent(20)` 同步提升 `MaxHp` 与 `CurrentHp`（如 `100/200 -> 140/240`）；阵亡单位不复活；`0`/负数边界安全。
   - `【格挡之力-30】` 临时提升有效格挡率并钳制上限 `1.0`；受击结算后（含未触发格挡或已触发格挡）立即解除，下次受击恢复原格挡率。
4. **变异抽查（≥2/2）**：`ApplyHpBoostPercent` 漏加 `CurrentHp`、受击后未解除 `【格挡之力】`，均需被捕获并还原。
5. 全量 EditMode 绿灯，同步更新 `AGENTS.md` 至 **T23.3** 并提交（排除噪声文件）。
