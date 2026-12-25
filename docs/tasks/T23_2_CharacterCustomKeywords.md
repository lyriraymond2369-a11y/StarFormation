# T23.2 任务包：角色专有词条契约 + 双层解释窗 + 审计器联动（`T23_2_CharacterCustomKeywords`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T23.1 任务包](./T23_1_CharacterKeywordAuditor.md) | [角色创建模板](../design/Character_Creation_Template.md)
> **基准基线**：T23.1 全部完成并入库（最新提交 `c960a72`，EditMode `825/825` 全绿，词条目录 `51` 项，`StarGrid.Core` 保持 `noEngineReferences: true`）。

---

## 1. 任务目标

支持每个角色**独自创新专有词条**（仍使用中文方括号 `【专有词条名】`），并在角色解释窗口中实现清晰的双层解释关系：

1. **专有词条 → 主解释窗右侧自动并排展开解释卡**（打开技能/被动解释窗时自动展示当前文本引用的专有词条，无需悬停）。
2. **普通词条（`KeywordCatalog` 51 项）→ 保持二级小浮窗**（悬停或点击 `【普通词条-数值】` 时弹出简洁单条解释，不挤占右侧专有词条卡）。
3. **审计器联动**：`CharacterKeywordAuditor` 自动识别角色自带的专有词条（不误报为 `UnknownToken`），同时仍检测未知词条、裸词和禁用符号。

---

## 2. 硬性铁律（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core` 保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` / `UnityEditor`。
3. **封装与向后兼容**：可变字段一律 `private`；新增构造参数一律默认值 `null` / 保留旧重载，**不得破坏既有 `825/825` EditMode 测试**。
4. **UI / 报告符号规范**：统一使用 ASCII `>` 或中文文本，**严禁使用 `\u25B6`**。
5. **Git 排除项**：`ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声默认不提交。

---

## 3. 核心契约与改造范围

### 3.1 `StarGrid.Core` 专有词条数据契约
- **新增 `Assets/Scripts/Core/Character/CharacterCustomKeyword.cs`**（`sealed` 只读值对象）：
  - `string Name`（不含 `【】`，非空，如 `"龙盾鎏辉"`；构造时自动 Trim 并校验不含 `\u25B6`）
  - `string Description`（完整规则说明，非空，允许内部再引用普通词条如 `【护盾-300】`）
  - `string Token => $"【{Name}】"`
- **`CharacterProfile.cs` 与 `CharacterDefinition.cs`**：
  - 新增只读属性 `IReadOnlyList<CharacterCustomKeyword> CustomKeywords { get; }`（末尾新增可选参数 `IReadOnlyList<CharacterCustomKeyword> customKeywords = null`，未传时为空只读集合）。
  - `CharacterDefinition` 同步在 `ToCharacterProfile()` / `WithStats()` / `WithRarity()` / `WithElement()` 中完整透传 `CustomKeywords`；禁止同一角色内出现重名专有词条。
  - 若专有词条名与全局 `KeywordCatalog`（51 项）重名，建议在审计或构造时给出明确约束/优先规则（默认拒绝与全局词条重名以免双层解释冲突）。

### 3.2 `CharacterKeywordAuditor.cs` 联动
- 在 `KeywordAuditStatus` 新增枚举项（或保留 0..2 不变、末尾追加 `RegisteredCustom = 3`）：
  - `AuditDefinition(CharacterDefinition)` 与 `AuditProfile(string, CharacterProfile)` 在比对 `【...】` 令牌时，若命中该角色自身的 `CustomKeywords`，归类为 **`RegisteredCustom`**（`HasErrors` 仍为 `false`）。
  - 同时支持**递归审计专有词条自身的 `Description`**（如 `【龙盾鎏辉】` 描述里误写了 `【回血-20】` 也能被抓出来）。
  - 未在角色 `CustomKeywords` 登记、且不在全局 `KeywordCatalog` 的令牌，仍严格归类为 `UnknownToken`。

### 3.3 UI 双层解释窗（`CharacterInfoPageView.cs` / `KeywordTooltipCardView.cs`）
- 打开角色普攻 / 被动 / 大招解释窗时：
  1. 提取当前技能/被动文案中出现的 `【...】` 令牌。
  2. **专有词条层（右侧自动并排展开）**：筛选出命中该角色 `CustomKeywords` 的条目，按出现顺序去重后，在主解释窗**右侧**自动渲染专有词条解释卡（青色/金色区分，多条时纵向排布；无专有词条时自动隐藏右侧卡）。
  3. **普通词条层（二级浮窗）**：命中全局 `KeywordCatalog` 的普通词条维持既有悬停/点击二级小浮窗机制（支持在主解释窗与右侧专有词条卡文案中的普通词条继续触发解释）。
  4. **视觉与适配**：遵守 16:10（1920×1200）边界钳制，右侧卡超出屏幕右缘时自动向左翻转或微调偏移，严禁裁切出屏。

### 3.4 模板文档同步
- 更新 `docs/design/Character_Creation_Template.md`，在提示词和 C# 示例中增加 `customKeywords` 选填项及示例写法（如 `new CharacterCustomKeyword("星辉余烬", "...")`）。

---

## 4. 验收标准（WorkBuddy EditMode 单测 + 变异抽查）

1. `StarGrid.Core` 保持 `noEngineReferences: true`；无 `\u25B6`。
2. **新增 `T232CharacterCustomKeywordsTests.cs`**，覆盖：
   - `CharacterCustomKeyword` 不可变性、空名/空描述/重名/与全局词条重名校验。
   - `CharacterDefinition` → `CharacterProfile`（含 `WithStats`/`WithRarity`/`WithElement`）完整透传 `CustomKeywords`，旧构造默认为空集合。
   - `CharacterKeywordAuditor`：角色自带专有词条归类为 `RegisteredCustom` 且 `HasErrors == false`；专有词条描述内部含 `【回血-20】` 能被审计检出错误；未登记的陌生 `【...】` 仍是 `UnknownToken`。
   - UI 双层解释：主解释窗引用的专有词条被正确提取并按序去重用于右侧自动解释卡；普通词条不进入右侧专有词条卡（仍走二级浮窗）；无专有词条时右侧卡隐藏。
3. **变异抽查（≥3/3）**：审计器忽略 `CustomKeywords`、专有词条误混入普通词条区、`WithStats` 丢失 `CustomKeywords`，均需被捕获并还原。
4. 全量 EditMode 绿灯，同步更新 `AGENTS.md` 至 **T23.2** 并提交（排除噪声文件）。
