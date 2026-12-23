# T12 任务包：角色实例化与词条精确化（`T12_CharacterIdentity_And_KeywordCatalog`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [MVP 开发计划与任务看板 v1.0](../design/MVP_开发计划与任务看板_v1.0.md) | [T08 任务包](./T08_BuffPool_And_CombatReadability.md)  
> **基准基线**：T00–T11 及 T08.6 全部已完成并入库（`537/537` EditMode 绿灯，`StarGrid.Core` 保持 `noEngineReferences: true`，`0665488`）。

---

## 1. 任务目标与关联版本

- **目标版本**：MVP-v2.0 / Task `T12`
- **核心目标**（对应 v2.0 构想 #4 + #3）：
  1. **角色实例化（Core 数据契约 + 默认命名/技能文案）**：为每个角色实例补齐专属 `DisplayName`（角色名）、`Title`（定位/称号）、`SkillName`（主技能名）与 `SkillDescription`（带 `[词条]` 占位符的精确技能描述），在保留原 `RoleType` 与不可变数值语义的前提下，让 UI 与战斗日志都能直接显示有辨识度的角色名。
  2. **词条精确化（`KeywordCatalog` + 嵌套关联 Tooltip）**：建立纯 C# 的只读词条目录，覆盖 5 大分类枚举（`Attack / Defense / Control / Support / Special`），首批沉淀 **12–15 个核心基础词条定义**，并提供 `[词条]` 解析器；UI 侧升级现有悬停浮动窗（`UnitHoverTooltipView`），支持高亮 `[词条]` 并在侧边弹出**二级关联详情卡**（对齐图 7 设计）。

---

## 2. 本任务关联规则摘录（冷启动自包含）

1. **核心层纯净度**：`StarGrid.Core` 必须继续保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` 或 `UnityEditor`。
2. **封装与向后兼容**：可变状态字段一律 **`private`**，外部通过只读属性/接口交互；不得破坏既有 `ICharacterBase`、`IAttribute`、`T00–T11` 公共契约及 `537/537` EditMode 测试。
3. **九宫格列主序**：前排 `1/2/3`、中排 `4/5/6`、后排 `7/8/9`；技能描述中若提及站位规则，必须与列主序口径一致。
4. **字体与符号规范**：UI 文本严禁使用 `AlibabaPuHuiTi-3-35-Thin SDF` 未收录的特殊符号（如 `▶`），统一使用 ASCII `>` 或 `[词条名]`。
5. **暂不接入机制**：**气势/能量条（攒满放超杀）**与 **T13 效果模块运行时结算**、**T14 伤害倍率公式**均不在本任务内提前实现，T12 只做“**角色身份数据 + 词条字典 + 文本解析 + UI 精确展示**”。

---

## 3. 负责方与前置依赖

| 角色 | 本任务职责 | 明确边界 |
| :--- | :--- | :--- |
| **Gemini** | 任务包定稿、契约审查、验收与看板更新 | 不直接编写大段重复单测 |
| **Antigravity / Neon** | ① 在 `StarGrid.Core` 新增 `KeywordCatalog`、`KeywordDefinition`、`KeywordTextParser` 及角色实例化数据契约（对齐现有 `CharacterBase` / `SpriteDraftService` / `DefaultConfigSnapshot`）；② 升级 UI `UnitHoverTooltipView`（或新增 `KeywordTooltipCardView`）支持 `[词条]` 高亮与二级关联卡片 | 保持 `StarGrid.Core` `noEngineReferences: true`；不改伤害结算、不改 Buff 数值、不加气势/能量条 |
| **Unity AI Assistant** | 仅在确有必要时，在 `MainBattle.unity` 补齐二级词条详情卡节点与 Inspector 连线（严格不碰 `StarGrid.Core`） | **严禁编写自动化截图/测试循环脚本**，由人工点 Play 验证 |
| **WorkBuddy** | 编写 T12 EditMode 单元测试、变异抽查（≥3/3）、规范审查与 Git 分步提交 | 不擅自修改玩法规则 |

**前置依赖**：`T00–T11`（`537/537` EditMode 绿灯）。

---

## 4. 硬性规范与接口契约 / 文件范围

### 4.1 A 部分：角色实例化（`StarGrid.Core`）
- 新增只读值对象 `CharacterProfile`（或扩展 `CharacterIdentity` DTO，保持 `sealed`、`private readonly` 字段）：
  - `DisplayName`（如：`星辉·凛`、`铁壁·岳` 等非空唯一角色名）
  - `Title`（定位/称号，如：`前排护卫`、`后排射手`、`灵枢辅助`）
  - `SkillName`（主技能名称）
  - `SkillDescription`（精确技能描述，允许嵌入 `[词条名]` 标记，例如：`攻击目标并附加 1 层[崩甲]` 或 `提升自身[伤害提升]`）
- **向后兼容原则**：不强制修改既有 `CharacterBase` 旧构造函数签名；优先通过 `Profile` 属性/可选构造参数或默认名库 `CharacterProfileCatalog` 按 `UnitId` / `RoleType` 确定性映射（`null` 时自动兜底生成非空默认档案）。
- 为现有 Stage 1–3 敌方单位及 Boss（含 `BOSS_九重齿轮主脑`）与我方角色池（`Roster`）补齐默认中文档案与技能描述。

### 4.2 B 部分：词条精确化（`StarGrid.Core`）
- 新增 `KeywordCategory` 枚举（对齐图 1–5 五大分类）：
  - `Attack`（攻击）、`Defense`（防御）、`Control`（限制）、`Support`（辅助）、`Special`（特殊）
- 新增只读 `KeywordDefinition`（`sealed`、`private readonly` 字段）：
  - `Id`（唯一标识，如 `kw_dmg_up`）
  - `DisplayName`（中文精确名，如 `伤害提升`、`崩甲`、`无视防御`）
  - `Category`（`KeywordCategory`）
  - `ShortDescription`（精确规则说明，1–2 句，清晰不含模糊词）
  - `IsStackable`（是否支持叠层）
  - `RelatedKeywordIds`（可选：用于二级嵌套引用，如技能/词条说明里再引用的词条 ID）
- 新增只读 `KeywordCatalog`（首批沉淀 **12–15 个核心词条**，覆盖五大类并对齐现有 Buff/未来 T13 规划）：
  - 攻击：`伤害提升`、`固伤提升`、`无视防御`、`暴伤提升`、`连击`、`群攻`
  - 防御：`受伤降低`、`灵盾`、`格挡`、`死亡复生`
  - 限制：`崩甲`、`强化消除`
  - 辅助：`暴击之力`、`破击之力`
  - 特殊：`龙尊权能`（或世界观占位词条 `星阵共鸣`）
- 新增纯 C# `KeywordTextParser`：
  - 解析任意文本中的 `[词条名]` 令牌（按 `DisplayName` 匹配 `KeywordCatalog`）；
  - 返回结构化的解析结果：保留原文本 + 命中的 `IReadOnlyList<KeywordDefinition>`（按首次出现顺序去重）；
  - 未知 `[不存在词条]` **不得抛异常**，按普通文本安全保留；支持嵌套引用展开（防环死循环：如用 `visited` 集合保护，深度上限 `2` 层）。

### 4.3 C 部分：UI 二级关联详情卡（`Assets/Scripts/UI/`）
- 在现有 `UnitHoverTooltipView.cs`（鼠标悬停角色单格浮动窗）中展示：
  - 角色 `DisplayName` + `Title` + 基础属性
  - 技能名与带 **颜色高亮的 `[词条]` 文本**（使用 TMP 富文本色标，不使用缺失字形）
  - 当前已生效 Buff/Debuff 列表
- 新增或扩展二级侧边词条卡（`KeywordTooltipCardView.cs`）：
  - 自动在主浮动窗旁并列显示本角色技能/当前状态涉及到的词条精确说明（最多显示前 `3` 张，防遮挡棋盘），或支持悬停/点击 `[词条]` 切换显示；
  - 保证 `1920×1200`（`16:10`）下自动防越界贴边夹紧。

### 4.4 允许修改的文件范围
- **Core**：`Assets/Scripts/Core/Character/`（或 `Assets/Scripts/CharacterBase/` 内新增只读 Profile）、`Assets/Scripts/Core/Keywords/`（新增 `KeywordCategory.cs`、`KeywordDefinition.cs`、`KeywordCatalog.cs`、`KeywordTextParser.cs`）。
- **UI**：`Assets/Scripts/UI/UnitHoverTooltipView.cs`、新增 `Assets/Scripts/UI/KeywordTooltipCardView.cs`（及必要的 `MainBattleView.cs` / `GameSessionPresenter.cs` 只读信息透传）。
- **Scene**：仅在需要新节点绑定时由 Unity AI Assistant 修改 `Assets/Scenes/MainBattle.unity`。
- **Tests**：`Assets/Tests/EditMode/T12CharacterAndKeywordTests.cs`。
- **Docs**：`docs/tasks/T12_CharacterIdentity_And_KeywordCatalog.md`（本文件）、收口后更新 `AGENTS.md` 与看板。

---

## 5. 明确排除项（Out of Scope）

- **不做气势/能量条与超杀触发**（用户明确延后，待定稿后再单开任务）。
- **不做 T13 词条战斗效果运行时结算**（本任务只建词条字典、文本解析与 UI 精确展示，不改 `BattlePipeline` 伤害与回合结算）。
- **不做 T14 伤害倍率公式修改**。
- **不做 T15 布阵界面拖拽放入与已上阵角标改造**（保持独立任务）。
- 不修改现有 18 项 Buff 数值与 Stage 3 `DEF=12` 平衡基线。

---

## 6. 验收清单（真值表 / 不变量 / 变异抽查 / Git）

### 6.1 黄金验收真值表

| 编号 | 场景输入 | 预期结果 |
| :--- | :--- | :--- |
| K1 | 初始化任意默认角色（含我方 Roster 与 Stage 1–3 敌方/Boss） | 均具备非空 `DisplayName`、`Title`、`SkillName`、`SkillDescription`；我方池默认角色名无重复 |
| K2 | `KeywordCatalog.CreateDefault()` | 至少包含 12 个唯一 `Id` 与唯一 `DisplayName` 的词条，覆盖全部 5 个 `KeywordCategory` |
| K3 | 解析 `"造成伤害并附加[崩甲]与[无视防御]，重复[崩甲]"` | 按首次出现顺序返回 `[崩甲, 无视防御]`（去重），原文完整保留 |
| K4 | 解析 `"触发[未知词条XYZ]与[灵盾]"` | 安全返回 `[灵盾]`，不抛异常，`[未知词条XYZ]` 保留为普通文本 |
| K5 | 词条 A 引用 B，B 又引用 A（循环引用） | `KeywordTextParser` 展开关联词条时被 `visited`/深度上限拦截，零死循环、零栈溢出 |
| K6 | `BattlePipeline` / `BuffSystem` / 平衡基线回归 | 既有 `537/537` EditMode 测试零回退 |
| K7 | Unity `MainBattle.unity` Play 模式（`1920×1200`） | 悬停角色单格显示角色名、技能描述（高亮 `[词条]`）与侧边词条详情卡，不越界、无缺字、Console 0 Error |

### 6.2 核心不变量测试点（WorkBuddy）
- `StarGrid.Core.asmdef` 保持 `noEngineReferences: true`，`Assets/Scripts/Core/` 无 `using UnityEngine;`。
- 新增 `CharacterProfile`、`KeywordDefinition`、`KeywordCatalog` 全为只读/不可变（无公开可变字段、无公开 setter）。
- 所有词条的 `ShortDescription` 非空，`DisplayName` 全局唯一。

### 6.3 变异抽查点（至少捕获 3/3）
1. **去重变异**：移除 `KeywordTextParser` 的首次出现去重逻辑 → K3 必须失败。
2. **未知词条异常变异**：查表失败时改为抛 `KeyNotFoundException` → K4 必须失败。
3. **循环引用保护变异**：移除 `visited`/深度上限检查 → K5 必须失败。

### 6.4 Git 提交规范（仅 WorkBuddy 执行）
- `feat(core): add character identity profiles and keyword catalog (T12)`
- `feat(ui): upgrade hover tooltip with highlighted keywords and side cards (T12)`
- `test(editmode): add T12 character identity and keyword tests`
- `docs(t12): mark T12 complete and update baseline`
