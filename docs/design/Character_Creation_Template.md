# StarFormation 新角色创建模板（供外部 AI 生成 / 编辑器录入）

> 用途：把本文件连同你的角色设定（姓名、定位、星级、风格）发给任意 AI，让它严格按下方 JSON / C# 格式输出新角色条目，然后粘贴到 `Assets/Scripts/Core/Character/CharacterTemplateCatalog.cs` 的 `CreateDefault()` 数组中即可生效。

---

## 1. 给其他 AI 的提示词模板（直接复制）

```text
请严格按以下规范为 StarFormation（PC 16:10 九宫格自走棋）生成【N】名新角色。
要求：
1. 输出两部分：① 可读设计卡片（Markdown 表格）；② 可直接粘贴进 C# CharacterTemplateCatalog.CreateDefault() 的 CharacterDefinition 代码块。
2. 硬性字段与规则：
   - unitId：唯一，建议格式 "星灵_角色名"（不得与现有重复）。
   - displayName：唯一中文角色名，建议 "称号·名"（如 "铁壁·岳"）。
   - title：定位短语（如 "前排护卫"、"后排主攻"、"中排策应"）。
   - roleType 仅限：Tank（坦克，大招上限5点）/ Balanced（均衡，上限5点）/ DPS（主攻，上限6点）/ Speedster（速攻，上限4点）。
   - rarity 仅限：RarityTier.OneStar / RarityTier.TwoStar / RarityTier.ThreeStar。
   - 九宫格列主序：前排 1/2/3、中排 4/5/6、后排 7/8/9；文案中提到站位时必须一致。
   - 四维（MaxHp / Attack / Defense / Speed）均为非负整数；参考区间：
     - Tank：HP 175–210, ATK 18–24, DEF 15–20, SPD 7–10
     - Balanced：HP 140–165, ATK 24–30, DEF 11–14, SPD 11–14
     - DPS：HP 110–135, ATK 32–42, DEF 6–9, SPD 12–16
     - Speedster：HP 95–120, ATK 22–29, DEF 6–9, SPD 19–24
   - 被动必须拆分三层：
     - passiveRoleLayer（可省略，默认自动填对应职业被动）
     - passivePersistentLayer（长期共有效果层，如 "拥有【受伤降低-20】;"）
     - passiveTriggerLayer（短期/条件触发专属层）
   - 词条令牌必须使用 【效果名-整数】 格式（如 【护盾-300】【伤害提升-25】【防御降低-15】【受伤降低-20】【破击提升-30】【暴击率提升-20】），严禁使用 \u25B6 符号。
   - 大招若尚未在战斗管线实装，末尾注明 "（大招·待实装）"。
3. 便捷构造函数按职业选择：
   - CharacterDefinition.CreateTank(...)
   - CharacterDefinition.CreateBalanced(...)
   - CharacterDefinition.CreateDps(...)
   - CharacterDefinition.CreateSpeedster(...)
```

---

## 2. 标准 C# 代码模板（粘贴到 `CharacterTemplateCatalog.cs`）

```csharp
CharacterDefinition.CreateTank(
    unitId: "星灵_示例盾",
    displayName: "示例盾·磐",
    title: "前排护卫",
    rarity: RarityTier.TwoStar,
    maxHp: 195,
    attack: 21,
    defense: 17,
    speed: 9,
    basicAttackName: "盾击震荡",
    basicAttackDescription: "攻击目标并使自身获得【护盾-120】。",
    ultimateName: "星环壁垒",
    ultimateDescription: "展开防线，为自身施加【护盾-360】与【受伤降低-25】（大招·待实装）。",
    passivePersistentLayer: "拥有【受伤降低-20】;",
    passiveTriggerLayer: "战斗开始时，自身获得【护盾-180】，且受击后使攻击者获得【伤害降低-15】;"),
```

---

## 3. 粘贴后的校验步骤

1. 打开 `Assets/Scripts/Core/Character/CharacterTemplateCatalog.cs`，将代码粘贴到 `CreateDefault()` 返回列表中。
2. 运行 WorkBuddy EditMode 单测中的 **角色单点校验**（位于 `Assets/Tests/EditMode/T18RarityDraftRewardsAndRelicsTests.cs`）：会自动校验 `UnitId` / `DisplayName` 唯一性、四维非负、星级合法（1–3），以及所有 `【词条-数值】` 是否可被 `KeywordTextParser` 正常解析。
3. （可选）角色数量超过 20+ 后，可让 Antigravity/Neon 在 `Assets/Editor/` 下加一个 JSON/CSV 一键导入器，直接把外部 AI 生成的 JSON 批量转为上述登记代码。
