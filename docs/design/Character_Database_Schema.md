# StarFormation 角色数据库 Schema 规范（T25.7 · Schema v2）

> **生效基准**：T25.7（升级至 `schemaVersion: 2`，向后完全兼容 T24.5a `schemaVersion: 1`；对齐 `docs/design/Character_Creation_Template.md` v2.2、T21.1 元素反应、T22 可空战斗属性覆写、T23.2 角色专有词条与结构化战斗效果管线）。
> **目录约定**：单角色 JSON 文件统一存放于 `Assets/Resources/Data/Characters/<unitId>.json`（UTF-8 无 BOM）。
> **核心层约束**：`StarGrid.Core` 保持 `noEngineReferences: true`，所有 DTO、数据库接口与 JSON 解析器均为纯 C# 零外部依赖实现；Unity 运行时由 `StarGrid.UI.UnityJsonCharacterDatabaseProvider` 负责从 `Resources/Data/Characters` 加载并注入 Core。

---

## 1. 核心架构与数据流

```text
Assets/Resources/Data/Characters/<unitId>.json
        │  (Unity 运行时 BeforeSceneLoad)
        ▼
UnityJsonCharacterDatabaseProvider.LoadFromResources("Data/Characters")
        │  TextAsset[] -> (fileName, jsonText)
        ▼
CharacterDatabaseJsonLoader.LoadFromNamedJsonTexts(...)   [StarGrid.Core，零 Engine 引用]
        │  严格字段校验 + null 默认回退
        ▼
CharacterDatabase : ICharacterDatabase                    [不可变内存只读快照]
        │  CharacterDatabase.SetDefault(db)
        ├──► CharacterTemplateCatalog.Default             (筛选 isPlayerRoster == true)
        └──► CharacterProfileCatalog.Default              (全部角色 + playerRosterUnitIds)
```

- **向后兼容**：在未调用 `CharacterDatabase.SetDefault(...)` 的纯 C# / EditMode 环境下，`CharacterTemplateCatalog.Default` 与 `CharacterProfileCatalog.Default` 自动回退至内置默认 18 角色快照，不破坏任何既有公共 API。

---

## 2. 单角色 JSON Schema（`schemaVersion: 2`，向下兼容 `1`）

每个 `<unitId>.json` 文件为一个顶层 JSON 对象，字段定义如下：

| 字段 | 类型 | 必填 | 默认/回退规则 | 约束说明 |
| :--- | :--- | :---: | :--- | :--- |
| `schemaVersion` | `int` | 否 | `2`（`CurrentSchemaVersion`） | 必须 `>= 1`；现有 v1 JSON（`1` 且无 `effects` 字段）可无报错加载 |
| `unitId` | `string` | **是** | — | 非空且全局唯一（建议与文件名 `<unitId>.json` 一致） |
| `displayName` | `string` | **是** | — | 非空且全局唯一（如 `"磐岩·黄金"`） |
| `title` | `string` | **是** | — | 非空定位短语（如 `"鎏金壁垒"`） |
| `teamSide` | `string` | 否 | `"Player"` | 见枚举表 `TeamSide` |
| `isPlayerRoster` | `bool` | 否 | `teamSide == "Player"` | `true` 表示进入我方可用角色池（`GetTemplates()` / `GetByRarity()`） |
| `roleType` | `string` | **是** | — | 见枚举表 `RoleType` |
| `rarity` | `string` \| `int` | 否 | `"OneStar"` | 见枚举表 `RarityTier`（支持字符串或 `1`/`2`/`3`） |
| `element` | `string` | 否 | `"None"` | 见枚举表 `ElementType` |
| `maxHp` | `int` | **是** | — | `>= 0` |
| `attack` | `int` | **是** | — | `>= 0` |
| `defense` | `int` | **是** | — | `>= 0` |
| `speed` | `int` | **是** | — | `>= 0` |
| `basicAttack` | `BasicAttackDto` | **是** | — | 普攻对象（见 2.1） |
| `ultimate` | `UltimateDto` | **是** | — | 大招对象（见 2.2） |
| `passive` | `PassiveLayersDto` | 否 | 空三层（走职业默认） | 三层被动对象（见 2.3） |
| `critRate` | `number \| null` | 否 | `null`（走职业默认） | 非 `null` 时须为有限小数且位于 `[0.0, 1.0]` |
| `critResist` | `number \| null` | 否 | `null`（走职业默认） | 非 `null` 时须为有限小数且位于 `[0.0, 1.0]` |
| `blockRate` | `number \| null` | 否 | `null`（走职业默认） | 非 `null` 时须为有限小数且位于 `[0.0, 1.0]` |
| `pierceRate` | `number \| null` | 否 | `null`（走职业默认） | 非 `null` 时须为有限小数且位于 `[0.0, 1.0]` |
| `maxUltimatePoints` | `int \| null` | 否 | `null`（走职业默认） | 非 `null` 时必须 `>= 1` |
| `customKeywords` | `CustomKeywordDto[]` | 否 | `[]` | 角色专有词条数组（见 2.4；用于文案与双层解释窗，运行时仍走专用代码钩子或后续扩展） |
| `effects` | `CharacterEffectEntryDto[]` | 否 | `[]` | Schema v2 根节点可选结构化效果列表（见 2.5） |

### 2.1 `basicAttack`（`BasicAttackDto`）

| 字段 | 类型 | 必填 | 默认值 | 约束 |
| :--- | :--- | :---: | :--- | :--- |
| `name` | `string` | **是** | — | 非空 |
| `description` | `string` | **是** | — | 非空，可含 `【词条】` 令牌，严禁 `U+25B6` |
| `multiplier` | `number` | 否 | `1.0` | 非负有限数（`1.0` = 100% 攻击力） |

### 2.2 `ultimate`（`UltimateDto`）

| 字段 | 类型 | 必填 | 默认值 | 约束 |
| :--- | :--- | :---: | :--- | :--- |
| `name` | `string` | **是** | — | 非空 |
| `description` | `string` | **是** | — | 非空，可含 `【词条】` 令牌，严禁 `U+25B6` |
| `multiplier` | `number` | 否 | `1.0` | 非负有限数（`1.8` = 180% 攻击力） |
| `effects` | `CharacterEffectEntryDto[]` | 否 | `[]` | Schema v2 大招结构化效果数组（见 2.5）；省略或 `null` 时回退为空列表 |

### 2.3 `passive`（`PassiveLayersDto`）

| 字段 | 类型 | 必填 | 默认/回退规则 |
| :--- | :--- | :---: | :--- |
| `name` | `string \| null` | 否 | `null` 或空白时回退为职业默认被动名（如 `"坦克被动"`） |
| `roleLayer` | `string \| null` | 否 | `null` 或空白时回退为职业默认第一层文案（如 `"拥有【坦克被动】;"`） |
| `persistentLayer` | `string \| null` | 否 | `null` 或空白时回退为空字符串 `""` |
| `triggerLayer` | `string \| null` | 否 | `null` 或空白时回退为空字符串 `""` |
| `effects` | `CharacterEffectEntryDto[]` | 否 | Schema v2 被动结构化效果数组（见 2.5）；省略或 `null` 时回退为空列表 |

### 2.4 `customKeywords`（`CustomKeywordDto[]`）

| 字段 | 类型 | 必填 | 约束 |
| :--- | :--- | :---: | :--- |
| `name` | `string` | **是** | 非空、不含任何括号或 `U+25B6`、同角色内不重名、不得与全局 `KeywordCatalog` 重名 |
| `description` | `string` | **是** | 非空、不含 `U+25B6`，允许引用全局普通词条（如 `【灵盾-20】`） |

> **说明**：`customKeywords` 继续负责角色专有词条的语义定义与 UI 右侧双层解释窗展示；涉及复杂专有状态机（如【金盾鎏辉】开战站位判定与阵亡全队触发）仍走 `CharacterPassiveRuntime` 专用代码钩子或后续 Schema 扩展，与 `effects` 互补而非互斥。

### 2.5 `effects`（`CharacterEffectEntryDto[]`，Schema v2 新增）

`ultimate.effects`、`passive.effects` 及根节点 `effects` 均采用统一的 `CharacterEffectEntryDto` 结构，使战斗管线直接读取结构化字段执行，无需在运行时解析中文技能描述：

| 字段 | 类型 | 必填 | 默认值 | 约束说明 |
| :--- | :--- | :---: | :--- | :--- |
| `trigger` | `string` | **是** | — | 触发时机标识（非空，严禁 `U+25B6`） |
| `condition` | `string \| null` | 否 | `null` | 可选前置条件标识；`null` 表示无条件生效 |
| `target` | `string` | **是** | — | 目标选择器标识（非空，严禁 `U+25B6`） |
| `effect` | `string` | **是** | — | 执行效果标识（非空，严禁 `U+25B6`） |
| `value` | `number \| null` | 否 | `null` | 可选有限数值参数（如灵盾百分比 `20`、生命提升百分比 `100`） |
| `element` | `string` | 否 | `"None"` | 可选元素类型（合法 `ElementType` 枚举值，如 `"Geo"`） |
| `keywords` | `string[]` | 否 | `[]` | 可选词条名称列表（不含方括号，如 `["点数储备", "连携"]`） |

#### Schema v2 当前支持的基础效果取值表（解析与匹配均忽略大小写）

| 字段 | 当前支持取值 | 语义说明 |
| :--- | :--- | :--- |
| `trigger` | `OnUltimateHit` | 大招命中判定阶段（用于附着/反应元素读取） |
| | `OnUltimateResolved` | 大招伤害与反应结算完成后执行（默认由 `CharacterPassiveRuntime.OnUltimateResolved` 驱动） |
| | `OnBattleStart` / `OnRoundStart` / `OnUnitDefeated` | 预留用于后续被动数据化扩展 |
| `condition` | `null` | 无条件执行 |
| | `SelfHasShield` | 施法者当前存在任意护盾（`CurrentShield > 0`） |
| | `SelfHasNoShield` | 施法者当前无护盾（`CurrentShield <= 0`） |
| | `SelfInFrontColumn` | 施法者处于前排第一纵列（`Col == 0`） |
| `target` | `PrimaryTarget` | 本次攻击/大招主目标（经【集中】重定向后的实际受击方） |
| | `Self` | 施法者自身 |
| | `AllAliveAllies` | 己方全体存活单位（按槽位升序） |
| | `NextAliveAllyDpsOrSpeedster` | 己方下一位拥有【主攻被动】或【速攻被动】的存活角色（按槽位顺位循环查找，找不到时静默跳过） |
| `effect` | `ApplyElementAttachment` | 命中时以 `element` 走现有元素附着与元素反应管线（如 `Geo` 触发【结晶】） |
| | `ApplySpiritShield` | 调用 `CharacterPassiveRuntime.ApplySpiritShield` 施加【灵盾-X】（`value` 为百分比）并发出带 `ShieldAmount/ShieldMax` 的 `BuffTriggered` 事件 |
| | `GrantKeywords` | 依次施加 `keywords` 中的词条（当前支持 `点数储备`、`连携`、`连携储备`、`枷锁抵抗`） |
| | `ApplyHpBoost` | 调用 `CharacterPassiveRuntime.ApplyHpBoost` 施加【生命提升-X】（`value` 为百分比） |
| | `ApplyBlockPower` | 调用 `ICharacterBase.ApplyBlockPower` 施加【格挡之力-X】（`value` 为百分比数值，如 `30` 代表 `0.30`） |

---

## 3. 枚举合法取值表（解析时忽略大小写，导出统一使用 PascalCase）

| 枚举 | 合法取值 |
| :--- | :--- |
| `TeamSide` | `Player`, `Enemy` |
| `RoleType` | `Tank`, `Balanced`, `DPS`, `Speedster` |
| `RarityTier` | `OneStar` (`1`), `TwoStar` (`2`), `ThreeStar` (`3`) |
| `ElementType` | `None`, `Hydro`, `Pyro`, `Anemo`, `Electro`, `Cryo`, `Dendro`, `Geo` |

### 职业默认属性回退基准（当 5 项可选覆写字段为 `null` 或省略时）

| `RoleType` | 暴击率 `critRate` | 防暴率 `critResist` | 格挡率 `blockRate` | 破击率 `pierceRate` | 大招上限 `maxUltimatePoints` |
| :--- | :---: | :---: | :---: | :---: | :---: |
| `Tank` | `0.05` | `0.20` | `0.25` | `0.05` | `5`（角色模板默认；旧兜底文案标注见 `RoleAttributeTemplate`） |
| `Balanced` | `0.12` | `0.12` | `0.12` | `0.12` | 见 `RoleAttributeTemplate` |
| `DPS` | `0.20` | `0.05` | `0.05` | `0.20` | 见 `RoleAttributeTemplate` |
| `Speedster` | `0.15` | `0.10` | `0.08` | `0.25` | 见 `RoleAttributeTemplate` |

> 注：实际运行时默认值始终以 `RoleAttributeTemplate` 为单一事实源，JSON 中保持 `null` 即可自动继承，无需手抄默认数值。

---

## 4. JSON 示例（Schema v2：含结构化 `ultimate.effects` 与专有词条）

```json
{
  "schemaVersion": 2,
  "unitId": "星灵_磐岩黄金",
  "displayName": "磐岩·黄金",
  "title": "鎏金壁垒",
  "teamSide": "Player",
  "isPlayerRoster": true,
  "roleType": "Tank",
  "rarity": "ThreeStar",
  "element": "Geo",
  "maxHp": 196,
  "attack": 20,
  "defense": 18,
  "speed": 8,
  "basicAttack": {
    "name": "岩锤重击",
    "description": "挥动岩锤攻击目标，造成 100% 攻击力伤害。",
    "multiplier": 1
  },
  "ultimate": {
    "name": "鎏金敕令",
    "description": "造成伤害并附加【元素附着-岩】；若自身存在任意【护盾】，则使下一位拥有【主攻被动】或【速攻被动】的己方角色获得【点数储备】与【连携】，否则自身获得【灵盾-20】。",
    "multiplier": 1,
    "effects": [
      {
        "trigger": "OnUltimateHit",
        "condition": null,
        "target": "PrimaryTarget",
        "effect": "ApplyElementAttachment",
        "value": null,
        "element": "Geo",
        "keywords": []
      },
      {
        "trigger": "OnUltimateResolved",
        "condition": "SelfHasShield",
        "target": "NextAliveAllyDpsOrSpeedster",
        "effect": "GrantKeywords",
        "value": null,
        "element": "None",
        "keywords": [
          "点数储备",
          "连携"
        ]
      },
      {
        "trigger": "OnUltimateResolved",
        "condition": "SelfHasNoShield",
        "target": "Self",
        "effect": "ApplySpiritShield",
        "value": 20,
        "element": "None",
        "keywords": []
      }
    ]
  },
  "passive": {
    "name": null,
    "roleLayer": "拥有【坦克被动】、【元素摆脱-1】;",
    "persistentLayer": "拥有【生命提升-100】;",
    "triggerLayer": "若自身处于第一纵列（前排1/2/3），则获得【金盾鎏辉】;"
  },
  "critRate": null,
  "critResist": null,
  "blockRate": null,
  "pierceRate": null,
  "maxUltimatePoints": null,
  "customKeywords": [
    {
      "name": "金盾鎏辉",
      "description": "第一个【完整大回合】开始时和自身死亡时，使己方所有角色（包括自身）获得【灵盾-20】。"
    }
  ]
}
```

---

## 5. 新增角色标准流程（数据驱动）

1. 在 `Assets/Resources/Data/Characters/` 下新建 `<unitId>.json`（UTF-8 无 BOM），按第 2 节字段填写角色数据。
2. 确保 `unitId` 与 `displayName` 在目录中全局唯一；若为我方可选角色，设置 `"teamSide": "Player"` 且 `"isPlayerRoster": true`。
3. 无需修改 `CharacterTemplateCatalog.cs` 或 `CharacterProfileCatalog.cs`：Unity 运行时启动后 `UnityJsonCharacterDatabaseProvider` 会自动扫描 `Resources/Data/Characters/` 并注入 `CharacterDatabase`。
4. 使用 `CharacterDatabaseJsonLoader.LoadFromDirectory(...)` 与 `CharacterKeywordAuditor.Default.AuditDefinition(...)` 校验：
   - JSON 语法与全部必填/范围约束通过（无 `CharacterDataValidationException`）；
   - 所有 `【词条】` 令牌无 `UnknownToken`、无禁用符号 `U+25B6`。
