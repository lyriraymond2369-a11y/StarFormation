# T20 任务包：每层选关重构 + 独立界面基座 + 元素属性与【元素附着】地基（`T20_NodeChoice_IndependentPages_And_ElementFoundation`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T18 任务包](./T18_Rarity_RandomDraft_Rewards_And_Relics.md) | [新角色创建模板](../design/Character_Creation_Template.md)
> **基准基线**：T19 全部完成并入库（最新提交 `adf3161`，EditMode `713/713` 全绿，`StarGrid.Core` 保持 `noEngineReferences: true`）。

---

## 1. 任务目标

1. **取消 DAG 路线图，改为每层 2–3 选 1 下一关选项**：解决 T18.2 在 6 层图上强行全路径修补导致 `Battle`/`Elite` 几乎被挤光的问题，同时保留 `MapNodeType`、`RewardPoolResolver` 与 `BattleSeed` 复用。
2. **搭建独立页面基座（Event / Reward / Shop / Rest / NextNodeChoice）**：所有非战斗节点不再把弹窗直接盖在 `MainBattleView`（如 `第 1 关 | R6`）上，而是切换到独立全屏页面基座（先做干净可运行基座与契约接口，方便后续按 Axure 线框精装）。
3. **建立原神式元素属性枚举与【元素附着】效果地基**：新增 7 元素枚举（水 / 火 / 风 / 雷 / 冰 / 草 / 岩）与 `【元素附着】` 词条/状态基座（**本轮暂不实现元素反应结算**）。

---

## 2. 硬性铁律（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core`（`Assets/Scripts/StarGrid.Core.asmdef`）必须保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine` / `UnityEditor`。
3. **封装与向后兼容**：可变字段一律 `private`；新增构造参数一律提供默认值或保留旧重载，**不得破坏既有 `713/713` EditMode 测试**。
4. **UI 符号规范**：统一使用 ASCII `>` 或中文文本，**严禁使用 `\u25B6`**。
5. **Git 排除项**：`ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声默认暂不提交。

---

## 3. 负责方与边界

| 角色 | 本任务职责 | 明确边界 |
| :--- | :--- | :--- |
| **Gemini** | 任务包定稿、契约审查、验收核对 | 不直接编写大段重复单测 |
| **Antigravity / Neon** | 实现 A（每层选关生成器）、B（独立页面基座 + 路由切换 + 隐藏战斗 HUD）、C（`ElementType` + `【元素附着】` 词条/单位状态/命中附着基座） | 本轮**不做元素反应**、不精装 Axure 最终美术、不改既有伤害数值 |
| **WorkBuddy** | 编写 T20 EditMode 单元测试、变异抽查（≥4/4）、规范审查与 Git 提交 | 不擅自修改玩法规则口径 |
| **Unity AI Assistant** | 若需在 `MainBattle.unity` 挂载独立页面占位节点时再介入 | 严禁碰 `StarGrid.Core`；严禁写自动截图/测试循环脚本 |

---

## 4. 模块契约与实现范围

### 4.1 A 部分：每层 2–3 选 1 下一关选项（`StarGrid.Core.Map`）
- **新增 `NextNodeChoiceGenerator`（与 `RunStepState` / 推进控制器）**：
  - 默认整局层数 `TotalLayers = 6`（可配置）：第 1 层固定单一起点 `Battle`；第 `TotalLayers` 层固定唯一 `Boss`；中间层（第 2..`TotalLayers - 1` 层）每次结算完成后生成 **2–3 个不重复类型**的下一关候选选项（`Battle / Elite / Event / Reward / Shop / Rest`）。
  - **概率权重真实可控**（参考默认值，可配置化）：`Battle: 35 / Elite: 15 / Event: 18 / Reward: 15 / Shop: 9 / Rest: 8`；默认确保每次至少给 1 个战斗类或按剩余层数智能避免连续空战斗。
  - **局内保底计数器**（取代原全路径 DAG 修补）：
    - 跟踪 `HasVisitedEvent` 与 `HasVisitedReward`（或已出现/已进入计数）。
    - 当剩余中间层数 `<= 2` 且仍未遇过 `Event` 时，本轮候选必含 `Event`；仍未遇过 `Reward` 时，本轮候选必含 `Reward`。
    - 禁止在普通中间层全部选项都为同一种非战斗类型。
  - 严格确定性：所有随机抽取与每个候选的 `BattleSeed` 均由 `SeededRandomSource` 生成，同 seed 必复现。
- **保留向后兼容**：保留既有 `RunMapGenerator` 类不强制删文件，避免破坏 T17/T18.2 旧单测；但 `GameSessionPresenter` 的主流程切换为新的「**每层选关卡片模式**」（不再展示 DAG 连线路线图）。

### 4.2 B 部分：独立页面基座（Event / Reward / Shop / Rest / NextNodeChoice）
- **页面路由与背景清理**（彻底解决“进入奖励界面背后还是 `第 1 关 | R6`”的问题）：
  - 在 `GameSessionPresenter` 中管理互斥的顶层界面状态：`Start / Battle / NextNodeChoice / Event / Reward / Shop / Rest / Result`（同一时刻仅激活 1 个主内容页，共用干净的动态星阵背景）。
  - 进入 `NextNodeChoice / Event / Reward / Shop / Rest` 时：**隐藏 `MainBattleView` 的战斗 HUD**（关卡 `R6` 标题、我方/敌方速度栏、先手方、底部布阵/开战按钮、棋盘格）。
- **新增 4+1 个轻量独立视图基座**（放 `Assets/Scripts/UI/`，遵循无额外连线也能代码安全构建或挂载占位根节点的策略，方便用户后续按 Axure 替换布局）：
  1. `NextNodeChoicePageView`：顶部进度（`第 X / N 层 | 选择下一站`）+ 居中 2–3 张大卡片按钮（节点类型、中文标签、简短说明、`> 前往`）。
  2. `RewardPageView`：独立奖励页（顶部 `第 X / N 层 | 奖励节点` + 居中 3 张 Buff/遗物卡片 + 领取确认后回调返回选关页）。
  3. `EventPageView`：独立事件页基座（标题、事件正文占位、2–3 个选项按钮槽、离开/继续按钮）。
  4. `ShopPageView`：独立商店页基座（货币占位展示、商品卡片槽列表、离开/继续按钮）。
  5. `RestPageView`：独立休整页基座（恢复/强化/离开选项槽，先接占位或基础回血回调）。
  - 严禁出现 `\u25B6`；文案统一使用 ASCII `>` 或中文。

### 4.3 C 部分：原神式元素属性枚举与【元素附着】地基（`StarGrid.Core`）
- **新增 `ElementType` 枚举**（建议位置：`Assets/Scripts/Core/Element/ElementType.cs`）：
  ```csharp
  public enum ElementType
  {
      None = 0,
      Hydro = 1,   // 水
      Pyro = 2,    // 火
      Anemo = 3,   // 风
      Electro = 4, // 雷
      Cryo = 5,    // 冰
      Dendro = 6,  // 草
      Geo = 7      // 岩
  }
  ```
  同时提供 `ElementTypeUtility`：`FormatDisplayName(ElementType)`（返回 `"水"/"火"/"风"/"雷"/"冰"/"草"/"岩"/"无"`）与 `TryParseChinese(string, out ElementType)`（支持 `"水"` -> `ElementType.Hydro` 等）。
- **角色 / 模板可选扩展**：
  - `CharacterDefinition`、`CharacterProfile`、`UnitTemplate` 末尾增加可选只读属性 `ElementType Element { get; }`（**默认值 `ElementType.None`**，保证 100% 向后兼容既有 713 项单测）。
- **单位实时元素附着状态**（`ICharacterBase` / `CharacterBase`）：
  - 新增只读属性 `ElementType AttachedElement { get; }`（初始 `ElementType.None`）。
  - 新增受控方法 `ApplyElementAttachment(ElementType element)`（`None` 不覆盖或清空策略清晰写明；事件 `ElementAttachmentChanged` 供 UI 预留刷新）。
  - **本轮严禁实现元素反应逻辑**（仅记录/更新当前附着元素，并在注释中标记 `T21` 扩展入口）。
- **词条目录与文本解析扩展**（`KeywordCatalog` + `KeywordTextParser`）：
  - 新增词条：`kw_element_attach`，显示名 **`元素附着`**，分类 `KeywordCategory.Special`（或 `Attack`），模板文案：`给当前攻击附着 {0} 元素，命中敌人时给予对方 {0} 元素附着`（支持 **`【元素附着-水】`、`【元素附着-火】`、`【元素附着-风】`、`【元素附着-雷】`、`【元素附着-冰】`、`【元素附着-草】`、`【元素附着-岩】`**）。
  - 确保 `KeywordTextParser` 能正确识别 `【元素附着-水】` 这类中文参数令牌（目前正则/切分仅识别整数参数时，需扩展支持元素中文名参数而不破坏原有 `【护盾-400】` 等整数令牌解析）。
- **战斗管线最小透传**（`BattlePipeline` / `BattleModels`）：
  - 攻击命中目标且本次攻击携带非 `None` 附着元素（来源：攻击者技能或临时附着标记）时，调用目标的 `ApplyElementAttachment(...)`，并在 `BattleCombatEvent` / `BattleActionRecord` 记录可选 `AttachedElement` 字段供回放与日志展示。

---

## 5. 验收标准（WorkBuddy EditMode 单测 + 变异抽查）

1. **纯净度与兼容**：`StarGrid.Core.asmdef` 保持 `noEngineReferences: true`；既有 `713/713` EditMode 测试全部绿灯。
2. **T20 新增单测覆盖**：
   - `NextNodeChoiceGenerator`：
     - 首层固定为 `Battle` 单节点；末层固定唯一 `Boss`。
     - 中间层每次产出 `2..3` 个候选，确定性同 seed 复现。
     - 连续 50–100 组 seed 模拟整局推进：`Battle` 权重正常出现（不再被全路径修补挤没），且在进入 Boss 前 100% 满足 `Event` 与 `Reward` 保底出现逻辑。
   - 独立页面路由：进入 `Reward / Event / Shop / Rest / NextNodeChoice` 时，`MainBattleView` 的战斗 HUD 被隐藏、顶部显示当前层数与节点名，不再残留 `第 1 关 | R6`。
   - 元素枚举与解析：`ElementType` 7 元素值与中文互转正确；`KeywordTextParser` 正确解析 `【元素附着-水】` 等 7 种令牌且不破坏原有整数令牌（如 `【护盾-400】`）。
   - 元素附着状态：`CharacterBase.ApplyElementAttachment(...)` 状态切换与事件触发正确；`BattlePipeline` 命中附着后目标 `AttachedElement` 更新正确（不触发元素反应）。
   - 向后兼容：`CharacterDefinition` / `CharacterProfile` / `UnitTemplate` 旧构造默认 `ElementType.None`。
3. **变异抽查（≥4/4）**：去掉 Event/Reward 保底计数器、让 Reward 页不隐藏战斗 HUD、解析器破坏 `【元素附着-水】`、命中时未调用 `ApplyElementAttachment` 均需被单测捕获并还原。
4. **Git 提交**：排除 `ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声。
