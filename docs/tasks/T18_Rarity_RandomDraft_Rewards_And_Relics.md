# T18 任务包：星级分级、开局随机化、分档奖励与遗物骨架（`T18_Rarity_RandomDraft_Rewards_And_Relics`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T12 任务包](./T12_CharacterIdentity_And_KeywordCatalog.md)
> **基准基线**：T12–T17 全部完成并入库（最新提交 `5c7ef54`，EditMode `661/661` 全绿，`StarGrid.Core` 保持 `noEngineReferences: true`）。
> **工作区状态**：`MainBattle.unity` 已完成 `NodeMapPageView` 10/10 绑定（未随 `5c7ef54` 提交）；`ProjectSettings.asset` 与 `Assets/Editor/` 默认暂不提交。

---

## 1. 任务目标

围绕本轮 4 项核心诉求，完成从 **Core 数据契约 → 随机抽取 → 节点分档奖励 → UI 星级展示 → 自动校验** 的闭环：

1. **角色与 Buff 星级分级（1★ / 2★ / 3★）**：建立统一的 `RarityTier`（`OneStar / TwoStar / ThreeStar`）枚举，为全部角色档案、单位模板与永久 Buff 池标注星级（保留现有 `BuffCategory` 4 大分类）。
2. **初始角色与援军随机化**：修复 `GameSessionPresenter.cs` 开局固定写死 5 人并按顺序上阵 `roster[0..3]`、以及关间援军固定给 `DPS`/`Speedster` 的问题；改用 `SpriteDraftService.RollUniqueCandidates(...)` 走 `IRandomSource` 确定性随机抽取。
3. **精英 / Boss 分档奖励与遗物骨架**：按 `MapNodeType`（`Battle / Elite / Boss`）区分 Buff 星级权重，并新增独立的遗物（`Relic`）纯 C# 目录与分档奖励解析器 `RewardPoolResolver`。
4. **角色单点创建入口与自动校验**：提供统一的单一事实源定义入口，避免加角色时在多处重复填写；补充 EditMode 数据完整性校验测试。

---

## 2. 本任务关联规则摘录（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core`（`Assets/Scripts/StarGrid.Core.asmdef`）必须保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` 或 `UnityEditor`。
3. **封装与向后兼容**：可变状态字段一律 `private`；新增构造参数一律提供默认值或保留旧构造函数重载，**严禁破坏既有 661/661 EditMode 契约**。
4. **九宫格列主序**：前排 `1/2/3`、中排 `4/5/6`、后排 `7/8/9`；若做前排保底逻辑，前排槽位仍为 `1/2/3`。
5. **UI 符号规范**：统一使用 ASCII `>` 或中文文本（如 `1星 / 2星 / 3星` 或 `[1*]`/`[2*]`/`[3*]`），**严禁使用 `\u25B6`** 等字体未收录符号。
6. **Git 排除项**：`ProjectSettings.asset` 与 `Assets/Editor/` 默认暂不提交。

---

## 3. 负责方与边界

| 角色 | 本任务职责 | 明确边界 |
| :--- | :--- | :--- |
| **Gemini** | 任务包定稿、契约审查、验收核对与看板同步 | 不直接编写大段重复单测 |
| **Antigravity / Neon** | 实现 A–D 全部 `StarGrid.Core` 代码 + `GameSessionPresenter` 随机化/分档奖励桥接 + UI 星级标签展示 | 严禁破坏 `noEngineReferences: true`；暂不改动伤害公式与战斗结算主干 |
| **WorkBuddy** | 编写 T18 EditMode 单元测试（含单点创建完整性校验与分布抽样）、变异抽查（≥4/4）、规范审查与 Git 提交 | 不擅自修改玩法数值口径 |
| **Unity AI Assistant** | 若确需新增 UI 子节点连线时再介入 `MainBattle.unity` | 严禁碰 `StarGrid.Core`；严禁写自动截图/测试循环脚本 |

---

## 4. 模块契约与文件范围

### 4.1 A 部分：星级分级（`StarGrid.Core`）
- 新增只读枚举 `RarityTier`（建议位置：`Assets/Scripts/Core/Common/RarityTier.cs` 或 `Core/Reward/RarityTier.cs`）：
  - `OneStar = 1`
  - `TwoStar = 2`
  - `ThreeStar = 3`
- **`CharacterProfile`**（`Assets/Scripts/Core/Character/CharacterProfile.cs`）：
  - 新增 `public RarityTier Rarity { get; }`，构造函数末尾新增可选参数 `RarityTier rarity = RarityTier.OneStar`。
- **`UnitTemplate`**（`Assets/Scripts/Core/Draft/SpriteDraftService.cs`）：
  - 新增 `public RarityTier Rarity { get; }`，构造函数末尾新增可选参数 `RarityTier rarity = RarityTier.OneStar`。
- **`BuffDefinition`**（`Assets/Scripts/Core/Buff/BuffSystem.cs`）：
  - 新增 `public RarityTier Rarity { get; }`，保留原有 `BuffCategory` 4 类枚举与全部旧构造函数重载（默认 `RarityTier.OneStar`）。
- **`BuffCatalog`**（`Assets/Scripts/Core/Buff/BuffCatalog.cs`）：
  - 为全部默认 18 项 Buff 补齐星级标注（建议比例大致为：1★ 基础数值为主、2★ 站位协同/条件节奏为主、3★ 高价值破防/战意或核心增幅）；可按需新增 3–6 个高辨识度 3★ Buff。
- **`BuffSystem`**：
  - 新增按星级权重抽取方法（例如 `RollChoicesByWeights(int count, IReadOnlyDictionary<RarityTier, int> weights)`），保留原 `RollChoices(int count)` 行为与兼容契约。

### 4.2 B 部分：开局与援军随机化
- **已定位根因**（`Assets/Scripts/UI/GameSessionPresenter.cs`）：
  - `CreateInitialPlayerRoster()`（约第 2292–2302 行）：硬编码 5 名角色。
  - `DeployInitialStarterFormation()`（约第 1868–1878 行）：固定按 `roster[0..3]` 依次放置 `{ 1, 2, 5, 8 }`，未调用 `SpriteDraftService.RollUniqueCandidates(...)`。
  - `TryRecruitNewRosterUnit()`（约第 1880–1896 行）：第 1 关固定给 `DPS`，其余固定给 `Speedster`。
- **改造要求**：
  - 初始角色池改为从单点角色目录（见 4.4）读取全部可用我方模板，而非硬编码 5 人。
  - `DeployInitialStarterFormation()` 改用 `_draftService.RollUniqueCandidates(4)` 经注入的 `IRandomSource` 无放回抽取；建议加**前排保底**（至少 1 名 `Tank` 或 `Balanced` 部署到 `1/2` 前排槽位，避免纯脆皮开局）。
  - `TryRecruitNewRosterUnit()` 改为从尚未持有的我方池中按当前节点奖励档位（星级权重）随机抽取。
  - 确定性保证：同一 `sessionSeed` 必须复现完全相同的开局阵容与援军；不同 `sessionSeed` 能产生不同开局组合。

### 4.3 C 部分：精英 / Boss 分档奖励与遗物骨架
- 新增 `Assets/Scripts/Core/Relic/RelicDefinition.cs` 与 `RelicCatalog.cs`：
  - `RelicDefinition`：`sealed`、`private readonly` 字段，含 `RelicId`、`DisplayName`、`Rarity`（默认 `TwoStar`/`ThreeStar`）、`Description`、`EffectTag`（支持 `【词条-数值】` 文本）。
  - `RelicCatalog`：首批沉淀 **6–8 个只读遗物定义**，与可叠层 Buff 解耦。
  - 在会话状态中维护已持有遗物只读集合（防重复获得）；本轮允许先接入基础属性类遗物或完整数据骨架 + UI 列表展示，避免大规模改动 `BattlePipeline`。
- 新增 `Assets/Scripts/Core/Reward/RewardPoolResolver.cs`：
  - 输入 `MapNodeType`（`Battle / Elite / Boss`）与 `IRandomSource`，输出结构化奖励方案 `NodeRewardBundle`（Buff 候选列表 + 遗物候选列表/必得遗物 + 可选援军候选）。
  - 默认权重建议（可配置化）：
    - `Battle`：3 选 1 Buff，权重 `1★: 65 / 2★: 30 / 3★: 5`（无必得遗物）。
    - `Elite`：3 选 1 Buff（**保底至少 1 张 `2★+`**），权重 `1★: 20 / 2★: 55 / 3★: 25`；并给出遗物候选（或高星援军候选）。
    - `Boss`：3 选 1 Buff（**保底至少 1 张 `3★`**），权重 `1★: 0 / 2★: 40 / 3★: 60`；并附带 **1 件遗物奖励** + 可选高星援军。
- `GameSessionPresenter.cs`：
  - 战斗胜利结算时读取当前节点类型 `_activeMapNode.NodeType`（非地图模式回退 `Battle` 档位），调用 `RewardPoolResolver` 生成奖励。

### 4.4 D 部分：角色单点创建入口与自动校验
- 新增统一定义结构与构建入口（例如 `Assets/Scripts/Core/Character/CharacterDefinition.cs` 与 `CharacterTemplateCatalog.cs`）：
  - 一处登记同时包含：`UnitId`、`DisplayName`、`Title`、`RoleType`、`Rarity`、`MaxHp / Attack / Defense / Speed`、普攻、三层被动、大招。
  - 提供便捷静态构造方法（如 `CreateTank` / `CreateDps` / `CreateBalanced` / `CreateSpeedster` 或 `WithStats(...)`）和 `ToUnitTemplate()` / `ToCharacterProfile()` 转换方法。
  - **暂不强制**修改 `Assets/Editor/`，避免扩大提交面；后续角色破 20+ 再补 CSV/JSON 导表器。
- 在 `CharacterProfileCatalog` 与 `GameSessionPresenter` 中优先复用该单一数据源，减少双处手写。

### 4.5 E 部分：UI 星级展示（最小改动）
- 在 `BuffChoiceCardView.cs` 显示 Buff 分类名称（`BuffCatalog.FormatCategoryName`）+ 星级文本/色标（如 `1星 / 2星 / 3星`）。
- 在 `DeployRosterCardView.cs`、`CharacterInfoPageView.cs` 与 `UnitHoverTooltipView.cs` 显示角色星级文本/色标。
- 若存在已持有遗物展示位，可在状态区或弹窗以文本列表展示，严禁使用 `\u25B6`。

---

## 5. 验收标准（WorkBuddy EditMode 单测 + 人工确认）

1. **编译与纯净度**：`StarGrid.Core` 保持 `noEngineReferences: true`；Unity Console 零红错。
2. **向后兼容**：既有 `661/661` EditMode 测试全部保持绿灯，不改旧断言掩盖回归。
3. **T18 新增单测覆盖**：
   - `RarityTier` 契约：角色档案 / `UnitTemplate` / `BuffDefinition` 旧构造默认 `OneStar`，显式传参不可变。
   - 开局随机化：同 `seed` 两次开局阵容一致；多个不同 `seed`（如 20 组）产出 ≥2 种不同开局组合；前排保底规则生效且槽位属于 `1/2/3`。
   - 援军随机化：不重复入池（不覆盖已有 `UnitId`），且受 `IRandomSource` 控制。
   - `RewardPoolResolver`：
     - `Battle / Elite / Boss` 三档权重符合预期。
     - `Elite` 多次抽样保底至少 1 张 `2★+`。
     - `Boss` 多次抽样保底至少 1 张 `3★` 且必带遗物奖励。
   - `RelicCatalog`：ID 唯一、描述非空、防重复获取。
   - **角色单点创建校验**：遍历全部登记角色，验证 `UnitId` 唯一、四维非负、`Rarity` 合法（1–3）、技能与三层被动中的 `【词条-数值】` 令牌可被 `KeywordTextParser` 正常解析。
4. **变异抽查**：至少 4 处核心变异（如去掉 `Elite`/`Boss` 保底、去掉开局随机化、去掉防重校验、错写星级默认值）均被单测捕获。
5. **人工 Play 复测**：连续开 3 局确认初始 4 人有变化；进入 `Battle / Elite / Boss` 节点确认星级显示与奖励档位差异正常。
