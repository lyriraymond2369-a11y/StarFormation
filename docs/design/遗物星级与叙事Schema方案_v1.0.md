# 遗物星级与碎片化叙事 Schema 扩展方案（v1.0）

> 文档定位：T50 前置只读核对与架构设计方案（本轮不修改 C# 生产代码、场景或现有 JSON）。  
> 适用范围：`StarGrid.Core`（`noEngineReferences: true`）遗物数据层、奖励解析器（`RewardPoolResolver`）、商店控制器（`ShopRoomController`）及 `Assets/Resources/Data/Relics/` JSON 资产。  
> 关联基准：T43（遗物 Schema v2 与 `RelicEffectDispatcher`）、T48（世界观阵营与 4 条 `THREAD_*` 主叙事线程）、T49（`NarrativeConditionEvaluator` 与 Event/Reward/Shop 房间重构）。  
> 硬约束：全文严禁出现 `U+25B6` 字符；所有扩展保持对 `schemaVersion: 1 / 2` 向后兼容。

---

## 1. 现状核对结论

### 1.1 `Assets/Resources/Data/Relics/` 现有 8 份 JSON 盘点

| `relicId` | 中文名 | 当前 `schemaVersion` | 当前 `rarity` | 常驻属性（`passiveStatBonus`） | 现有 `triggerEffects[]` |
| --- | --- | --- | --- | --- | --- |
| `relic_star_compass` | 星轨罗盘 | `1` | `TwoStar` | `attackFlat: 4`, `speedFlat: 2` | 无 |
| `relic_aegis_prism` | 棱光护符 | `1` | `TwoStar` | `defenseFlat: 4`, `maxHpFlat: 15` | 无 |
| `relic_vanguard_emblem` | 先锋徽记 | `2` | `TwoStar` | `maxHpFlat: 20` | 1 条：`OnBattleStart` -> `AllAliveAllies` -> `ApplyKeywordStatus`（`【格挡强化-10】`） |
| `relic_pulse_capacitor` | 脉冲电容 | `2` | `TwoStar` | `speedFlat: 3` | 1 条：`OnBattleStart` -> `AllAliveAllies` -> `ApplyKeywordStatus`（`【破击提升-10】`） |
| `relic_solar_core` | 耀星核心 | `2` | `ThreeStar` | `attackFlat: 6` | 1 条：`OnBattleStart` -> `AllAliveAllies` -> `ApplyKeywordStatus`（`【伤害提升-12】`） |
| `relic_bastion_heart` | 铁穹之心 | `2` | `ThreeStar` | `defenseFlat: 5` | 1 条：`OnBattleStart` -> `AllAliveAllies` -> `ApplyKeywordStatus`（`【受伤降低-12】`） |
| `relic_shatter_lens` | 裂星目镜 | `2` | `ThreeStar` | `attackFlat: 3` | 2 条：`OnBattleStart` -> `AllAliveAllies` -> `【暴击提升-15】` + `【暴伤提升-20】` |
| `relic_astral_siphon` | 星穹虹吸器 | `2` | `ThreeStar` | `maxHpFlat: 25` | 1 条：`OnBattleStart` -> `AllAliveAllies` -> `ModifyPoints`（`【点数获取-1】`, `value: 1`） |

**核心核对发现**：
1. 现有 8 份遗物均为“纯常驻属性”或“开战全队施加常规数值/点数词条”，**尚未包含真正改变战斗规则的特殊机制**；其中原标记为 `ThreeStar` 的 4 件本质上是 2 星进阶构筑件。
2. 8 份 JSON 均**缺少碎片化叙事字段**（无背景文案、无阵营/谱系标签、无 `eventThreadId` 绑定）。
3. `RelicDatabaseJsonLoader` 使用 `KnownRelicKeys` 白名单检测未知顶层键：若直接向 JSON 写入新字段而不更新 `KnownRelicKeys`，虽然不会抛异常，但会产生非阻断 `warning`，进而导致 `T43RelicTriggerEffectsTests` 的 0-warning 断言失败。因此 T50 必须先更新 `RelicDefinition` 与 `RelicDatabaseJsonLoader`。

### 1.2 核心代码与文档现状核对

- **`RelicDefinition` / `RelicEffectEntry` / `RelicCatalog`**：
  - `RelicDefinition` 已具备 `RarityTier Rarity`（`OneStar = 1`, `TwoStar = 2`, `ThreeStar = 3`，默认 `TwoStar`）与 `IReadOnlyList<RelicEffectEntry> TriggerEffects`，但缺少 `Star` 整型直出属性与碎片化叙事属性。
  - `RelicDatabaseJsonLoader.OptionalRarity` 已支持 `rarity` 读取枚举名或 `1/2/3` 整数，但尚不识别独立字段 `star`。
- **`RelicEffectDispatcher` / `CombatEffectHookBus` / `CombatEffectExecutor`**：
  - `RelicEffectDispatcher` 已完整对接 `CombatEffectHookBus` 与 `CombatTargetSelectorResolver`（玩家阵营视角解析），当前支持 `ApplyKeywordStatus`、`AddShield`、`ModifyPoints` 3 类基础效果；对未知/未实现触发器、目标或效果类型会优雅跳过并记录诊断日志。
  - `CombatEffectExecutor` 已实现 25 个常用词条的运行态结算（含 `暴击提升`、`暴伤提升`、`破击提升`、`伤害提升`、`受伤降低`、`受伤提升`、`格挡强化`、`格挡之力`、`暴击蓄力`、`破击蓄力`、`战役激增`、`生命提升`、`生命补给`、`生命恢复`、`护盾`、`灵盾`、`点数获取`、`点数降低`、`点数储备`、`连携`、`连携储备`、`枷锁抵抗`、`回合获取`、`隐身`、`死亡复生`），以及 `AddShieldByMaxHpPercent`、`HealUnitByMaxHpPercent`、`DealDirectDamage`、`DealDirectDamageByMaxHpPercent` 等原语，**可直接被 3 星遗物复用**。
- **`RewardPoolResolver.cs`**：
  - 当前默认 `RelicRarityWeights` 中，`1星` 权重全为 `0`，且 `Elite` / `Reward` 允许 `30%` 概率抽到 `3星` 遗物，与“3 星限定 Boss / 高代价事件、不进常规奖励随机池”的规则冲突，T50 需同步收口。
- **`ShopRoomController.cs`**：
  - 当前仅基于静态 `ShopRoomPayload.Offers` 列表管理库存与递增刷新成本（`25 -> 40 -> 55`），尚未接入“按遗物星级定价基准”与“刷新时按星级分层抽取（仅限 1~2 星常规池、隔离 3 星）”。
- **`docs/design/模块化数据JSON字段与枚举字典_v1.0.md`**：
  - 第 9.2 节已记录遗物 Schema v2 与 `triggerEffects[]`，但尚未包含 `star`、碎片化叙事字段及 1~2 星 / 3 星定位分层约定。

---

## 2. 遗物 Schema 扩展方案（保持 `schemaVersion: 2` 平滑兼容）

### 2.1 新增可选顶层字段定义

全部新增字段均为**可选字段**，沿用 `schemaVersion: 2`（不强制升级版本号，确保 v1 与旧 v2 JSON 零改动即可 0-error / 0-warning 通过）：

| 字段名 | 类型 | 必填 | 默认值 | 校验规则 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `star` | `int?` | 否 | 由 `rarity` 推导（默认 `2`） | 若存在须为整数 `1`、`2` 或 `3`；若与 `rarity` 同时存在且数值不一致，抛 `RelicDataValidationException` | 遗物星级数值表示（`1` = 1星，`2` = 2星，`3` = 3星特殊机制）。与 `rarity` 互为语义镜像：读取时若仅提供 `star`，自动同步给 `Rarity = (RarityTier)star`；若仅提供 `rarity`，自动同步给 `Star = (int)rarity` |
| `loreText` | `string?` | 否 | `""` | 字符串或 `null`，严禁 `U+25B6` | 碎片化叙事背景文本（建议 40~110 字，冷峻深空科幻口径，用于遗物详情卡 / 图鉴 / 拾取提示展示） |
| `loreTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 世界观主题锚点（与 T48 房间 `loreTag` 体系对齐，如 `LORE_BEACON_ECHO`、`LORE_GEAR_RUINS_FINALE`） |
| `faction` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 遗物所属或遗留阵营（对齐 T48 五大阵营：`star_compass_accord` / `oblivion_arbiter` / `clockwork_overmind` / `rift_remnants` / `star_track_neutrals`） |
| `originTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 遗物来源谱系标签（对齐 T48 角色/设施谱系，如 `ORIGIN_AEGIS_FOUNDRY`、`ORIGIN_CLOCKWORK_EXILE`、`ORIGIN_OBSERVATORY_CORE`） |
| `eventThreadId` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6` | 关联的跨房间主叙事线程 ID（对齐 T48/T49：`THREAD_BROKEN_SPINDLE` / `THREAD_DRIFTING_WIND` / `THREAD_GOLDEN_BASTION` / `THREAD_FROST_MIRROR`） |
| `specialMechanismTag` | `string?` | 否 | `null` | 字符串或 `null`，严禁 `U+25B6`；建议 `star == 3` 时填写 | 3 星遗物专属特殊机制短标（如 `【时间赊欠】`、`【异常增殖】`、`【逆时校盾】`），供 UI 高亮区分常规词条 |

> **C# 模型映射（`RelicDefinition`）**：
> - 新增只读属性：`int Star => (int)_rarity`、`string LoreText`、`string LoreTag`、`string Faction`、`string OriginTag`、`string EventThreadId`、`string SpecialMechanismTag`。
> - 构造函数全部新增参数均放在末尾并赋默认值（`null`），确保 `new RelicDefinition(...)` 现有调用点 100% 源码兼容。
> - `RelicDatabaseJsonLoader.KnownRelicKeys` 同步注册上述 7 个新键，确保加载生产 JSON 时 `warnings.Count == 0`。

### 2.2 推荐完整遗物 JSON 示例

以下为同时包含 `star`、碎片化叙事字段、`passiveStatBonus` 与 `triggerEffects[]` 的完整推荐示例（以 2 星遗物 `relic_shatter_lens` 为例）：

```json
{
  "schemaVersion": 2,
  "relicId": "relic_shatter_lens",
  "displayName": "裂星目镜",
  "star": 2,
  "rarity": "TwoStar",
  "description": "锁定敌方核心弱点，全队获得【暴击提升-15】与【暴伤提升-20】。",
  "effectTag": "【暴击提升-15】",
  "loreText": "从废弃观测站拆解出的多棱聚焦透镜。透过它观测深空时，恒星不再是光球，而是布满应力裂纹的几何壳体——它能直接指出任何结构最脆弱的那条缝隙。",
  "loreTag": "LORE_STAR_MERCHANT",
  "faction": "star_track_neutrals",
  "originTag": "ORIGIN_CRYO_OBSERVATORY",
  "eventThreadId": "THREAD_FROST_MIRROR",
  "passiveStatBonus": {
    "attackFlat": 3,
    "defenseFlat": 0,
    "speedPercent": 0.0,
    "maxHpPercent": 0.0,
    "attackPercent": 0.0,
    "maxHpFlat": 0,
    "speedFlat": 0,
    "damageReductionFlat": 0,
    "armorPierceFlat": 0
  },
  "triggerEffects": [
    {
      "effectId": "crit_rate_boost",
      "isEnabled": true,
      "trigger": "OnBattleStart",
      "targetScope": "AllAliveAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【暴击提升-15】",
      "value": 15
    },
    {
      "effectId": "crit_damage_boost",
      "isEnabled": true,
      "trigger": "OnBattleStart",
      "targetScope": "AllAliveAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【暴伤提升-20】",
      "value": 20
    }
  ]
}
```

### 2.3 效果分层设计：1~2 星标准化 vs 3 星特殊机制扩展

1. **1~2 星遗物（严格标准化为“触发器 + 68 词条”）**：
   - **1 星遗物**：以小幅常驻基础属性（`passiveStatBonus`）或单条 `OnBattleStart` + 现有基础词条（如 `【格挡强化-10】`、`【破击提升-10】`、`【护盾-X】`）为主，作为稳定可靠的早期过渡与拼图组件。
   - **2 星遗物**：以独立乘区词条（`【伤害提升-X】`、`【受伤降低-X】`、`【暴击提升-X】`、`【暴伤提升-X】`）或大招点数节奏（`【点数获取-1】`）为主，继续完全复用现有 `RelicEffectEntry`（`ApplyKeywordStatus` / `AddShield` / `ModifyPoints`）与 `RelicEffectDispatcher`，无需新增任何特化代码分支。
2. **3 星遗物（定位为“规则改写 / 特殊机制”，禁止纯数值堆砌）**：
   - 优先复用 `CombatEffectHookBus` 现有 15 个标准时机（特别是 `OnFullRoundStart`、`OnElementReaction`、`OnBeforeDeath`、`OnAfterDamaged`、`OnUnitDefeated`）与 `CombatEffectExecutor` 既有原语（`ApplyParsedKeywordStatus`、`AddShieldByMaxHpPercent`、`DealDirectDamageByMaxHpPercent`、`HealUnitByMaxHpPercent`、`ModifyPoints`）。
   - 为支撑 3 星机制的数据驱动落地，建议在 T50/T51 对 `RelicEffectEntry` 与 `RelicEffectDispatcher` 做以下**最小、通用化扩展**（全部可选，旧条目零受影响）：
     - **`RelicEffectEntry` 可选条件与频次约束（可先通过 `extraParams` 承接，或在 T50 晋升为可选字段）**：
       - `roundMin` / `roundMax`（或 `roundEquals`）：限定仅在特定大回合触发（如前 2 回合加速、第 3 回合反噬）。
       - `maxTriggersPerRound` / `maxTriggersPerBattle`：单回合/单场最大触发次数上限（防无限递归与死循环）。
       - `triggerSideFilter`（如 `PlayerOnly` / `EnemyOnly` / `Any`）：在 `OnBeforeDeath` / `OnElementReaction` / `OnAfterDamaged` 时区分敌我主体。
     - **`RelicEffectType` 建议补充 3 个通用原语**（直接对接 `CombatEffectExecutor` 现有方法）：
       - `AddShieldPercent` -> 复用 `CombatEffectExecutor.AddShieldByMaxHpPercent`
       - `HealPercent` -> 复用 `CombatEffectExecutor.HealUnitByMaxHpPercent`
       - `DealDamagePercent` -> 复用 `CombatEffectExecutor.DealDirectDamageByMaxHpPercent`（支持 `extraParams["bypassShield"] = "true"`）
     - **特殊规则扩展钩子（后续按需接入）**：若涉及跨反应元素扩散（如畸变日冕向相邻敌方复制附着），可通过 `RelicEffectType.Custom` + `extraParams["handlerKey"]` 注册轻量策略处理器，保持 `RelicDatabaseJsonLoader` 前向兼容不报错。

---

## 3. 现有 8 份遗物的 1~2 星分级与碎片化叙事挂载表

按新定位，将现有 8 份遗物**全部划定为 1~2 星（4 件 1 星 + 4 件 2 星）**，腾空 3 星池专供特殊机制遗物；每件遗物均与 T48/T49 既有阵营及 4 条 `THREAD_*` 叙事线程一一对齐：

| `relicId` | 中文名 | 调整前 | 调整后（`star` / `rarity`） | 归类理由 | `faction` | `originTag` | `loreTag` | `eventThreadId` | 碎片化叙事（`loreText` 方向） |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `relic_star_compass` | 星轨罗盘 | `TwoStar` | **1 星（`1` / `OneStar`）** | 纯常驻基础属性（攻+4、速+2），无触发器，适合作为 1 星基础导航件 | `star_track_neutrals` | `ORIGIN_STAR_TRACK_SCOUT` | `LORE_BEACON_ECHO` | `THREAD_BROKEN_SPINDLE` | 昔日航道测绘艇上的辅助定向仪。虽无法替代主星盘，却仍能在裂隙噪声里勉强指认出尚未偏移的短跃迁坐标。（与 `ROOM_EVT_星海残响`、`ROOM_EVT_主轴残片黑匣` 形成闭环） |
| `relic_aegis_prism` | 棱光护符 | `TwoStar` | **1 星（`1` / `OneStar`）** | 纯常驻基础属性（防+4、生+15），无触发器，定位 1 星稳健防御件 | `star_compass_accord` | `ORIGIN_AEGIS_FOUNDRY` | `LORE_SUPPLY_CACHE` | `THREAD_GOLDEN_BASTION` | 由旧星枢观测台边缘切割下的折光棱晶片，表面刻有极细的拓扑纹路，能将正面袭来的粒子流偏转成无害的冷光。（呼应 `ROOM_RWD_星尘补给舱` 与星御防线） |
| `relic_vanguard_emblem` | 先锋徽记 | `TwoStar` | **1 星（`1` / `OneStar`）** | 生命+20 + 单条基础词条 `【格挡强化-10】`，属 1 星防线拼图件 | `rift_remnants` | `ORIGIN_RIFT_WRECKAGE` | `LORE_OUTPOST_PERIMETER` | `THREAD_GOLDEN_BASTION` | 失事护航舰舰首剥落的合金铭牌，编号早已被裂隙抹平，唯独边缘仍保持着撞击瞬间的冷硬折角。（呼应前哨与裂隙护航残骸） |
| `relic_pulse_capacitor` | 脉冲电容 | `TwoStar` | **1 星（`1` / `OneStar`）** | 速度+3 + 单条基础词条 `【破击提升-10】`，属 1 星先手破防件 | `star_track_neutrals` | `ORIGIN_STAR_TRACK_SCOUT` | `LORE_RIFT_BLOCKADE` | `THREAD_DRIFTING_WIND` | 旧星轨中继站的高频储能管。它发出单调的蜂鸣，提醒着持有者：在一切停摆的深空里，慢半拍就意味着永久静默。（对接 `星灵_疾风落叶` 与 `ROOM_EVT_残风跃迁航标`） |
| `relic_solar_core` | 耀星核心 | `ThreeStar` | **2 星（`2` / `TwoStar`）** | 攻+6 + 独立乘区 `【伤害提升-12】`，强力输出但非规则改写，划为 2 星 | `clockwork_overmind` | `ORIGIN_SOLAR_FORGE` | `LORE_GEAR_RUINS_FINALE` | `THREAD_BROKEN_SPINDLE` | 原本在恒星钟盘约束下稳定燃烧的微型恒星种子。失去轨道节流后，它开始向四周持续辐射高热与白光，随时可能灼穿承载它的船体。（对接 `BOSS_九重齿轮主脑` 过载共鸣钩子） |
| `relic_bastion_heart` | 铁穹之心 | `ThreeStar` | **2 星（`2` / `TwoStar`）** | 防+5 + 独立乘区 `【受伤降低-12】`，强力承伤但非规则改写，划为 2 星 | `star_compass_accord` | `ORIGIN_AEGIS_FOUNDRY` | `LORE_SUPPLY_CACHE` | `THREAD_GOLDEN_BASTION` | 前代星海为抵御超新星余波而铸造的微型引力炉心，在主轴断裂时被强行从哨站底座剥离。它只记得一个指令：在彻底熄灭前，把几何护壁张开到极限。（对接 `ROOM_EVT_停摆的护盾单元` 与 `星灵_磐岩黄金`） |
| `relic_shatter_lens` | 裂星目镜 | `ThreeStar` | **2 星（`2` / `TwoStar`）** | 攻+3 + 双乘区词条 `【暴击提升-15】`/`【暴伤提升-20】`，属 2 星爆发核心 | `star_track_neutrals` | `ORIGIN_CRYO_OBSERVATORY` | `LORE_STAR_MERCHANT` | `THREAD_FROST_MIRROR` | 从废弃观测站拆解出的多棱聚焦透镜。透过它观测深空时，恒星不再是光球，而是布满应力裂纹的几何壳体——它能直接指出任何结构最脆弱的那条缝隙。（对接 `ROOM_EVT_渡星商加密匣` 与 `星灵_霜星天鹅`） |
| `relic_astral_siphon` | 星穹虹吸器 | `ThreeStar` | **2 星（`2` / `TwoStar`）** | 生命+25 + 开战全队 `【点数获取-1】`，属 2 星大招启动节奏件 | `oblivion_arbiter` | `ORIGIN_CLOCKWORK_EXILE` | `LORE_GEAR_RUINS_FINALE` | `THREAD_BROKEN_SPINDLE` | 旧钟盘用于在星轨节点间回收逸散以太的微型虹吸井。裂隙撕开后，它的过滤网早已失效，如今连时空断层里的残响与余波也会一并抽入核心。（对接 `寂灭_时空` 与主轴断裂主线） |

---

## 4. 3 星“特殊机制”遗物模板草案（3 份）

> 设计铁律：3 星遗物**严禁纯数值堆砌**，必须具备“改写回合规则 / 改写元素反应 / 改写死亡与护盾结算”之一的规则级机制，且伴随明确的战术博弈或代价；掉落严格限定 **关底 Boss 战利品** 或 **极高代价特殊事件**。

### 草案 A：`relic_void_pendulum` · 虚无摆锤（改写回合与能量节奏规则）

- **机制核心（`【时间赊欠】`）**：
  - 第 1~2 个大回合开始时（`OnFullRoundStart`），全队获得 `【点数获取-1】` 与 `【伤害提升-18】`（强行提前大招与爆发窗口）；
  - 第 3 个大回合开始时（`OnFullRoundStart`），触发“时间赊欠清算”：全队承受 `12%` 最大生命的无视护盾反噬伤害（`DealDamagePercent` + `bypassShield: true`）并触发 `【点数降低-1】`。
  - **规则意义**：把常规多回合消耗战改写为“2 回合速决赌局”，与高速爆发阵容形成强协同。
- **叙事挂载**：`faction: "oblivion_arbiter"`、`originTag: "ORIGIN_OBSERVATORY_CORE"`、`loreTag: "LORE_OBSERVATORY_FINALE"`、`eventThreadId: "THREAD_BROKEN_SPINDLE"`。
- **复用/扩展接口**：复用 `CombatTriggerTiming.OnFullRoundStart`、`CombatEffectExecutor.ModifyPoints`、`ApplyParsedKeywordStatus`、`DealDirectDamageByMaxHpPercent`；需在 `RelicEffectDispatcher` 支持 `extraParams` 中的 `roundMin` / `roundMax` / `roundEquals` 过滤与 `DealDamagePercent` 效果类型。

```json
{
  "schemaVersion": 2,
  "relicId": "relic_void_pendulum",
  "displayName": "虚无摆锤",
  "star": 3,
  "rarity": "ThreeStar",
  "specialMechanismTag": "【时间赊欠】",
  "description": "【时间赊欠】前 2 个大回合开始时，全队获得【点数获取-1】与【伤害提升-18】；第 3 个大回合开始时，全队承受 12% 最大生命的无视护盾反噬并触发【点数降低-1】。",
  "effectTag": "【时间赊欠】",
  "loreText": "从寂静观测台深处坠落的失准钟摆。它早已不再按星海节拍摆动，而是向着虚无蔓延的方向缓缓倾斜；每次挥动，都会从现实里赊走一毫秒的确定性。",
  "loreTag": "LORE_OBSERVATORY_FINALE",
  "faction": "oblivion_arbiter",
  "originTag": "ORIGIN_OBSERVATORY_CORE",
  "eventThreadId": "THREAD_BROKEN_SPINDLE",
  "triggerEffects": [
    {
      "effectId": "debt_early_points",
      "isEnabled": true,
      "trigger": "OnFullRoundStart",
      "targetScope": "AllAliveAllies",
      "effectType": "ModifyPoints",
      "keywordToken": "【点数获取-1】",
      "value": 1,
      "extraParams": {
        "roundMin": "1",
        "roundMax": "2"
      }
    },
    {
      "effectId": "debt_early_dmg_up",
      "isEnabled": true,
      "trigger": "OnFullRoundStart",
      "targetScope": "AllAliveAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【伤害提升-18】",
      "value": 18,
      "extraParams": {
        "roundMin": "1",
        "roundMax": "2"
      }
    },
    {
      "effectId": "debt_round3_backlash_hp",
      "isEnabled": true,
      "trigger": "OnFullRoundStart",
      "targetScope": "AllAliveAllies",
      "effectType": "DealDamagePercent",
      "value": 0.12,
      "extraParams": {
        "roundEquals": "3",
        "bypassShield": "true"
      }
    },
    {
      "effectId": "debt_round3_backlash_points",
      "isEnabled": true,
      "trigger": "OnFullRoundStart",
      "targetScope": "AllAliveAllies",
      "effectType": "ModifyPoints",
      "keywordToken": "【点数降低-1】",
      "value": -1,
      "extraParams": {
        "roundEquals": "3"
      }
    }
  ]
}
```

### 草案 B：`relic_cancerous_corona` · 畸变日冕（改写元素反应连锁规则）

- **机制核心（`【异常增殖】`）**：
  - 每当战斗中触发任意元素反应后（`OnElementReaction`，每回合限 2 次），对受击者十字相邻的敌方单位（`TargetAdjacent`）追加 `8%` 最大生命溅射直伤，并为我方全队叠加 `【战役激增-6】`；
  - 代价：开战时（`OnBattleStart`）我方全体也会获得 `【受伤提升-10】`（高风险反应连锁引擎）。
  - **规则意义**：把单点元素反应改写为九宫格十字连锁清场与越战越勇循环，鼓励围绕七元反应构筑站位与出手顺序。
- **叙事挂载**：`faction: "rift_remnants"`、`originTag: "ORIGIN_RIFT_HEART"`、`loreTag: "LORE_RIFT_HEART_FINALE"`、`eventThreadId: "THREAD_DRIFTING_WIND"`。
- **复用/扩展接口**：复用 `CombatTriggerTiming.OnElementReaction`、`CombatTargetSelector.TargetAdjacent`、`CombatEffectExecutor.ApplyParsedKeywordStatus`（`战役激增` 已实现）与 `DealDirectDamageByMaxHpPercent`；需在 `RelicEffectDispatcher` 支持 `extraParams["maxTriggersPerRound"]` 频次限流与 `DealDamagePercent`。

```json
{
  "schemaVersion": 2,
  "relicId": "relic_cancerous_corona",
  "displayName": "畸变日冕",
  "star": 3,
  "rarity": "ThreeStar",
  "specialMechanismTag": "【异常增殖】",
  "description": "【异常增殖】每当触发元素反应后（每回合最多 2 次），对受击者十字相邻敌方造成 8% 最大生命伤害，并使全队获得【战役激增-6】；代价是开战时我方全体承受【受伤提升-10】。",
  "effectTag": "【异常增殖】",
  "loreText": "从失控增殖的天体残骸上剥离的结晶冠冕。它在没有恒星引力的地方仍像癌变组织一样缓慢生长，用冰冷的辉光吞噬并复制周围的一切以太波动。",
  "loreTag": "LORE_RIFT_HEART_FINALE",
  "faction": "rift_remnants",
  "originTag": "ORIGIN_RIFT_HEART",
  "eventThreadId": "THREAD_DRIFTING_WIND",
  "triggerEffects": [
    {
      "effectId": "corona_reaction_splash",
      "isEnabled": true,
      "trigger": "OnElementReaction",
      "targetScope": "TargetAdjacent",
      "effectType": "DealDamagePercent",
      "value": 0.08,
      "extraParams": {
        "maxTriggersPerRound": "2",
        "triggerSideFilter": "PlayerAttacker"
      }
    },
    {
      "effectId": "corona_reaction_surge",
      "isEnabled": true,
      "trigger": "OnElementReaction",
      "targetScope": "AllAliveAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【战役激增-6】",
      "value": 6,
      "extraParams": {
        "maxTriggersPerRound": "2",
        "triggerSideFilter": "PlayerAttacker"
      }
    },
    {
      "effectId": "corona_drawback_vuln",
      "isEnabled": true,
      "trigger": "OnBattleStart",
      "targetScope": "AllAliveAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【受伤提升-10】",
      "value": 10
    }
  ]
}
```

### 草案 C：`relic_echo_blackbox` · 分意识黑匣（改写死亡与护盾反打结算规则）

- **机制核心（`【逆时校盾】`）**：
  - 开战时（`OnBattleStart`）为我方前排（`FrontRowAllies`）赋予 `【死亡复生-30】`（首次致命伤免死并回复 30% 最大生命，已由 `CombatEffectExecutor` 支持）；
  - 每场战斗我方首次有单位触发死亡前判定（`OnBeforeDeath`，`maxTriggersPerBattle: 1`）时，立即为全体存活友方展开 `25%` 最大生命值护盾（`AddShieldPercent`）并赋予 `【点数储备】`（已由 `CombatEffectExecutor` 支持）。
  - **规则意义**：把前排承伤濒死转化为“全队群体护盾 + 大招点数储备”的逆转反打窗口，重塑坦克与后排脆皮的生存博弈。
- **叙事挂载**：`faction: "star_compass_accord"`、`originTag: "ORIGIN_AEGIS_FOUNDRY"`、`loreTag: "LORE_STARFIRE_STATION"`、`eventThreadId: "THREAD_GOLDEN_BASTION"`。
- **复用/扩展接口**：复用 `CombatTriggerTiming.OnBeforeDeath`、`CombatTargetSelector.FrontRowAllies`、`CombatEffectExecutor.ApplyParsedKeywordStatus`（`死亡复生`、`点数储备` 均已实现）与 `AddShieldByMaxHpPercent`；需在 `RelicEffectDispatcher` 支持 `maxTriggersPerBattle` 与 `triggerSideFilter: "PlayerOnly"` 及 `AddShieldPercent`。

```json
{
  "schemaVersion": 2,
  "relicId": "relic_echo_blackbox",
  "displayName": "分意识黑匣",
  "star": 3,
  "rarity": "ThreeStar",
  "specialMechanismTag": "【逆时校盾】",
  "description": "【逆时校盾】开战时赋予我方前排【死亡复生-30】；每场战斗我方首次濒临阵亡时，立即为全体存活友方展开 25% 最大生命护盾并赋予【点数储备】。",
  "effectTag": "【逆时校盾】",
  "loreText": "主轴断裂时被一并抛射出的破损备份匣，内部封存着无数个未能醒来、或已化作星尘的执棋人分意识留下的最后一条校准日志。",
  "loreTag": "LORE_STARFIRE_STATION",
  "faction": "star_compass_accord",
  "originTag": "ORIGIN_AEGIS_FOUNDRY",
  "eventThreadId": "THREAD_GOLDEN_BASTION",
  "triggerEffects": [
    {
      "effectId": "blackbox_front_revive",
      "isEnabled": true,
      "trigger": "OnBattleStart",
      "targetScope": "FrontRowAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【死亡复生-30】",
      "value": 30
    },
    {
      "effectId": "blackbox_crisis_shield",
      "isEnabled": true,
      "trigger": "OnBeforeDeath",
      "targetScope": "AllAliveAllies",
      "effectType": "AddShieldPercent",
      "value": 0.25,
      "extraParams": {
        "maxTriggersPerBattle": "1",
        "triggerSideFilter": "PlayerOnly"
      }
    },
    {
      "effectId": "blackbox_crisis_point_reserve",
      "isEnabled": true,
      "trigger": "OnBeforeDeath",
      "targetScope": "AllAliveAllies",
      "effectType": "ApplyKeywordStatus",
      "keywordToken": "【点数储备】",
      "extraParams": {
        "maxTriggersPerBattle": "1",
        "triggerSideFilter": "PlayerOnly"
      }
    }
  ]
}
```

---

## 5. `RewardPoolResolver` 与 `ShopRoomController` 衔接方案

### 5.1 `RewardPoolResolver`（掉落权重、保底与 3 星池隔离）

1. **三档节点 `RelicRarityWeights` 调整方案**：

| 节点档位 | `RelicChoiceCount` | `GuaranteesRelic` | 1 星权重（`OneStar`） | 2 星权重（`TwoStar`） | 3 星权重（`ThreeStar`） | 规则说明 |
| --- | --- | --- | --- | --- | --- | --- |
| `Battle`（常规战斗 / 触发保底时） | `0`（保底触发时临时升格抽 1 件） | `false` | `80` | `20` | `0` | 禁止 3 星进入普通战斗随机/保底池 |
| `Elite` / `Reward`（精英战与奖励房） | `1` | `false`（走 `ResolveRewardsWithAntiRepeatAndPity` 概率与 3 连未出保底） | `45` | `55` | `0` | 严格隔离 3 星；奖励房与精英战仅在 1~2 星池中按权重抽取 |
| `Boss`（关底 Boss） | `1` | `true` | `0` | `35` | `65` | 必得遗物，且高权重产出 3 星特殊机制遗物；若未持有 3 星池为空，自动平滑降级到未持有 2 星 -> 1 星 |

2. **关键边界修复（`ResolveRewardsWithAntiRepeatAndPity`）**：
   - 现有逻辑在 `Battle` 节点触发保底时回退复用 `Elite` 档位；调整后 `Elite` 的 `ThreeStar = 0`，因此**所有常规/奖励/保底路径天然 100% 隔离 3 星遗物**。
   - 若未来需要强制 Boss 首杀必出 3 星（或指定最低星级），可在 `NodeRewardTierProfile` 新增可选只读属性 `RarityTier? GuaranteedMinRelicRarity = null`（默认 `null` 保持构造函数兼容）。

### 5.2 `ShopRoomController`（基础定价表与刷新池分层）

1. **遗物星级基础定价基准（纯 C# 静态常量/方法，可被 JSON `offer.price` 显式覆写）**：

| 遗物星级（`Star` / `RarityTier`） | 商店基础参考价（星尘） | 建议定价区间 | 是否进入常规刷新池 | 说明 |
| --- | --- | --- | --- | --- |
| `1` 星（`OneStar`） | `75` | `65 ~ 85` | **是** | 前中期主力货架，降低构筑启动门槛 |
| `2` 星（`TwoStar`） | `115` | `100 ~ 130` | **是** | 中后期核心货架；特供加密匣（有角色条件）可给 8 折（如 `85~95`） |
| `3` 星（`ThreeStar`） | `190`（仅作特殊事件/暗舱参考） | `180 ~ 220` | **否（严格隔离）** | 禁止进入常规随机刷新池；仅当房间 JSON 显式配置了高门槛 `conditionTags` 或高代价事件才允许出现 |

2. **动态刷新池分层衔接（供 T50 扩展 `ShopRoomController`）**：
   - 保留现有静态 `ShopRoomPayload.Offers` 行为 100% 不变（保障 `T49_06` 等现有单测零破坏）。
   - 新增可选静态辅助方法 `ShopRoomController.RollDynamicRelicOffers(RelicCatalog catalog, IEnumerable<string> ownedRelicIds, int slotCount, int currentLayer, IRandomSource random)`：
     - 严格过滤 `relic.Rarity != RarityTier.ThreeStar`（或 `relic.Star <= 2`），从玩家未持有池中抽取；
     - 按层数分层权重：前 4 层（`currentLayer <= 4`）采用 `1★ 70% / 2★ 30%`，第 5 层起采用 `1★ 40% / 2★ 60%`；
     - 自动调用 `ShopRoomController.GetBaseRelicPrice(relic.Rarity)` 生成默认售价，并将 `relic.LoreText` 透传供 UI 悬停/详情页展示碎片化叙事。

---

## 6. 对 `T43`~`T49`（及既有单测）与 `schemaVersion: 2` 的向后兼容性影响分析

| 检查维度 / 测试文件 | 影响等级 | 具体核对发现与 T50 适配要求 |
| --- | --- | --- |
| **`schemaVersion: 1 / 2` 旧 JSON** | **零破坏（完全兼容）** | 新增 `star`、`loreText`、`loreTag`、`faction`、`originTag`、`eventThreadId`、`specialMechanismTag` 均为可选字段；旧 v1/v2 JSON 缺省这些字段时 0 error、0 warning 正常加载。 |
| **`T43RelicTriggerEffectsTests.cs`** | **需轻微同步（2 点）** | 1) L182：`Assert.AreEqual(0, warnings.Count)`——必须把新增字段全部加入 `RelicDatabaseJsonLoader.KnownRelicKeys`，否则会产生未知键 warning；<br>2) L183：`Assert.AreEqual(8, catalog.Count)`——若 T50 同步落盘 3 件 3 星遗物 JSON（总数变为 11），需将预期总数更新为 `11`（或改为 `Assert.GreaterOrEqual(catalog.Count, 8)`）。其余 v1 兼容、降级告警、`RelicEffectDispatcher` 用例**零影响**。 |
| **`T44` / `T45` / `T46` / `T47` 单测** | **零影响** | `T45CombatModularizationTests` 中直接调用 `new RelicDefinition(...)`，因新增构造参数均置于末尾并带默认 `null`，源码与行为 100% 兼容。 |
| **`T49NarrativeAndRoomsTests.cs`** | **逻辑零破坏，1 处文案同步** | `T49_04 / T49_05 / T49_06` 均按 `relicId` 校验，不强绑定星级枚举；但需同步关注 `ROOM_SHP_渡星商暗舱.json` 中 `OFFER_VIP_ASTRAL_SIPHON` 的描述文案仍写着“三星高阶遗物”，T50 调整 `relic_astral_siphon` 为 2 星时应顺手更新为“二星高阶遗物”。 |
| **`T18RarityDraftRewardsAndRelicsTests.cs`** | **需同步断言（2 点）** | 1) L968：`Assert.That(catalog.Count, Is.InRange(6, 8))`——若默认目录扩充至 11 件（8 件 1~2 星 + 3 件 3 星），需放宽上限；<br>2) L1009：`Assert.AreEqual(0, catalog.GetByRarity(RarityTier.OneStar).Count)`——原 8 件划定为 1~2 星后 `OneStar` 变为 4 件，需更新为 `Assert.Greater(oneStar, 0)`；同时若落地 3 星遗物，`ThreeStar > 0` 仍保持通过。 |
| **`T301JsonReaderAndCatalogPipelineTests.cs`** | **需同步默认目录（2 点）** | 1) L161-166 逐字段校验磁盘 JSON 与 `RelicCatalog.CreateDefault()` 一致性，T50 必须同步更新 `RelicCatalog.CreateDefault()` 与磁盘 JSON；<br>2) L318/L337 断言 `RelicCatalog.Default.Count == 8`，若默认目录扩充为 11 件需同步更新。 |
| **`docs/design/模块化数据JSON字段与枚举字典_v1.0.md`** | **T50 收口同步** | T50 落地后需同步更新第 9.2 节（补充 `star` 与碎片化叙事字段表）、第 7.16 节（若扩展 `RelicEffectType`）及第 1 节磁盘遗物文件实测数。 |

---

## 7. 待用户确认的 T50 落地决策点

1. **现有 8 件遗物重分级**：是否按第 3 节方案执行 **4 件 1 星 + 4 件 2 星**（原 4 件 2 星 -> 1 星，原 4 件 3 星 -> 2 星）？
2. **T50 首批落地的 3 星遗物数量**：是否将第 4 节的 3 份草案（`relic_void_pendulum` 虚无摆锤、`relic_cancerous_corona` 畸变日冕、`relic_echo_blackbox` 分意识黑匣）全部作为 T50 首批 3 星特殊机制遗物落盘并实现运行时触发器，还是先精选其中 2 件？
3. **`RewardPoolResolver` 权重与商店定价**：第 5 节的权重表（`Battle 80/20/0`、`Elite/Reward 45/55/0`、`Boss 0/35/65`）与商店基准价（`1★=75`、`2★=115`、常规刷新池隔离 `3★`）是否符合预期？
