# 模块化数据 JSON 字段与枚举字典（v1.0）

> 适用范围：StarFormation 纯 C# 核心数据层（`StarGrid.Core`，`noEngineReferences: true`）。  
> 本文档严格依据当前代码真实定义与 T48 叙事扩展契约整理，涵盖角色 Schema v2、七类房间配置（`Battle` / `Elite` / `Boss` / `Event` / `Reward` / `Shop` / `Rest`）、对话树、战斗房间规则、轻量叙事可选字段、全量枚举值与防御性扩展约束。

---

## 目录

- [[#1. 文档导航与存放路径约定]]
- [[#2. 房间通用顶层字段表]]
- [[#3. 战斗房间专属字段（combat、enemySlots、rules）|3. 战斗房间专属字段（combat、enemySlots、rules）]]
  - [[#3.1 combat 载荷字段表|3.1 combat 载荷字段表]]
  - [[#3.2 combat.enemySlots[] 字段表|3.2 combat.enemySlots[] 字段表]]
  - [[#3.3 combat.rules[] 字段表|3.3 combat.rules[] 字段表]]
- [[#4. 事件房间（event）、奖励房间（reward）、商店房间（shop）与休整房间（rest）字段表|4. 事件、奖励、商店与休整房间字段表]]
  - [[#4.1 event 载荷字段表（EventRoomPayload）|4.1 event 载荷字段表（EventRoomPayload）]]
  - [[#4.2 event.choices[] 字段表（EventChoiceDefinition）|4.2 event.choices[] 字段表（EventChoiceDefinition）]]
  - [[#4.3 outcomes[] 通用结算效果表（EventOutcomeDefinition，事件选项与对话树选项共用）|4.3 outcomes[] 通用结算效果表（EventOutcomeDefinition）]]
  - [[#4.4 reward 载荷字段表（RewardRoomPayload）|4.4 reward 载荷字段表（RewardRoomPayload）]]
  - [[#4.5 shop 载荷字段表（ShopRoomPayload）|4.5 shop 载荷字段表（ShopRoomPayload）]]
  - [[#4.6 rest 载荷字段表（RestRoomPayload）|4.6 rest 载荷字段表（RestRoomPayload）]]
- [[#5. 对话树（dialogueTree、nodes、choices）字段表与最小 JSON 模板|5. 对话树（dialogueTree、nodes、choices）字段表与最小 JSON 模板]]
  - [[#5.1 dialogueTree 顶层字段|5.1 dialogueTree 顶层字段]]
  - [[#5.2 dialogueTree.nodes[] 字段|5.2 dialogueTree.nodes[] 字段]]
  - [[#5.3 dialogueTree.nodes[].choices[] 字段|5.3 dialogueTree.nodes[].choices[] 字段]]
  - [[#5.4 最小可用对话树 JSON 模板]]
- [[#6. 角色 Schema v2 JSON 字段速查表]]
  - [[#6.1 角色顶层字段]]
  - [[#6.2 basicAttack / ultimate 节点字段|6.2 basicAttack / ultimate 节点字段]]
  - [[#6.3 passive 节点字段|6.3 passive 节点字段]]
  - [[#6.4 effects[] 结构化效果条目（CharacterEffectEntryDto）|6.4 effects[] 结构化效果条目（CharacterEffectEntryDto）]]
  - [[#6.5 dialogueHooks 轻量叙事短句对象（T48 可选契约）|6.5 dialogueHooks 轻量叙事短句对象（T48 可选契约）]]
- [[#7. 全量枚举值字典表]]
  - [[#7.1 CombatTriggerTiming（StarGrid.Core.Combat）|7.1 CombatTriggerTiming（StarGrid.Core.Combat）]]
  - [[#7.2 MapNodeType（StarGrid.Core.Map）|7.2 MapNodeType（StarGrid.Core.Map）]]
  - [[#7.3 ElementType（StarGrid.Core）|7.3 ElementType（StarGrid.Core）]]
  - [[#7.4 ElementReactionType（StarGrid.Core）|7.4 ElementReactionType（StarGrid.Core）]]
  - [[#7.5 RoomRuleEffectKind（StarGrid.Core.Rooms）|7.5 RoomRuleEffectKind（StarGrid.Core.Rooms）]]
  - [[#7.6 EventOutcomeKind（StarGrid.Core.Rooms）|7.6 EventOutcomeKind（StarGrid.Core.Rooms）]]
  - [[#7.7 RoomOutcomeStatus（StarGrid.Core.Rooms）|7.7 RoomOutcomeStatus（StarGrid.Core.Rooms）]]
  - [[#7.8 RoomPlayerActionKind（StarGrid.Core.Rooms）|7.8 RoomPlayerActionKind（StarGrid.Core.Rooms）]]
  - [[#7.9 RarityTier（StarGrid.Core）|7.9 RarityTier（StarGrid.Core）]]
  - [[#7.10 BuffCategory（StarGrid.Core.Buff）|7.10 BuffCategory（StarGrid.Core.Buff）]]
  - [[#7.11 BuffEffectType（StarGrid.Core.Buff）|7.11 BuffEffectType（StarGrid.Core.Buff）]]
  - [[#7.12 BossPhase（StarGrid.Core.Stage）|7.12 BossPhase（StarGrid.Core.Stage）]]
  - [[#7.13 KeywordCategory（StarGrid.Core.Keywords）|7.13 KeywordCategory（StarGrid.Core.Keywords）]]
  - [[#7.14 角色常用辅助枚举（StarGrid.Core）|7.14 角色常用辅助枚举（StarGrid.Core）]]
  - [[#7.15 CombatTargetSelector（StarGrid.Core.Combat）|7.15 CombatTargetSelector（StarGrid.Core.Combat）]]
  - [[#7.16 RelicEffectType（StarGrid.Core.Relic）|7.16 RelicEffectType（StarGrid.Core.Relic）]]
- [[#8. 防御性扩展说明（降级告警 vs 严格报错）]]
  - [[#8.1 会降级告警、不崩溃的场景（通过 *WithDiagnostics(..., out warnings) 收集）|8.1 会降级告警、不崩溃的场景]]
  - [[#8.2 仍会严格报错（抛 RoomDataValidationException）的结构性错误|8.2 仍会严格报错的结构性错误]]
- [[#9. 永久 Buff（Buffs）与遗物（Relics）JSON 字段表]]
  - [[#9.1 Buff 顶层字段表（BuffDefinition）]]
  - [[#9.2 遗物顶层字段表（RelicDefinition）]]
  - [[#9.3 passiveStatBonus 字段表（StatBonus）]]
  - [[#9.4 triggerEffects[] 字段表（RelicEffectEntry）|9.4 triggerEffects[] 字段表（RelicEffectEntry）]]
- [[#10. 词条目录（Keywords）JSON 字段表]]
  - [[#10.1 词条顶层字段表（KeywordDefinition）]]
- [[#11. Boss 阶段配置档（BossPhases）JSON 字段表]]
  - [[#11.1 Boss 阶段配置档顶层字段表（BossPhaseProfileDefinition）]]
  - [[#11.2 phaseConfig 字段表（BossPhaseConfigDto）]]
- [[#12. 地图配置（Maps）JSON 字段表]]
  - [[#12.1 地图配置顶层字段表（MapConfigDefinition）]]

---

## 1. 文档导航与存放路径约定

| 数据模块            | 默认目录                                | 加载方式                                                             | 核心加载器                         |
| --------------- | ----------------------------------- | ---------------------------------------------------------------- | ----------------------------- |
| 角色数据（Schema v2） | `Assets/Resources/Data/Characters/` | 单角色单文件（`<unitId>.json`），默认按顶层目录 `*.json` 排序加载（当前磁盘共 22 份：9 正式角色 + 1 Boss + 12 敌人） | `CharacterDatabaseJsonLoader` |
| 房间数据（Schema v1） | `Assets/Resources/Data/Rooms/`      | 按七类房间分子目录存放，默认 `recursive: true` 递归加载全部 `*.json` 并按路径 Ordinal 排序（当前磁盘共 7 份） | `RoomDatabaseJsonLoader`      |
| 永久 Buff（Schema v1） | `Assets/Resources/Data/Buffs/`      | 单 Buff 单文件（`<buffId>.json`），按顶层目录 `*.json` 排序加载（当前磁盘共 18 份），失败回退内置 18 项     | `BuffDatabaseJsonLoader`      |
| 遗物数据（Schema v2，向下兼容 v1） | `Assets/Resources/Data/Relics/`     | 单遗物单文件（`<relicId>.json`），按顶层目录 `*.json` 排序加载（当前磁盘共 25 份：12 件 1 星 + 9 件 2 星 + 4 件 3 星特殊机制），失败回退内置 25 件      | `RelicDatabaseJsonLoader`     |
| 词条目录（Schema v1） | `Assets/Resources/Data/Keywords/`   | 单词条单文件（`<id>.json`），按顶层目录 `*.json` 排序加载（当前磁盘共 68 份），失败回退内置词条目录 | `KeywordDatabaseJsonLoader`   |
| Boss 阶段配置档（Schema v1） | `Assets/Resources/Data/BossPhases/` | 单配置档单文件（`<profileId>.json`），按顶层目录 `*.json` 排序加载（当前磁盘共 1 份），失败回退内置默认档   | `BossPhaseDatabaseJsonLoader` |
| 地图配置（Schema v1） | `Assets/Resources/Data/Maps/` | 单地图单文件（`<mapId>.json`），按顶层目录 `*.json` 排序加载（当前磁盘共 1 份），失败回退内置 12 层默认大地图 | `MapConfigDatabaseJsonLoader` |

房间推荐子目录结构（共 7 类）：
- `Assets/Resources/Data/Rooms/Battle/`：普通战斗房（`MapNodeType.Battle`）
- `Assets/Resources/Data/Rooms/Elite/`：精英战斗房（`MapNodeType.Elite`）
- `Assets/Resources/Data/Rooms/Boss/`：Boss 战斗房（`MapNodeType.Boss`）
- `Assets/Resources/Data/Rooms/Event/`：事件房（`MapNodeType.Event`）
- `Assets/Resources/Data/Rooms/Reward/`：奖励房（`MapNodeType.Reward`）
- `Assets/Resources/Data/Rooms/Shop/`：商店房（`MapNodeType.Shop`）
- `Assets/Resources/Data/Rooms/Rest/`：休整房（`MapNodeType.Rest`）

> 说明：`RoomDatabaseJsonLoader.LoadFromDirectory` 与 `LoadFromDirectoryWithDiagnostics` 默认递归扫描 `Rooms/` 下全部子目录；同一 `RoomDatabase` 内所有 `roomId` 必须全局唯一。

[[#目录|↑ 返回目录]]

---

## 2. 房间通用顶层字段表

对应 C# 类型：`StarGrid.Core.Rooms.RoomDefinition`（`Assets/Scripts/Core/Rooms/RoomModels.cs`）。

| 字段名             | 类型                       | 必填    | 默认值        | 校验规则                                                                           | 说明                           |
| --------------- | ------------------------ | ----- | ---------- | ------------------------------------------------------------------------------ | ---------------------------- |
| `schemaVersion` | `int`                    | 否     | `1`        | `>= 1`                                                                         | 房间 JSON Schema 版本号           |
| `roomId`        | `string`                 | **是** | 无          | 非空、非纯空白，全局唯一                                                                   | 房间唯一标识（推荐 `ROOM_<类型缩写>_<名>`） |
| `displayName`   | `string`                 | **是** | 无          | 非空、非纯空白                                                                        | 房间展示名称                       |
| `nodeType`      | `string` (`MapNodeType`) | **是** | 无          | 合法 `MapNodeType`；支持全部七类 `Battle` / `Elite` / `Boss` / `Event` / `Reward` / `Shop` / `Rest` | 房间节点类型，决定必须挂载的载荷字段           |
| `layerMin`      | `int`                    | 否     | `1`        | `>= 1` 且 `<= layerMax`                                                         | 允许出现的最小层数                    |
| `layerMax`      | `int`                    | 否     | `layerMin` | `>= layerMin`                                                                  | 允许出现的最大层数                    |
| `weight`        | `int`                    | 否     | `100`      | `>= 0`                                                                         | 房间池抽取权重                      |
| `bgmKey`        | `string?`                | 否     | `null`     | 字符串或 `null`                                                                    | 进入房间时切换的背景音乐键                |
| `introDialogue` | `string?`                | 否     | `null`     | 字符串或 `null`                                                                    | 房间开场简短台词（向后兼容保留）             |
| `tags`          | `string[]`               | 否     | `[]`       | 若存在须为非空字符串数组                                                                   | 检索与池过滤标签                     |
| `loreTag`       | `string?`                | 否     | `null`     | 字符串或 `null`，严禁 `U+25B6`（T48 新增可选叙事字段，旧加载器静默忽略、向后兼容）                    | 房间世界观主题锚点（如 `LORE_BEACON_ECHO`、`LORE_STAR_MERCHANT`），详见 `世界观阵营与角色怪物房间联系表_v1.0.md` |
| `eventThreadId` | `string?`                | 否     | `null`     | 字符串或 `null`，严禁 `U+25B6`（T48 新增可选叙事字段，旧加载器静默忽略、向后兼容）                    | 跨房间连续叙事线程 ID（如 `THREAD_BROKEN_SPINDLE`），串联事件/商店/精英/Boss 伏笔 |
| `conditionTags` | `string[]`               | 否     | `[]`       | 可选非空字符串数组，采用 `key:value` 语法（如 `unit_in_party:寂灭_时空`、`has_relic:relic_star_compass`、`party_avg_hp_below:0.5`）（T48 新增可选叙事字段） | 房间级进入/变体/叙事触发条件标签列表（多标签默认 AND） |
| `combat`        | `object`                 | 条件必填  | `null`     | `nodeType` 为 `Battle` / `Elite` / `Boss` 时必填                                   | 战斗房间载荷（见第 3 节）               |
| `event`         | `object`                 | 条件必填  | `null`     | `nodeType` 为 `Event` 时必填                                                       | 事件房间载荷（见第 4.1 节）             |
| `reward`        | `object`                 | 条件必填  | `null`     | `nodeType` 为 `Reward` 时必填                                                      | 奖励房间载荷（见第 4.4 节）             |
| `shop`          | `object`                 | 条件必填  | `null`     | `nodeType` 为 `Shop` 时必填                                                        | 商店房间载荷（见第 4.5 节）             |
| `rest`          | `object`                 | 条件必填  | `null`     | `nodeType` 为 `Rest` 时必填                                                        | 休整房间载荷（见第 4.6 节）             |

[[#目录|↑ 返回目录]]

---

## 3. 战斗房间专属字段（combat、enemySlots、rules）

对应 C# 类型：`CombatRoomPayload`、`CombatEnemySlot`、`CombatRoomRuleDefinition`。

### 3.1 combat 载荷字段表

| 字段名                  | 类型                           | 必填    | 默认值            | 校验规则                  | 说明                                           |
| -------------------- | ---------------------------- | ----- | -------------- | --------------------- | -------------------------------------------- |
| `enemySlots`         | `CombatEnemySlot[]`          | **是** | 无              | 非空数组；`slotIndex` 不可重复 | 敌军九宫格站位编组                                    |
| `rewardTier`         | `string` (`MapNodeType`)     | 否     | 同房间 `nodeType` | 合法 `MapNodeType`      | 战后奖励档位                                       |
| `bossPhaseProfileId` | `string?`                    | 否     | `null`         | 字符串或 `null`           | Boss 三阶段配置档 ID（供 `BossBattleRoomHandler` 透传） |
| `rules`              | `CombatRoomRuleDefinition[]` | 否     | `[]`           | 可选数组；`ruleId` 房内唯一    | 战斗房间专属环境规则列表                                 |

[[#目录|↑ 返回目录]]

### 3.2 combat.enemySlots[] 字段表

| 字段名           | 类型       | 必填    | 默认值 | 校验规则                 | 说明                                   |
| ------------- | -------- | ----- | --- | -------------------- | ------------------------------------ |
| `slotIndex`   | `int`    | **是** | 无   | 闭区间 `[0..8]`，房内不可重复  | 九宫格列主序索引（前排 0/1/2，中排 3/4/5，后排 6/7/8） |
| `enemyUnitId` | `string` | **是** | 无   | 非空字符串，对应角色库 `unitId` | 敌方单位 ID                              |

[[#目录|↑ 返回目录]]

### 3.3 combat.rules[] 字段表

| 字段名           | 类型                                      | 必填    | 默认值    | 校验规则 / 防御策略                                                   | 说明                                           |
| ------------- | --------------------------------------- | ----- | ------ | ------------------------------------------------------------- | -------------------------------------------- |
| `ruleId`      | `string`                                | **是** | 无      | 严格校验：非空、房内不可重复                                                | 规则唯一 ID                                      |
| `displayName` | `string`                                | **是** | 无      | 严格校验：非空                                                       | 规则中文显示名                                      |
| `description` | `string?`                               | 否     | `""`   | 字符串或 `null`                                                   | 规则中文说明文案                                     |
| `trigger`     | `string` (`CombatTriggerTiming`)        | 否     | `None` | 防御性解析：兼容旧别名；未知值不报错，映射为 `Custom` 并保留 `rawTrigger` + 产出 warning | 规则触发时机                                       |
| `targetScope` | `string?`                               | 否     | `""`   | 防御性解析：已对接 `CombatTargetSelector`（见 7.15），大小写不敏感并兼容常见别名；未知值不报错，映射为 `Custom` 并保留原值 + 产出 warning | 空间目标作用范围（如 `AllAliveEnemies`、`FrontRowAllies`、`SelfAdjacent`） |
| `effectKind`  | `string` (`RoomRuleEffectKind`)         | 否     | `None` | 防御性解析：未知值不报错，映射为 `Custom` 并保留 `rawEffectKind` + 产出 warning    | 规则效果类型                                       |
| `value`       | `double?`                               | 否     | `null` | 若存在须为有限数值                                                     | 数值参数（如护盾量、百分比、层数）                            |
| `element`     | `string` (`ElementType`)                | 否     | `None` | 支持英文枚举名或中文单字；未知值回落 `None` + 产出 warning                        | 关联元素类型                                       |
| `keywords`    | `string[]`                              | 否     | `[]`   | 防御性解析：允许尚未注册的新词条，原样保留并产出 warning                              | 关联词条名称列表（不含方括号）                              |
| `isEnabled`   | `bool`                                  | 否     | `true` | 布尔值                                                           | 规则开关（便于灰度关闭）                                 |
| `extraParams` | `object` (`Dictionary<string, string>`) | 否     | `{}`   | 防御性保留未来扩展键值对并产出 warning；规则对象上的未知顶层键也会自动收入 `extraParams`       | 未来扩展参数透传字典                                   |

[[#目录|↑ 返回目录]]

---

## 4. 事件房间（event）、奖励房间（reward）、商店房间（shop）与休整房间（rest）字段表

### 4.1 event 载荷字段表（EventRoomPayload）

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `bodyText` | `string?` | 条件必填 | `""` | `dialogueTree` 为空时**必填**；有 `dialogueTree` 时可省略 | 旧版单段事件正文（向后兼容） |
| `choices` | `EventChoiceDefinition[]` | 条件必填 | `[]` | `dialogueTree` 为空时**必填且非空**；`choiceId` 不可重复 | 旧版事件选项列表（向后兼容） |
| `dialogueTree` | `DialogueTreeDefinition?` | 否 | `null` | 见第 5 节严格图校验 | 新版多段/分支对话树；与旧字段并存时以对话树为主 |

[[#目录|↑ 返回目录]]

### 4.2 event.choices[] 字段表（EventChoiceDefinition）

| 字段名              | 类型                         | 必填    | 默认值    | 校验规则          | 说明         |
| ---------------- | -------------------------- | ----- | ------ | ------------- | ---------- |
| `choiceId`       | `string`                   | **是** | 无      | 非空，同一事件内唯一    | 选项唯一 ID    |
| `label`          | `string`                   | **是** | 无      | 非空            | 按钮显示文案     |
| `requirementTag` | `string?`                  | 否     | `null` | 字符串或 `null`   | 选项前置解锁标签（旧单标签字段，向后兼容） |
| `conditionTags`  | `string[]`                 | 否     | `[]`   | 可选非空字符串数组（T48 新增可选契约，如 `unit_in_party:寂灭_时空`、`has_relic:...`） | 选项多条件解锁标签列表；与 `requirementTag` 并存时取 AND 并集 |
| `resultTexts`    | `string[]`                 | **是** | 无      | 非空数组，每项为非空字符串 | 选中后的多段结果文本 |
| `outcomes`       | `EventOutcomeDefinition[]` | 否     | `[]`   | 见 4.3         | 选项结算效果列表   |

[[#目录|↑ 返回目录]]

### 4.3 outcomes[] 通用结算效果表（EventOutcomeDefinition，事件选项与对话树选项共用）

| 字段名        | 类型                            | 必填    | 默认值    | 校验规则                                | 说明                                  |
| ---------- | ----------------------------- | ----- | ------ | ----------------------------------- | ----------------------------------- |
| `kind`     | `string` (`EventOutcomeKind`) | **是** | 无      | 合法 `EventOutcomeKind`               | 结算效果类型                              |
| `targetId` | `string?`                     | 条件必填  | `null` | `kind == RedirectToRoom` 时**必填且非空** | 目标 Buff ID / 遗物 ID / 重定向目标 `roomId` |
| `value`    | `double`                      | 否     | `0.0`  | 有限数值                                | 数值参数（货币数、比例、层数等）                    |

[[#目录|↑ 返回目录]]

### 4.4 reward 载荷字段表（RewardRoomPayload）

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `buffChoiceCount` | `int` | **是** | 无 | `>= 0` | Buff N 选 1 候选数量 |
| `relicChance` | `double` | 否 | `0.0` | 闭区间 `[0.0, 1.0]` | 触发遗物掉落概率 |
| `currencyMin` | `int` | 否 | `0` | `>= 0` | 货币最小掉落值 |
| `currencyMax` | `int` | 否 | `currencyMin` | `>= currencyMin` | 货币最大掉落值 |
| `allowSkip` | `bool` | 否 | `true` | 布尔值 | 是否允许玩家跳过领取 |
| `dialogueTree` | `DialogueTreeDefinition?` | 否 | `null` | 见第 5 节严格图校验 | 可选的领取前/后多段或分支对话树 |

[[#目录|↑ 返回目录]]

### 4.5 shop 载荷字段表（ShopRoomPayload）

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `offers` | `ShopItemOfferDefinition[]` | **是** | 无 | 非空数组；`offerId` 唯一 | 商店货架商品与服务列表 |
| `relicSlotCount` | `int` | 否 | `0` | `>= 0` | 中排遗物槽位数量 |
| `refreshCost` | `int` | 否 | `0` | `>= 0` | 刷新货架所需货币 |
| `allowSkip` | `bool` | 否 | `true` | 布尔值 | 是否允许未购买直接离开 |
| `dialogueTree` | `DialogueTreeDefinition?` | 否 | `null` | 见第 5 节严格图校验 | 可选的进店对话树 |

#### shop.offers 条目字段表（ShopItemOfferDefinition）

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `offerId` | `string` | **是** | 无 | 非空；同商店内唯一 | 货品唯一 ID |
| `displayName` | `string` | **是** | 无 | 非空 | 货品中文显示名称 |
| `itemKind` | `string` | **是** | 无 | 非空（推荐 `Consumable` / `Buff` / `Relic` / `Service`） | 货品类型标记 |
| `targetId` | `string?` | 否 | `null` | 可空 | 关联的具体 Buff/遗物/服务 ID |
| `price` | `int` | **是** | 无 | `>= 0` | 售价 |
| `stock` | `int` | 否 | `1` | `>= 0` | 初始库存数量 |
| `description` | `string?` | 否 | `""` | 可空 | 货品说明文案 |
| `conditionTags` | `string[]` | 否 | `[]` | 可选非空字符串数组（T48 新增可选契约，如 `unit_in_party:星灵_霜星天鹅`、`currency_at_least:120`） | 货品隐藏解锁或特供条件标签（旧加载器静默忽略，T49 接入求值） |

[[#目录|↑ 返回目录]]

### 4.6 rest 载荷字段表（RestRoomPayload）

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `options` | `RestOptionDefinition[]` | **是** | 无 | 非空数组；`optionId` 唯一 | 休整营地行动选项列表 |
| `allowSkip` | `bool` | 否 | `true` | 布尔值 | 是否允许跳过休整直接离开 |
| `dialogueTree` | `DialogueTreeDefinition?` | 否 | `null` | 见第 5 节严格图校验 | 可选的入营对话树 |

#### rest.options 条目字段表（RestOptionDefinition）

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `optionId` | `string` | **是** | 无 | 非空；同营地内唯一 | 选项唯一 ID |
| `displayName` | `string` | **是** | 无 | 非空 | 选项中文显示名称 |
| `actionKind` | `string` | **是** | 无 | 非空（推荐 `HealPercent` / `Upgrade` / `Custom`） | 行动类型标记 |
| `value` | `double?` | 否 | `null` | 可空；非 NaN / Infinity | 数值参数（如回复比例 `0.35`） |
| `description` | `string?` | 否 | `""` | 可空 | 选项说明文案 |
| `isEnabled` | `bool` | 否 | `true` | 布尔值 | 是否启用该选项 |
| `conditionTags` | `string[]` | 否 | `[]` | 可选非空字符串数组（T48 新增可选契约，如 `party_avg_hp_below:0.5`） | 休整隐藏/强化选项前置条件标签（旧加载器静默忽略，T49 接入求值） |

[[#目录|↑ 返回目录]]

---

## 5. 对话树（dialogueTree、nodes、choices）字段表与最小 JSON 模板

对应 C# 类型：`DialogueTreeDefinition`、`DialogueNodeDefinition`、`DialogueChoiceNode`（`Assets/Scripts/Core/Rooms/DialogueTreeModels.cs`）。

### 5.1 dialogueTree 顶层字段

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `startNodeId` | `string` | **是** | 无 | 非空，且必须存在于 `nodes` 中 | 起始对话节点 ID |
| `nodes` | `DialogueNodeDefinition[]` | **是** | 无 | 非空数组；`nodeId` 唯一；禁止断链；禁止无出口纯环路（允许分支汇聚） | 全部对话节点列表 |

[[#目录|↑ 返回目录]]

### 5.2 dialogueTree.nodes[] 字段

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `nodeId` | `string` | **是** | 无 | 非空，树内唯一 | 节点唯一 ID |
| `speakerName` | `string?` | 否 | `null` | 字符串或 `null` | 说话人名称 |
| `portraitKey` | `string?` | 否 | `null` | 字符串或 `null`（对齐 `CharacterPortraitCatalog`） | 立绘资源键 |
| `text` | `string` | **是** | 无 | 非空 | 对话正文 |
| `nextNodeId` | `string?` | 否 | `null` | 非空时必须指向已存在的 `nodeId` | 无分支时的线性下一节点 ID |
| `choices` | `DialogueChoiceNode[]` | 否 | `[]` | 同节点内 `choiceId` 唯一 | 分支选项列表 |
| *(只读计算属性)* `IsEnd` | `bool` | 计算 | — | 无 `nextNodeId` 且无 `choices` 时为 `true` | 是否为对话终点节点 |

[[#目录|↑ 返回目录]]

### 5.3 dialogueTree.nodes[].choices[] 字段

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `choiceId` | `string` | **是** | 无 | 非空，同节点内唯一 | 选项唯一 ID |
| `label` | `string` | **是** | 无 | 非空 | 选项文案 |
| `requirementTag` | `string?` | 否 | `null` | 字符串或 `null` | 前置标签条件（旧单标签字段，向后兼容） |
| `conditionTags` | `string[]` | 否 | `[]` | 可选非空字符串数组（T48 新增可选契约，与 `requirementTag` 并存时取 AND 并集） | 对话分支多条件解锁标签（如 `unit_in_party:寂灭_时空`、`has_relic:relic_star_compass`） |
| `nextNodeId` | `string?` | 否 | `null` | 非空时必须指向已存在的 `nodeId`；为 `null` 表示选中后结束对话 | 选项跳转目标节点 ID |
| `outcomes` | `EventOutcomeDefinition[]` | 否 | `[]` | 复用 4.3 `EventOutcomeDefinition` 校验 | 选中该分支时触发的结算效果 |

[[#目录|↑ 返回目录]]

### 5.4 最小可用对话树 JSON 模板

```json
{
  "startNodeId": "n_start",
  "nodes": [
    {
      "nodeId": "n_start",
      "speakerName": "星海信标",
      "portraitKey": null,
      "text": "信标发出微弱的星光脉冲。",
      "nextNodeId": null,
      "choices": [
        {
          "choiceId": "c_accept",
          "label": "回应脉冲",
          "requirementTag": null,
          "nextNodeId": "n_end",
          "outcomes": [
            { "kind": "ModifyCurrency", "targetId": null, "value": 20 }
          ]
        }
      ]
    },
    {
      "nodeId": "n_end",
      "speakerName": "星海信标",
      "portraitKey": null,
      "text": "星尘落入行囊，信标重归沉寂。",
      "nextNodeId": null,
      "choices": []
    }
  ]
}
```

[[#目录|↑ 返回目录]]

---

## 6. 角色 Schema v2 JSON 字段速查表

基于 `CharacterDatabaseDtos.cs` 与 `CharacterDatabaseJsonLoader.cs` 真实定义整理。

### 6.1 角色顶层字段

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `schemaVersion` | `int` | 否 | `2` | `>= 1` | 角色 Schema 版本 |
| `unitId` | `string` | **是** | 无 | 非空，角色库全局唯一 | 角色唯一 ID（与文件名一致） |
| `displayName` | `string` | **是** | 无 | 非空 | 角色显示名 |
| `title` | `string` | **是** | 无 | 非空 | 角色称号 |
| `teamSide` | `string` (`TeamSide`) | 否 | `Player` | `Player` / `Enemy` | 所属阵营 |
| `isPlayerRoster` | `bool?` | 否 | `teamSide == Player` | 布尔或 `null` | 是否进入玩家招募池 |
| `roleType` | `string` (`RoleType`) | **是** | 无 | `Tank` / `DPS` / `Balanced` / `Speedster` | 基础职业定位 |
| `advancedRoleFlags` | `string` (`AdvancedRoleFlags`) | 否 | `None` | 位掩码组合（如 `"StarAwakener, StarSeer"`） | 高级职业位掩码 |
| `rarity` | `string` / `int` (`RarityTier`) | 否 | `OneStar` | `OneStar`(1) / `TwoStar`(2) / `ThreeStar`(3) | 星级分级 |
| `element` | `string` (`ElementType`) | 否 | `None` | 合法 `ElementType` | 角色元素属性 |
| `maxHp` | `int` | **是** | 无 | `>= 0` | 最大生命 |
| `attack` | `int` | **是** | 无 | `>= 0` | 攻击力 |
| `defense` | `int` | **是** | 无 | `>= 0` | 防御力 |
| `speed` | `int` | **是** | 无 | `>= 0` | 速度 |
| `basicAttack` | `BasicAttackDto` | **是** | 无 | 见 6.2 | 普攻定义 |
| `ultimate` | `UltimateDto` | **是** | 无 | 见 6.2 | 大招定义 |
| `passive` | `PassiveLayersDto?` | 否 | `Empty` | 见 6.3 | 三层被动定义 |
| `critRate` | `double?` | 否 | `null` | `[0.0, 1.0]` 或 `null` | 可选暴击率覆写 |
| `critResist` | `double?` | 否 | `null` | `[0.0, 1.0]` 或 `null` | 可选防暴率覆写 |
| `blockRate` | `double?` | 否 | `null` | `[0.0, 1.0]` 或 `null` | 可选格挡率覆写 |
| `pierceRate` | `double?` | 否 | `null` | `[0.0, 1.0]` 或 `null` | 可选破击率覆写 |
| `maxUltimatePoints` | `int?` | 否 | `null` | `>= 1` 或 `null` | 可选大招能量上限覆写 |
| `customKeywords` | `CustomKeywordDto[]` | 否 | `[]` | `{ name, description }`；禁与全局词条或角色内重名 | 角色专有词条列表 |
| `effects` | `CharacterEffectEntryDto[]` | 否 | `[]` | 见 6.4 | 角色级结构化效果列表 |
| `faction` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6`（T48 新增可选叙事字段，旧加载器静默忽略、向后兼容） | 角色/怪物世界观阵营标识（如 `star_compass_accord`、`oblivion_arbiter`、`clockwork_overmind`、`rift_remnants`） |
| `originTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6`（T48 新增可选叙事字段，旧加载器静默忽略、向后兼容） | 角色出身/构体谱系标签（如 `ORIGIN_CLOCKWORK_EXILE`、`ORIGIN_AEGIS_FOUNDRY`），供房间 `conditionTags` 的 `origin_in_party:*` 匹配 |
| `dialogueHooks` | `object?` | 否 | `null` | 可选轻量叙事短句对象，严禁 `U+25B6`（T48 新增可选叙事字段，见 6.5） | 遭遇/开战/战后/共振及特定怪物/房间触发短句集合 |

[[#目录|↑ 返回目录]]

### 6.2 basicAttack / ultimate 节点字段

| 字段名           | 类型                          | 必填    | 默认值   | 说明                    |
| ------------- | --------------------------- | ----- | ----- | --------------------- |
| `name`        | `string`                    | **是** | 无     | 技能名称                  |
| `description` | `string`                    | **是** | 无     | 技能文案（严禁包含字符 `U+25B6`） |
| `multiplier`  | `double`                    | 否     | `1.0` | 技能伤害倍率（`>= 0` 有限数值）   |
| `effects`     | `CharacterEffectEntryDto[]` | 否     | `[]`  | 技能绑定的结构化效果列表          |

[[#目录|↑ 返回目录]]

### 6.3 passive 节点字段

| 字段名 | 类型 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- | --- |
| `name` | `string?` | 否 | `null` | 被动名称；`null` 时回退职业默认被动名 |
| `roleLayer` | `string?` | 否 | `null` | 第一层（职业共有层）；`null` 时回退职业默认文案 |
| `persistentLayer` | `string?` | 否 | `""` | 第二层（长期共有效果层） |
| `triggerLayer` | `string?` | 否 | `""` | 第三层（条件触发专属层） |
| `effects` | `CharacterEffectEntryDto[]` | 否 | `[]` | 被动绑定的结构化效果列表 |

[[#目录|↑ 返回目录]]

### 6.4 effects[] 结构化效果条目（CharacterEffectEntryDto）

| 字段名 | 类型 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- | --- |
| `trigger` | `string` | **是** | 无 | 触发时机字符串；通过只读计算属性 `TriggerTiming` 映射为 `CombatTriggerTiming`（兼容旧别名，未知值降级为 `Custom`） |
| `condition` | `string?` | 否 | `null` | 可选前置条件（如 `SelfHasShield`、`SelfInFrontColumn`） |
| `target` | `string` | **是** | 无 | 目标选择器（如 `PrimaryTarget`、`Self`、`AllAliveAllies`） |
| `effect` | `string` | **是** | 无 | 效果标识（如 `ApplyElementAttachment`、`ApplySpiritShield`、`GrantKeywords`） |
| `value` | `double?` | 否 | `null` | 可选有限数值参数 |
| `element` | `string` (`ElementType`) | 否 | `None` | 可选元素类型参数 |
| `keywords` | `string[]` | 否 | `[]` | 可选词条名称数组（不含方括号） |

[[#目录|↑ 返回目录]]

### 6.5 dialogueHooks 轻量叙事短句对象（T48 可选契约）

> 定位：向后兼容的轻量叙事扩展字段（全部子字段可选，旧版 `CharacterDatabaseJsonLoader` 静默忽略、零报错；完整阵营与触发映射见 `docs/design/世界观阵营与角色怪物房间联系表_v1.0.md`）。

| 字段名 | 类型 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- | --- |
| `onEncounter` | `string[]` | 否 | `[]` | 遭遇敌人或入阵时的短句池（6～20 字，严禁 `U+25B6`） |
| `onBattleStart` | `string[]` | 否 | `[]` | 开战首回合闪现短句池 |
| `onPostBattle` | `string[]` | 否 | `[]` | 战斗胜利后低语短句池 |
| `onResonance` | `string[]` | 否 | `[]` | 释放大招或触发【共振】时的 6～12 字高光短句池 |
| `specificTriggers` | `object[]` | 否 | `[]` | 针对特定怪物或房间的精准短句条目数组：`{ "targetId": "<unitId 或 roomId>", "timing": "OnBattleStart / OnPostBattle / OnRoomEnter", "line": "..." }` |

[[#目录|↑ 返回目录]]

---

## 7. 全量枚举值字典表

### 7.1 CombatTriggerTiming（StarGrid.Core.Combat）

| 枚举名                  | 数值   | 中文可读名  | 触发语义说明                              |
| -------------------- | ---- | ------ | ----------------------------------- |
| `None`               | `0`  | 未指定    | 未指定或无效占位                            |
| `OnBattleStart`      | `1`  | 战斗开始时  | 双方入阵后、第 1 回合前                       |
| `OnBattleEnd`        | `2`  | 战斗结束时  | 胜负已定后                               |
| `OnFullRoundStart`   | `3`  | 完整大回合前 | 本轮所有人行动前                            |
| `OnFullRoundEnd`     | `4`  | 完整大回合后 | 本轮所有人行动后                            |
| `OnBeforeAction`     | `5`  | 出手前    | 单位普攻或大招执行前                          |
| `OnAfterAction`      | `6`  | 出手后    | 单位普攻或大招执行后                          |
| `OnBasicAttackHit`   | `7`  | 普攻命中时  | 普攻命中目标时                             |
| `OnUltimateStart`    | `8`  | 大招施放时  | 大招开始施放时                             |
| `OnUltimateHit`      | `9`  | 大招命中时  | 大招命中目标时                             |
| `OnUltimateResolved` | `10` | 大招结算后  | 大招全部结算完毕后                           |
| `OnBeforeDamaged`    | `11` | 受击前    | 即将结算伤害前                             |
| `OnAfterDamaged`     | `12` | 受击后    | 伤害已扣血或扣护盾后                          |
| `OnElementReaction`  | `13` | 元素反应后  | 触发元素反应后                             |
| `OnBeforeDeath`      | `14` | 死亡前    | 单位死亡前，可做免死/复生判定                     |
| `OnUnitDefeated`     | `15` | 单位阵亡后  | 单位被击败或死亡后                           |
| `Custom`             | `16` | 自定义触发器 | 自定义/未来扩展触发器，配合 `rawTrigger` 保留原值不崩溃 |

**旧别名兼容映射表（`CombatTriggerTimingHelper.LegacyAliases`，大小写不敏感）：**

| 旧别名 | 映射目标枚举 |
| --- | --- |
| `OnRoundStart` | `CombatTriggerTiming.OnFullRoundStart` |
| `OnRoundEnd` | `CombatTriggerTiming.OnFullRoundEnd` |
| `OnDamaged` | `CombatTriggerTiming.OnAfterDamaged` |
| `OnHit` | `CombatTriggerTiming.OnBasicAttackHit` |
| `OnDeath` | `CombatTriggerTiming.OnUnitDefeated` |
| `OnTurnStart` | `CombatTriggerTiming.OnBeforeAction` |
| `OnTurnEnd` | `CombatTriggerTiming.OnAfterAction` |

[[#目录|↑ 返回目录]]

### 7.2 MapNodeType（StarGrid.Core.Map）

| 枚举名      | 数值  | 中文解释       |
| -------- | --- | ---------- |
| `Battle` | `0` | 普通战斗节点     |
| `Elite`  | `1` | 精英战斗节点     |
| `Event`  | `2` | 随机事件节点     |
| `Rest`   | `3` | 休整节点       |
| `Shop`   | `4` | 商店节点       |
| `Boss`   | `5` | 关底 Boss 节点 |
| `Reward` | `6` | 奖励补给节点     |

[[#目录|↑ 返回目录]]

### 7.3 ElementType（StarGrid.Core）

| 枚举名 | 数值 | 中文名 | 说明 |
| --- | --- | --- | --- |
| `None` | `0` | 无 | 无元素属性 |
| `Hydro` | `1` | 水 | 可直接附着 |
| `Pyro` | `2` | 火 | 可直接附着 |
| `Anemo` | `3` | 风 | 仅攻击携带触发反应，不可直接附着 |
| `Electro` | `4` | 雷 | 可直接附着 |
| `Cryo` | `5` | 冰 | 仅攻击携带触发反应，不可直接附着 |
| `Dendro` | `6` | 草 | 可直接附着 |
| `Geo` | `7` | 岩 | 仅攻击携带触发反应，不可直接附着 |

[[#目录|↑ 返回目录]]

### 7.4 ElementReactionType（StarGrid.Core）

| 枚举名 | 数值 | 中文名 | 触发组合说明 |
| --- | --- | --- | --- |
| `None` | `0` | 无 | 未触发元素反应 |
| `Vaporize` | `1` | 蒸发 | 水 + 火 / 火 + 水（可逆向） |
| `Melt` | `2` | 融化 | 火 + 冰（不可逆向） |
| `Superconduct` | `3` | 超导 | 冰 + 雷 / 雷 + 冰（可逆向） |
| `Overload` | `4` | 超载 | 火 + 雷 / 雷 + 火（可逆向） |
| `ElectroCharged` | `5` | 感电 | 水 + 雷 / 雷 + 水（可逆向） |
| `BloomHydro` | `6` | 绽放（水） | 草 + 水 / 水 + 草（可逆向） |
| `BloomElectro` | `7` | 绽放（雷） | 草 + 雷 / 雷 + 草（可逆向） |
| `Swirl` | `8` | 扩散 | 风 + 水/火/雷/冰（不可逆向） |
| `Crystallize` | `9` | 结晶 | 岩 + 水/火/雷/冰（不可逆向） |
| `Freeze` | `10` | 冻结 | 冰 + 水（不可逆向） |
| `Burning` | `11` | 燃烧 | 火 + 草 / 草 + 火（可逆向） |

[[#目录|↑ 返回目录]]

### 7.5 RoomRuleEffectKind（StarGrid.Core.Rooms）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `None` | `0` | 未指定或无效占位 |
| `GrantBuff` | `1` | 赋予永久或局内 Buff |
| `GrantRelic` | `2` | 赋予遗物 |
| `ApplyShield` | `3` | 施加护盾或灵盾 |
| `ApplyElementAttachment` | `4` | 施加元素附着 |
| `GrantKeywords` | `5` | 赋予战斗词条 |
| `ModifyAttackPercent` | `6` | 按百分比修正攻击力 |
| `ModifyDamageTakenPercent` | `7` | 按百分比修正所受伤害 |
| `HealPercent` | `8` | 按最大生命百分比回复生命 |
| `DamagePercent` | `9` | 按最大生命百分比造成伤害 |
| `SpawnEnemy` | `10` | 召唤或增援敌方单位 |
| `Custom` | `11` | 自定义或未来扩展效果（保留 `rawEffectKind` 不崩溃） |

[[#目录|↑ 返回目录]]

### 7.6 EventOutcomeKind（StarGrid.Core.Rooms）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `GrantBuff` | `0` | 赋予 Buff（`targetId` 为 Buff ID） |
| `GrantRelic` | `1` | 赋予遗物（`targetId` 为遗物 ID） |
| `ModifyCurrency` | `2` | 增减货币（`value` 为变化量） |
| `HealPercent` | `3` | 按百分比回复生命（`value` 如 `0.15`） |
| `DamagePercent` | `4` | 按百分比扣减生命（`value` 如 `0.1`） |
| `RedirectToRoom` | `5` | 重定向跳转到指定房间（`targetId` 必填目标 `roomId`） |

[[#目录|↑ 返回目录]]

### 7.7 RoomOutcomeStatus（StarGrid.Core.Rooms）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `Completed` | `0` | 房间正常结算完成 |
| `Redirected` | `1` | 房间结算并触发重定向跳转 |
| `Skipped` | `2` | 玩家选择跳过（如奖励房跳过领取） |
| `Failed` | `3` | 房间挑战失败（如战斗战败） |

[[#目录|↑ 返回目录]]

### 7.8 RoomPlayerActionKind（StarGrid.Core.Rooms）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `CompleteCombat` | `0` | 提交战斗胜负结算 |
| `SelectEventChoice` | `1` | 提交事件房间选项 ID |
| `ClaimReward` | `2` | 领取奖励房奖励 |
| `SkipReward` | `3` | 跳过奖励房奖励 |

[[#目录|↑ 返回目录]]

### 7.9 RarityTier（StarGrid.Core）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `OneStar` | `1` | 1星 |
| `TwoStar` | `2` | 2星 |
| `ThreeStar` | `3` | 3星 |

[[#目录|↑ 返回目录]]

### 7.10 BuffCategory（StarGrid.Core.Buff）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `BaseStat` | `0` | 基础数值类 |
| `FormationSynergy` | `1` | 站位协同类 |
| `ConditionalRhythm` | `2` | 条件触发与节奏类 |
| `ArmorBreakFervor` | `3` | 破防与战意类 |

[[#目录|↑ 返回目录]]

### 7.11 BuffEffectType（StarGrid.Core.Buff）

| 枚举名                           | 数值   | 中文解释                |
| ----------------------------- | ---- | ------------------- |
| `GlobalSpeedPercent`          | `0`  | 全局速度百分比提升           |
| `GlobalAttackFlat`            | `1`  | 全局攻击力固定值提升          |
| `GlobalDefenseFlat`           | `2`  | 全局防御力固定值提升          |
| `GlobalMaxHpPercent`          | `3`  | 全局最大生命百分比提升         |
| `AdjacentDefenseFlat`         | `4`  | 相邻站位防御力固定值提升        |
| `GlobalAttackPercent`         | `5`  | 全局攻击力百分比提升          |
| `GlobalMaxHpFlat`             | `6`  | 全局最大生命固定值提升         |
| `GlobalSpeedFlat`             | `7`  | 全局速度固定值提升           |
| `FrontRowDefenseFlat`         | `8`  | 前排（1/2/3 位）防御力固定值提升 |
| `FrontRowDamageReductionFlat` | `9`  | 前排固定减伤              |
| `MidRowAttackFlat`            | `10` | 中排（4/5/6 位）攻击力固定值提升 |
| `MidRowSpeedFlat`             | `11` | 中排速度固定值提升           |
| `BackRowAttackFlat`           | `12` | 后排（7/8/9 位）攻击力固定值提升 |
| `FirstMoverStrikeBonus`       | `13` | 先手打击增伤              |
| `LowHpGuardReduction`         | `14` | 低血量守护减伤             |
| `LowHpCounterAttackBonus`     | `15` | 低血量反击攻击加成           |
| `RoundStartRegenFlat`         | `16` | 大回合开始固定回血           |
| `ArmorPierceFlat`             | `17` | 固定破防（无视防御）          |
| `BattleFervorPerHit`          | `18` | 战意：每次受击/命中叠层增益      |

[[#目录|↑ 返回目录]]

### 7.12 BossPhase（StarGrid.Core.Stage）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `Phase1` | `1` | Boss 第一阶段（默认血量比例 `> 0.66`） |
| `Phase2` | `2` | Boss 第二阶段（默认血量比例 `> 0.33` 且 `<= 0.66`） |
| `Phase3` | `3` | Boss 第三阶段（默认血量比例 `<= 0.33`，进入过载） |

[[#目录|↑ 返回目录]]

### 7.13 KeywordCategory（StarGrid.Core.Keywords）

| 枚举名 | 数值 | 中文解释 |
| --- | --- | --- |
| `Attack` | `0` | 攻击类词条 |
| `Defense` | `1` | 防御类词条 |
| `Control` | `2` | 限制类词条 |
| `Support` | `3` | 辅助类词条 |
| `Special` | `4` | 特殊类词条 |

[[#目录|↑ 返回目录]]

### 7.14 角色常用辅助枚举（StarGrid.Core）

- `TeamSide`：`Player = 0`（我方）、`Enemy = 1`（敌方）
- `RoleType`：`Tank = 0`（承伤）、`DPS = 1`（输出）、`Balanced = 2`（均衡）、`Speedster = 3`（高速）
- `AdvancedRoleFlags`（`[Flags]` 位掩码）：`None = 0`、`StarAwakener = 1`（星启）、`StarSeer = 2`（星视）

[[#目录|↑ 返回目录]]

### 7.15 CombatTargetSelector（StarGrid.Core.Combat）

> 保留既有 `StarGrid.Core.Effects.EffectTargetScope`（`Unit` / `Team` / `Global`）不动；本枚举专用于战斗房间规则、效果钩子总线与空间目标解析器（`CombatTargetSelectorResolver`），基于列主序九宫格规则（前排 `0/1/2` 对应运行态槽位 `1/2/3`，中排 `3/4/5` 对应 `4/5/6`，后排 `6/7/8` 对应 `7/8/9`）。

| 枚举名 | 数值 | 中文可读名 | 语义说明 |
| --- | --- | --- | --- |
| `None` | `0` | 未指定 | 未指定或无效占位，解析返回空集合 |
| `Self` | `1` | 自己 | 当前效果主体单位（`SourceUnit`） |
| `Attacker` | `2` | 攻击者 | 当前攻击发起方单位（`Attacker`） |
| `PrimaryTarget` | `3` | 受击者 | 受击者 / 当前主目标（`PrimaryTarget`，缺失时回退 `TargetUnit`） |
| `SelfFrontOne` | `4` | 自己前方一位 | 自己同横排前一列单位；前排单位无前方，返回空 |
| `SelfBehindOne` | `5` | 自己后方一位 | 自己同横排后一列单位；后排单位无后方，返回空 |
| `SelfAdjacent` | `6` | 自己十字相邻 | 自己上下左右十字相邻存活单位（角落/边缘自动裁剪且跳过空位与阵亡单位） |
| `SelfSurrounding` | `7` | 自己周围八格 | 自己周围九宫格 8 格存活单位（不含自己，边缘自动裁剪） |
| `SelfSameRow` | `8` | 自己同行 | 与自己位于同一视觉横排的全部存活友方 |
| `SelfSameColumn` | `9` | 自己同列 | 与自己位于同一纵列（前/中/后排）的全部存活友方 |
| `TargetFrontOne` | `10` | 受击者前方一位 | 受击者同横排前一列单位；前排单位无前方，返回空 |
| `TargetBehindOne` | `11` | 受击者后方一位 | 受击者同横排后一列单位；后排单位无后方，返回空 |
| `TargetAdjacent` | `12` | 受击者十字相邻 | 受击者上下左右十字相邻存活同阵营单位 |
| `TargetSurrounding` | `13` | 受击者周围八格 | 受击者周围九宫格 8 格存活同阵营单位（不含受击者） |
| `TargetSameRow` | `14` | 受击者同行 | 与受击者位于同一视觉横排的全部存活同阵营单位 |
| `TargetSameColumn` | `15` | 受击者同列 | 与受击者位于同一纵列（前/中/后排）的全部存活同阵营单位 |
| `AllAliveAllies` | `16` | 全部存活友方 | 当前参考阵营全部存活友方（全局规则默认以我方为友方） |
| `AllAliveEnemies` | `17` | 全部存活敌方 | 当前参考阵营全部存活敌方（全局规则默认以敌方为敌方） |
| `FrontRowAllies` | `18` | 我方前排 | 友方前排（列主序 0/1/2，运行态槽位 1/2/3）全部存活单位 |
| `MidRowAllies` | `19` | 我方中排 | 友方中排（列主序 3/4/5，运行态槽位 4/5/6）全部存活单位 |
| `BackRowAllies` | `20` | 我方后排 | 友方后排（列主序 6/7/8，运行态槽位 7/8/9）全部存活单位 |
| `FrontRowEnemies` | `21` | 敌方前排 | 敌方前排（列主序 0/1/2，运行态槽位 1/2/3）全部存活单位 |
| `MidRowEnemies` | `22` | 敌方中排 | 敌方中排（列主序 3/4/5，运行态槽位 4/5/6）全部存活单位 |
| `BackRowEnemies` | `23` | 敌方后排 | 敌方后排（列主序 6/7/8，运行态槽位 7/8/9）全部存活单位 |
| `AllAliveUnits` | `24` | 全场存活单位 | 敌我双方全部存活单位（去重并按槽位稳定排序） |
| `LowestHpAlly` | `25` | 最低血量比例友方 | 当前血量比例最低的 1 名存活友方（同比例按槽位升序决胜） |
| `HighestAtkEnemy` | `26` | 最高攻击力敌方 | 当前攻击力最高的 1 名存活敌方（同攻击力按槽位升序决胜） |
| `Custom` | `27` | 自定义目标 | 自定义 / 未来扩展占位，保留 `rawTargetScope` 不崩溃 |

**常见别名兼容与防御降级说明（`CombatTargetSelectorHelper.ParseOrCustom`）：**

| 别名（大小写不敏感） | 映射目标枚举 |
| --- | --- |
| `Victim` / `Defender` / `Target` | `CombatTargetSelector.PrimaryTarget` |
| `AllAllies` | `CombatTargetSelector.AllAliveAllies` |
| `AllEnemies` | `CombatTargetSelector.AllAliveEnemies` |
| `AllUnits` | `CombatTargetSelector.AllAliveUnits` |
| `SelfFront` / `SelfBehind` | `CombatTargetSelector.SelfFrontOne` / `CombatTargetSelector.SelfBehindOne` |
| `TargetFront` / `TargetBehind` | `CombatTargetSelector.TargetFrontOne` / `CombatTargetSelector.TargetBehindOne` |

- 空字符串或纯空白映射为 `CombatTargetSelector.None` 并输出可读 warning。
- 未知字符串（含纯数字字符串）不抛异常，统一映射为 `CombatTargetSelector.Custom` 并输出可读 warning，`RoomRuleDispatcher` 执行时写入诊断日志并优雅跳过。

[[#目录|↑ 返回目录]]

### 7.16 RelicEffectType（StarGrid.Core.Relic）

对应 C# 类型：`StarGrid.Core.Relic.RelicEffectType`（`Assets/Scripts/Core/Relic/RelicEffectEntry.cs`）。

| 枚举名 | 数值 | 中文解释 | 说明 |
| --- | --- | --- | --- |
| `None` | `0` | 未指定 | 未指定或空值 |
| `ApplyKeywordStatus` | `1` | 施加词条状态 | 施加词条/状态效果（如 `【暴击提升-15】`、`【受伤降低-12】`、`【战役激增-6】`、`【死亡复生-30】` 等） |
| `AddShield` | `2` | 施加固定护盾 | 直接为目标施加固定护盾值 |
| `ModifyPoints` | `3` | 增减大招点数 | 直接增减目标大招点数（正数增加，负数降低） |
| `Custom` | `4` | 自定义效果 | 未知或未来扩展效果类型（保留 `rawEffectType` 供前向兼容与诊断） |
| `AddShieldPercent` | `5` | 施加百分比护盾 | 按目标最大生命值比例施加护盾（复用 `CombatEffectExecutor.AddShieldByMaxHpPercent`，支持 `0.25` 或 `25`） |
| `HealPercent` | `6` | 百分比生命回复 | 按目标最大生命值比例回复生命（复用 `CombatEffectExecutor.HealUnitByMaxHpPercent`，支持 `0.15` 或 `15`） |
| `DealDamagePercent` | `7` | 百分比直接伤害 | 按目标最大生命值比例造成直接伤害（复用 `CombatEffectExecutor.DealDirectDamageByMaxHpPercent`，`extraParams["bypassShield"]="true"` 可无视护盾） |

> 解析策略（`RelicEffectTypeHelper.ParseOrCustom`）：大小写不敏感匹配标准枚举名（拒绝纯数字字符串误匹配）；空值映射为 `None` 并输出可读 warning；未知值映射为 `Custom`、保留原始字符串并输出可读 warning，不抛异常。

[[#目录|↑ 返回目录]]

---

## 8. 防御性扩展说明（降级告警 vs 严格报错）

为支持「先配新数据、后补运行时逻辑」的迭代节奏，`RoomDatabaseJsonLoader` 将校验拆分为**非阻断防御性告警（warning）**与**阻断性结构错误（`RoomDataValidationException`）**两层：

### 8.1 会降级告警、不崩溃的场景（通过 *WithDiagnostics(..., out warnings) 收集）

| 场景 | 解析行为 | 诊断告警 |
| --- | --- | --- |
| 未知战斗规则 `trigger` | 映射为 `CombatTriggerTiming.Custom`，原值保存在 `RawTrigger` | 输出包含文件名、字段路径与原值的可读 warning |
| 未知战斗规则 `effectKind` | 映射为 `RoomRuleEffectKind.Custom`，原值保存在 `RawEffectKind` | 输出包含文件名、字段路径与原值的可读 warning |
| 未知战斗规则 `element` | 回落为 `ElementType.None` | 输出可读 warning |
| 战斗规则 `keywords` 中出现未注册新词条 | 原样保留在 `Keywords` 列表中，不抛异常 | 输出可读 warning 提示该词条尚未注册于 `KeywordCatalog` |
| 战斗规则 `extraParams` 中的扩展键，或规则对象上的未知顶层扩展字段 | 自动序列化为字符串并存入 `ExtraParams` 字典，不抛异常 | 输出可读 warning 提示保留了扩展键值 |
| 历史触发器别名（如 `OnRoundStart`、`OnDamaged`） | 自动映射为标准枚举（`OnFullRoundStart`、`OnAfterDamaged`） | 静默兼容，不产生告警 |

[[#目录|↑ 返回目录]]

### 8.2 仍会严格报错（抛 RoomDataValidationException）的结构性错误

- JSON 语法非法、空文本或顶层非 JSON 对象。
- 缺少必填字段：`roomId`、`displayName`、`nodeType`，或战斗规则缺少 `ruleId` / `displayName`。
- 唯一性冲突：重复 `roomId`、战斗房内重复 `slotIndex` 或重复 `ruleId`、事件内重复 `choiceId`、对话树内重复 `nodeId` 或同节点重复 `choiceId`。
- 数值范围越界：`slotIndex` 不在 `[0..8]`、`layerMin < 1`、`layerMin > layerMax`、`weight < 0`、`relicChance` 不在 `[0.0, 1.0]`、`currencyMax < currencyMin`。
- 载荷缺失：`Battle/Elite/Boss` 缺少 `combat` 或 `enemySlots` 为空；`Event` 既无 `dialogueTree` 又缺少 `bodyText`/`choices`；`Reward` 缺少 `reward`；`Shop` 缺少 `shop` 或 `offers` 为空；`Rest` 缺少 `rest` 或 `options` 为空；`RedirectToRoom` 缺少 `targetId`。
- 对话树图结构非法：`startNodeId` 不存在、任意非空 `nextNodeId` 断链（指向不存在节点）、存在无出口纯环路（任意节点无法抵达终点）。

[[#目录|↑ 返回目录]]

---

## 9. 永久 Buff（Buffs）与遗物（Relics）JSON 字段表

> 说明：所有纯 C# JSON 加载器均统一复用 `StarGrid.Core.Serialization.SimpleJsonReader`，并按领域包装为 `BuffDataValidationException` / `RelicDataValidationException`。运行时分别由 `UnityJsonBuffCatalogProvider` 与 `UnityJsonRelicCatalogProvider` 自动从 `Resources/Data/Buffs` 与 `Resources/Data/Relics` 加载并注入默认池/默认目录；若加载失败则输出 Warning 并自动回退内置默认数据。

### 9.1 Buff 顶层字段表（BuffDefinition）

对应 C# 类型：`StarGrid.Core.Buff.BuffDefinition`（`Assets/Scripts/Core/Buff/BuffSystem.cs`），目录：`Assets/Resources/Data/Buffs/<buffId>.json`。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `schemaVersion` | `int` | 否 | `1` | `>= 1`（高于当前支持版本时产出 warning） | Buff JSON Schema 版本号 |
| `buffId` | `string` | **是** | 无 | 非空、非纯空白，池内唯一，严禁 `U+25B6` | Buff 唯一标识（与文件名一致） |
| `displayName` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | Buff 中文显示名 |
| `effectType` | `string` (`BuffEffectType`) | **是** | 无 | 合法 `BuffEffectType` 枚举名（见 7.11） | Buff 结算效果类型 |
| `value` | `double` | **是** | 无 | 有限数值（不可为 `NaN` / `Infinity`） | 效果数值参数（固定值或小数比例） |
| `description` | `string` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | Buff 展示文案（支持嵌入 `【词条-数值】`） |
| `category` | `string` (`BuffCategory`) | 否 | 按 `effectType` 推断 | 合法 `BuffCategory` 枚举名（见 7.10） | Buff 流派分类 |
| `scopeText` | `string` | 否 | 按 `effectType` 推断 | 字符串或 `null`，严禁 `U+25B6` | 生效范围短标签（如 `全队`、`前排 1/2/3`） |
| `maxStacks` | `int` | 否 | `1` | `>= 1` | 最大可叠加层数上限 |
| `triggerTag` | `string` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 战斗内触发时的可读短标签 |
| `parameterCap` | `int` | 否 | `0` | `>= 0` | 局内动态叠层类效果的单场层数上限（如战意 `4`） |
| `rarity` | `string` / `int` (`RarityTier`) | 否 | `OneStar` | 合法 `RarityTier`（`OneStar`(1) / `TwoStar`(2) / `ThreeStar`(3)） | Buff 星级分级 |

[[#目录|↑ 返回目录]]

### 9.2 遗物顶层字段表（RelicDefinition）

对应 C# 类型：`StarGrid.Core.Relic.RelicDefinition`（`Assets/Scripts/Core/Relic/RelicDefinition.cs`），加载器：`RelicDatabaseJsonLoader`（`CurrentSchemaVersion = 2`，向下兼容 `schemaVersion: 1`），目录：`Assets/Resources/Data/Relics/<relicId>.json`（当前磁盘共 **25 份**：12 件 1 星 + 9 件 2 星 + 4 件 3 星特殊机制）。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `schemaVersion` | `int` | 否 | `2` | `>= 1`（向下兼容 `1`；高于 `2` 时产出 warning） | 遗物 JSON Schema 版本号（v2 新增 `triggerEffects[]` 与 T50 星级/叙事可选字段，向下兼容旧文件） |
| `relicId` | `string` | **是** | 无 | 非空、非纯空白，目录内唯一，严禁 `U+25B6` | 遗物唯一标识（与文件名一致） |
| `displayName` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | 遗物中文显示名 |
| `star` | `int?` | 否 | 由 `rarity` 推导（缺省 `2`） | 整数 `1` / `2` / `3`；与 `rarity` 同时存在且不一致时抛 `RelicDataValidationException` | 遗物星级整型镜像（`1`=1星、`2`=2星、`3`=3星特殊机制），与 `Rarity` 互为语义镜像 |
| `rarity` | `string` / `int` (`RarityTier`) | 否 | 由 `star` 推导（缺省 `TwoStar`） | 合法 `RarityTier`（`OneStar`(1) / `TwoStar`(2) / `ThreeStar`(3)）；与 `star` 冲突时报错 | 遗物星级分级 |
| `description` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | 遗物效果精确描述（支持 `【词条-数值】`） |
| `effectTag` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | 遗物核心效果标签 |
| `loreText` | `string?` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 碎片化叙事背景文本（冷峻深空科幻口径，用于详情卡/商店悬停展示） |
| `loreTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 世界观主题锚点标签（如 `LORE_BEACON_ECHO`、`LORE_OBSERVATORY_FINALE`） |
| `faction` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 遗物所属或遗留阵营（对齐五大阵营标识） |
| `originTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 遗物来源谱系标签（如 `ORIGIN_AEGIS_FOUNDRY`、`ORIGIN_OBSERVATORY_CORE`） |
| `eventThreadId` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 关联的跨房间主叙事线程 ID（`THREAD_BROKEN_SPINDLE` / `THREAD_DRIFTING_WIND` / `THREAD_GOLDEN_BASTION` / `THREAD_FROST_MIRROR`） |
| `specialMechanismTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6`；3 星遗物推荐填写 | 3 星遗物专属特殊机制短标（如 `【时间赊欠】`、`【异常增殖】`、`【逆时校盾】`） |
| `passiveStatBonus` | `object` (`StatBonus`) | 否 | 全零 `StatBonus` | 见 9.3 | 遗物附带的常驻基础属性加成 |
| `triggerEffects` | `RelicEffectEntry[]` | 否 | `[]` | 可选数组（v1 可省略）；`effectId` 遗物内唯一；见 9.4 | 遗物附带的战斗触发效果列表（Schema v2 新增） |

**当前磁盘 25 份遗物星级分层与掉落/商店规则（T50/T51 正式基准）：**
- **1 星（12 件，常规构筑底盘/过渡件）**：
  - 既有 4 件：`relic_star_compass`（星轨罗盘）、`relic_aegis_prism`（棱光护符）、`relic_vanguard_emblem`（先锋徽记）、`relic_pulse_capacitor`（脉冲电容）；
  - T51 新增 8 件（纯常驻属性）：`relic_alloy_plate`（星舰蒙皮片）、`relic_baffle_sheet`（阻尼衬板）、`relic_bearing_ring`（低阻轴承环）、`relic_brass_pinion`（校准小齿轮）、`relic_bulkhead_brace`（舱壁支撑栓）、`relic_capacitor_fuse`（备燃保险丝）、`relic_coolant_cell`（微型冷却管）、`relic_focus_shard`（碎光准星）。
- **2 星（9 件，进阶乘区/节奏件）**：
  - 既有 4 件：`relic_solar_core`（耀星核心）、`relic_bastion_heart`（铁穹之心）、`relic_shatter_lens`（裂星目镜）、`relic_astral_siphon`（星穹虹吸器）；
  - T51 新增 5 件：`relic_astrolabe_shard`（星盘·碎片）、`relic_drift_chronometer`（慢行时计）、`relic_ether_vial`（冷凝以太瓶）、`relic_merchant_seal`（渡星暗印）、`relic_spark_ember`（余温燃料棒）。
- **3 星（4 件，规则改写特殊机制件）**：
  - 既有 3 件：`relic_void_pendulum`（虚无摆锤 · `【时间赊欠】`）、`relic_cancerous_corona`（畸变日冕 · `【异常增殖】`）、`relic_echo_blackbox`（分意识黑匣 · `【逆时校盾】`）；
  - T51 新增 1 件：`relic_astrolabe_core`（星盘 · `【基准同频】`）。
- **掉落权重（`RewardPoolResolver`）**：`Battle` 保底 `80/20/0`、`Elite` / `Reward` `45/55/0`（常规与保底池严格隔离 3 星）、`Boss` `0/35/65`（必得遗物，3★ 抽空平滑降级 `2★ -> 1★`）。
- **商店定价与常规刷新池（`ShopRoomController`）**：基础参考价 `1★=75 / 2★=115 / 3★=190`；常规刷新池按层数分档（1~4 层 `70/30`，5 层起 `40/60`）并彻底隔离 3 星。

[[#目录|↑ 返回目录]]

### 9.3 passiveStatBonus 字段表（StatBonus）

对应 C# 类型：`StarGrid.Core.Buff.StatBonus`（`Assets/Scripts/Core/Buff/BuffSystem.cs`）。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `attackFlat` | `int` | 否 | `0` | 32 位整型 | 攻击力固定值加成 |
| `defenseFlat` | `int` | 否 | `0` | 32 位整型 | 防御力固定值加成 |
| `speedPercent` | `double` | 否 | `0.0` | 有限数值 | 速度百分比加成（小数，如 `0.15` 表示 +15%） |
| `maxHpPercent` | `double` | 否 | `0.0` | 有限数值 | 最大生命百分比加成 |
| `attackPercent` | `double` | 否 | `0.0` | 有限数值 | 攻击力百分比加成 |
| `maxHpFlat` | `int` | 否 | `0` | 32 位整型 | 最大生命固定值加成 |
| `speedFlat` | `int` | 否 | `0` | 32 位整型 | 速度固定值加成 |
| `damageReductionFlat` | `int` | 否 | `0` | 32 位整型 | 固定减伤加成 |
| `armorPierceFlat` | `int` | 否 | `0` | 32 位整型 | 固定破防加成 |

[[#目录|↑ 返回目录]]

### 9.4 triggerEffects[] 字段表（RelicEffectEntry）

对应 C# 类型：`StarGrid.Core.Relic.RelicEffectEntry`（`Assets/Scripts/Core/Relic/RelicEffectEntry.cs`）。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 / 防御策略 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `effectId` | `string` | **是** | 无 | 严格校验：非空、非纯空白、所属遗物内唯一，严禁 `U+25B6` | 效果条目在所属遗物内的唯一标识 |
| `isEnabled` | `bool` | 否 | `true` | 布尔值 | 是否启用该条效果 |
| `trigger` | `string` (`CombatTriggerTiming`) | 否 | `None` | 防御性解析（`CombatTriggerTimingHelper.ParseOrCustom`）：兼容旧别名；空值映射为 `None`、未知值映射为 `Custom` 并保留 `rawTrigger` + 产出 warning | 战斗触发时机（见 7.1） |
| `targetScope` | `string` (`CombatTargetSelector`) | 否 | `None` | 防御性解析（`CombatTargetSelectorHelper.ParseOrCustom`）：兼容常见别名；空值映射为 `None`、未知值映射为 `Custom` 并保留 `rawTargetScope` + 产出 warning | 空间目标选择器（见 7.15） |
| `effectType` | `string` (`RelicEffectType`) | 否 | `None` | 防御性解析（`RelicEffectTypeHelper.ParseOrCustom`）：空值映射为 `None`、未知值映射为 `Custom` 并保留 `rawEffectType` + 产出 warning | 遗物触发效果类型（见 7.16） |
| `keywordToken` | `string` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 词条令牌（如 `【暴击提升-15】` 或 `暴击提升-15`，可选） |
| `value` | `double?` | 否 | `null` | 若存在须为有限数值（不可为 `NaN` / `Infinity`） | 数值参数（可选，缺省时可由 `keywordToken` 中解析） |
| `duration` | `int?` | 否 | `null` | 若存在须为非负整数（`>= 0`） | 持续回合/次数参数（可选） |
| `roundMin` | `int?` | 否 | `null` | `>= 1` 且 `<= roundMax`；可写于条目顶层或 `extraParams["roundMin"]` | 限定最小生效大回合序号（含） |
| `roundMax` | `int?` | 否 | `null` | `>= 1` 且 `>= roundMin`；可写于条目顶层或 `extraParams["roundMax"]` | 限定最大生效大回合序号（含） |
| `roundEquals` | `int?` | 否 | `null` | `>= 1`；可写于条目顶层或 `extraParams["roundEquals"]` | 限定仅在精确大回合序号生效 |
| `maxTriggersPerRound` | `int?` | 否 | `null` | `>= 0`；可写于条目顶层或 `extraParams["maxTriggersPerRound"]` | 单大回合最大触发次数上限（跨回合自动重置） |
| `maxTriggersPerBattle` | `int?` | 否 | `null` | `>= 0`；可写于条目顶层或 `extraParams["maxTriggersPerBattle"]` | 单场战斗最大触发次数上限 |
| `triggerSideFilter` | `string?` | 否 | `""` | 可写于条目顶层或 `extraParams["triggerSideFilter"]`，严禁 `U+25B6` | 触发主体阵营过滤（支持 `Any` / `PlayerOnly` / `EnemyOnly` / `PlayerAttacker` / `EnemyAttacker` / `PlayerTarget` / `EnemyTarget`） |
| `extraParams` | `object` (`Dictionary<string, string>`) | 否 | `{}` | 值统一字符串化并严禁 `U+25B6`；条目上的未知顶层扩展字段将产出 warning 并忽略以保持前向兼容 | 扩展键值参数只读字典（除上述过滤键外，支持 `bypassShield: "true"` 供 `DealDamagePercent` 无视护盾） |

[[#目录|↑ 返回目录]]

---

## 10. 词条目录（Keywords）JSON 字段表

> 说明：`KeywordDatabaseJsonLoader` 统一复用 `StarGrid.Core.Serialization.SimpleJsonReader`，解析失败时抛出 `KeywordDataValidationException`（附带来源文件名与字段路径）。运行时由 `UnityJsonKeywordCatalogProvider` 自动从 `Resources/Data/Keywords` 加载全部词条 JSON 并注入 `KeywordCatalog.SetDefault(...)`；若加载失败则输出 Warning 并回退内置默认词条目录。

### 10.1 词条顶层字段表（KeywordDefinition）

对应 C# 类型：`StarGrid.Core.Keywords.KeywordDefinition`（`Assets/Scripts/Core/Keywords/KeywordDefinition.cs`），目录：`Assets/Resources/Data/Keywords/<id>.json`。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `schemaVersion` | `int` | 否 | `1` | `>= 1`（高于当前支持版本时产出 warning） | 词条 JSON Schema 版本号 |
| `id` | `string` | **是** | 无 | 非空、非纯空白，目录内全局唯一，严禁 `U+25B6` | 词条全局唯一标识（与文件名一致，如 `kw_dmg_up`） |
| `displayName` | `string` | **是** | 无 | 非空、非纯空白，目录内全局唯一，严禁 `U+25B6` | 词条中文精确显示名（如 `伤害提升`、`护盾`） |
| `category` | `string` (`KeywordCategory`) | **是** | 无 | 合法 `KeywordCategory` 枚举名（见 7.13） | 词条所属五大分类 |
| `shortDescription` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | 词条精确规则说明（可内嵌 `【效果名】` 二级引用） |
| `isStackable` | `bool` | 否 | `false` | 布尔值 | 是否支持叠层 |
| `relatedKeywordIds` | `string[]` | 否 | `[]` | 可选非空字符串数组，元素严禁 `U+25B6` | 显式关联的二级词条 ID 列表 |
| `valueDescriptionTemplate` | `string` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 带 `{0}` 占位符的数值动态渲染模板 |
| `isCharacterExclusive` | `bool` | 否 | `false` | 布尔值 | 是否为角色或职业专有效果 |

[[#目录|↑ 返回目录]]

---

## 11. Boss 阶段配置档（BossPhases）JSON 字段表

> 说明：`BossPhaseDatabaseJsonLoader` 统一复用 `StarGrid.Core.Serialization.SimpleJsonReader`，解析失败时抛出 `BossPhaseDataValidationException`（附带来源文件名与字段路径）。运行时由 `UnityJsonBossPhaseCatalogProvider` 自动从 `Resources/Data/BossPhases` 加载全部配置档并注入 `BossPhaseProfileCatalog.SetDefault(...)`；若加载失败则输出 Warning 并回退内置默认档（含 `BOSS_PROFILE_NINE_GEAR_OVERMIND`）。

### 11.1 Boss 阶段配置档顶层字段表（BossPhaseProfileDefinition）

对应 C# 类型：`StarGrid.Core.Stage.BossPhaseProfileDefinition`（`Assets/Scripts/Core/Stage/BossPhaseProfileCatalog.cs`），目录：`Assets/Resources/Data/BossPhases/<profileId>.json`。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `schemaVersion` | `int` | 否 | `1` | `>= 1`（高于当前支持版本时产出 warning） | Boss 配置档 JSON Schema 版本号 |
| `profileId` | `string` | **是** | 无 | 非空、非纯空白，目录内全局唯一，严禁 `U+25B6` | 配置档唯一标识（与战斗房 `combat.bossPhaseProfileId` 对应） |
| `displayName` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | 配置档中文显示名称 |
| `description` | `string` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 配置档阶段机制说明文案 |
| `phaseConfig` | `object` (`BossPhaseConfigDto`) | **是** | 无 | 见 11.2 | Boss 三阶段阈值与过载参数对象 |

[[#目录|↑ 返回目录]]

### 11.2 phaseConfig 字段表（BossPhaseConfigDto）

对应 C# 类型：`StarGrid.Core.Config.BossPhaseConfigDto`（`Assets/Scripts/Core/Config/ConfigDataDto.cs`），可直接传入 `BossPhaseController`。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `bossUnitId` | `string` | 否 | 同 `profileId` | 非空字符串或 `null`，严禁 `U+25B6` | 关联 Boss 单位标识（如 `BOSS_九重齿轮主脑`） |
| `phase1MinHpRatio` | `double` | **是** | 无 | 有限数值，满足 `0 < phase2MinHpRatio < phase1MinHpRatio < 1` | P1 下限血量比例（默认 `0.66`） |
| `phase2MinHpRatio` | `double` | **是** | 无 | 有限数值，满足 `0 < phase2MinHpRatio < phase1MinHpRatio < 1` | P2 下限血量比例（默认 `0.33`） |
| `phase2DodgeOnEvenRounds` | `bool` | 否 | `true` | 布尔值 | P2 是否在正偶数回合激活相位偏移闪避 |
| `overloadStacksPerRound` | `int` | 否 | `1` | 整型 `>= 0`（`BossPhaseConfigDto` 契约要求 `>= 1`） | P3 每回合叠加的过载层数 |
| `overloadDamageRatioPerStack` | `double` | 否 | `0.05` | 有限数值 `>= 0`（`BossPhaseConfigDto` 契约要求 `(0, 1]`） | P3 每层过载按目标最大生命计算的伤害比例 |

[[#目录|↑ 返回目录]]

---

## 12. 地图配置（Maps）JSON 字段表

> 说明：`MapConfigDatabaseJsonLoader` 统一复用 `StarGrid.Core.Serialization.SimpleJsonReader`，解析失败时抛出 `MapDataValidationException`（附带来源文件名与字段路径）。运行时由 `UnityJsonMapConfigProvider` 自动从 `Resources/Data/Maps` 加载全部地图配置并注入 `MapConfigCatalog.SetDefault(...)`；若加载失败则输出 Warning 并回退内置默认目录（含 12 层 `MAP_DEFAULT_ACT1`）。`MapConfig.Default` 仍保持 6 层常量不变以确保旧单测零回归。

### 12.1 地图配置顶层字段表（MapConfigDefinition）

对应 C# 类型：`StarGrid.Core.Map.MapConfigDefinition` / `MapConfig`（`Assets/Scripts/Core/Map/MapConfigDatabaseJsonLoader.cs`），目录：`Assets/Resources/Data/Maps/<mapId>.json`。

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `schemaVersion` | `int` | 否 | `1` | `>= 1`（高于当前支持版本时产出 warning） | 地图配置 JSON Schema 版本号 |
| `mapId` | `string` | **是** | 无 | 非空、非纯空白，目录内全局唯一，严禁 `U+25B6` | 地图配置全局唯一标识（如 `MAP_DEFAULT_ACT1`） |
| `displayName` | `string` | **是** | 无 | 非空、非纯空白，严禁 `U+25B6` | 地图中文显示名称 |
| `description` | `string` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 地图规则与幕次说明文案 |
| `layerCount` | `int` | **是** | 无 | 闭区间 `[2..30]`（大地图推荐 `11..13`） | 分层 DAG 地图总层数（含首层与终层 Boss） |
| `minNodesPerLayer` | `int` | 否 | `2` | `>= 1` 且 `<= maxNodesPerLayer` | 中间每层最少节点数 |
| `maxNodesPerLayer` | `int` | 否 | `4` | `>= minNodesPerLayer` | 中间每层最多节点数 |
| `seed` | `int` | 否 | `20260401` | 32 位整型 | 默认确定性生成种子（开局可由 `WithSeed` 覆写） |
| `battleWeight` | `int` | 否 | `45` | `>= 0`（六项节点权重之和必须 `> 0`） | 普通战斗节点抽取权重 |
| `eliteWeight` | `int` | 否 | `15` | `>= 0` | 精英战斗节点抽取权重 |
| `eventWeight` | `int` | 否 | `20` | `>= 0` | 随机事件节点抽取权重 |
| `restWeight` | `int` | 否 | `10` | `>= 0` | 休整节点抽取权重 |
| `shopWeight` | `int` | 否 | `10` | `>= 0` | 商店节点抽取权重 |
| `rewardWeight` | `int` | 否 | `15` | `>= 0` | 奖励节点抽取权重 |
| `forceFirstLayerBattle` | `bool` | 否 | `true` | 布尔值 | 首层（Layer 0）是否固定全部为 Battle |
| `guaranteeRestBeforeBoss` | `bool` | 否 | `true` | 布尔值 | 倒数第二层（`layerCount - 2`）是否保底全部为 Rest |
| `forbidConsecutiveElite` | `bool` | 否 | `true` | 布尔值 | 是否禁止相邻两层连边出现连续 Elite |
| `forbidConsecutiveShop` | `bool` | 否 | `true` | 布尔值 | 是否禁止相邻两层连边出现连续 Shop |
| `guaranteeEventAndRewardOnEveryPath` | `bool` | 否 | `true` | 布尔值 | 是否保证每条起点到 Boss 路径至少经过 1 个 Event 与 1 个 Reward |

[[#目录|↑ 返回目录]]
