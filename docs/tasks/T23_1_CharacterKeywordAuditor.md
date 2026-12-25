# T23.1 任务包：角色效果比对器（`T23_1_CharacterKeywordAuditor`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T23 任务包](./T23_NewKeywords_FollowUp_MultiHit_Focus_Shackle_FlatDmg.md) | [角色创建模板](../design/Character_Creation_Template.md)
> **基准基线**：T23 全部完成并入库（最新提交 `9fafdc4`，EditMode `789/789` 全绿，词条目录 `51` 项 / 效果定义 `26` 项，`StarGrid.Core` 保持 `noEngineReferences: true`）。

---

## 1. 任务目标

提供一个纯 C#、可复用、零 `UnityEngine` 依赖的 **角色效果比对器（`CharacterKeywordAuditor`）**，在录入新角色或审查现有角色时，一键比对所有技能与三层被动文案中的效果词条：

1. 识别所有 **`【...】`** 令牌，精确分类为：
   - **`RegisteredImplemented`（已注册且已实装）**：存在于 `KeywordCatalog`（51 项）且在 `EffectDefinition`（26 项）或明确列出的管线内置机制集合中。
   - **`RegisteredTextOnly`（已注册、仅概念/待实装）**：存在于 `KeywordCatalog` 中，但属于回合概念、职业标签或尚未接入结算管线的词条。
   - **`UnknownToken`（未识别/疑似拼写错误）**：不在 `KeywordCatalog` 中或参数后缀非法（如 `【回血-20】`、`【元素附着-土】`、`【集中-斜向】`）。
2. 检测 **未加中文方括号的裸关键词**（`BareKeywordWarning`），例如写了 `己方小回合` 而非 `【己方小回合】`。
3. 检测 **禁用符号**（`ForbiddenSymbol`，如 `\u25B6`）并输出告警。
4. 为 `UnknownToken` 提供**近义/模糊推荐候选**（如编辑距离或常用别名映射：`回血 -> 生命补给 / 生命恢复`，`护甲 -> 防御提升`，`减伤 -> 受伤降低`）。
5. 支持输出简洁中文 Audit 报告文本（`FormatSummary()`），方便 EditMode 日志或未来 `Assets/Editor/` 可视化比对窗口直接调用。

---

## 2. 硬性铁律（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core` 保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` / `UnityEditor`。
3. **封装与向后兼容**：可变字段一律 `private`；结果对象一律 `sealed` 只读；不得破坏既有 `789/789` EditMode 测试。
4. **UI / 文本符号规范**：统一使用 ASCII `>` 或中文文本，**严禁在报告文案中使用 `\u25B6`**。
5. **Git 排除项**：`ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声默认不提交。

---

## 3. 核心契约与文件范围

- **新增 `Assets/Scripts/Core/Keywords/CharacterKeywordAuditor.cs`**（纯 C#，`sealed`）：
  - **枚举 `KeywordAuditStatus`**：
    - `RegisteredImplemented = 0`
    - `RegisteredTextOnly = 1`
    - `UnknownToken = 2`
  - **只读条目 `KeywordAuditFinding`**：
    - `FieldName`（如 `普攻` / `大招` / `被动-职业层` / `被动-长期层` / `被动-触发层`）
    - `RawToken`（原始令牌或裸词）
    - `Status`（`KeywordAuditStatus`）
    - `KeywordId`（命中时返回词条 ID，未命中为空串）
    - `Suggestions`（只读候选推荐列表，用于拼写/别名纠错）
    - `Message`（简明中文原因说明）
  - **只读汇总 `CharacterKeywordAuditReport`**：
    - `UnitId` / `DisplayName`
    - `Findings`（全部 `【...】` 令牌比对结果）
    - `BareKeywordWarnings`（漏加 `【】` 的正式词条提示列表）
    - `ForbiddenSymbolWarnings`（如检测到 `\u25B6`）
    - `HasErrors`（存在 `UnknownToken` 或 `ForbiddenSymbolWarnings` 时为 `true`）
    - `FormatSummary()`（输出清晰可读的多行中文比对报告）
  - **对外方法**：
    - `AuditText(string text, string fieldName = "文本")`
    - `AuditDefinition(CharacterDefinition definition)`
    - `AuditProfile(string unitId, CharacterProfile profile)`
    - `AuditCatalog(CharacterTemplateCatalog catalog)`（批量审计全部我方登记角色）
- **实现判定提示**：
  - 优先复用既有 **`KeywordCatalog.Default`** 与 **`KeywordTextParser`** 进行令牌解析，不要再写一套独立正则导致口径漂移。
  - “已实装结算”集合：`EffectDefinition` 默认目录 IDs + 已在 `BattlePipeline` / `CharacterBase` 落地的内置机制 IDs（如 `kw_element_attach`、`kw_element_clear`、`kw_freeze`、`kw_electro_charged`、`kw_parasite`、`kw_crystal_shield`、`kw_hp_supply`、`kw_hp_regen`、`kw_assist_attack`、`kw_assist_reserve`、`kw_multi_hit`、`kw_aoe_extra`、`kw_focus_redirect`、`kw_point_reserve`、`kw_spirit_shackle`、`kw_shackle_resist`）。
  - 裸关键词检测注意避免误报已被 `【...】` 包裹的片段（先剥离 `【...】` 再扫描正文）。

---

## 4. 验收标准（WorkBuddy EditMode 单测 + 变异抽查）

1. `StarGrid.Core` 保持 `noEngineReferences: true`；无 `\u25B6`。
2. **新增 `T231CharacterKeywordAuditorTests.cs`**，覆盖：
   - 合法已实装令牌（如 `【护盾-200】`、`【元素附着-水】`、`【集中-全体】`、`【连携】`、`【生命补给-20】`）归类为 `RegisteredImplemented`。
   - 回合概念词条（`【己方小回合】`、`【己方大回合】`、`【完整小回合】`、`【完整大回合】`）归类为 `RegisteredTextOnly`（不报错误）。
   - 未知/非法参数令牌（如 `【回血-20】`、`【元素附着-土】`、`【集中-斜向】`）归类为 `UnknownToken`，`HasErrors == true`，且 `【回血-20】` 能给出 `生命补给`/`生命恢复` 推荐。
   - 裸关键词检测：文本写 `每 3 个己方小回合触发`（未加 `【】`）触发 `BareKeywordWarnings`；写 `每 3 个【己方小回合】触发` 不误报。
   - 禁用符号检测：含 `\u25B6` 时 `ForbiddenSymbolWarnings` 非空且 `HasErrors == true`。
   - `AuditCatalog(CharacterTemplateCatalog.Default)` 全部现有角色零 `UnknownToken`、零禁用符号。
   - `FormatSummary()` 输出清晰可读中文且自身不含 `\u25B6`。
3. **变异抽查（≥3/3）**：去掉未知令牌置 `HasErrors`、剥离 `【】` 前扫描裸词导致误报、清空禁用符号检测，均需被捕获并还原。
4. 全量 EditMode 绿灯，同步更新 `AGENTS.md` 至 **T23.1** 并提交（排除噪声文件）。
