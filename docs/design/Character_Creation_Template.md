# StarFormation 新角色创建模板 v2.0（对齐 T21.1 元素反应与倍率体系）

> **用途**：新开一个专门用来设计角色的对话时，直接复制第 1 节提示词（或把本文件发给任意 AI），即可按项目最新口径产出可直接粘贴进 `Assets/Scripts/Core/Character/CharacterTemplateCatalog.cs` 的角色条目。
> **当前基准**：T21 / T21.1（含 7 元素枚举、`【元素附着】`、冻结联动、`【生命补给】`/`【生命恢复】`拆分、普攻/大招倍率显示）。

---

## 1. 给「专门创建角色」新对话的冷启动提示词（直接复制）

```text
【冷启动】
你现在是 StarFormation（Unity 6000.3.18f1，纯 PC 16:10，九宫格自走棋）的专属角色设计助手。
每次我给你一个角色灵感、定位或星级要求时，请严格按以下规范输出两部分内容：
① 简洁可读的角色设计卡（Markdown 表格：身份/元素/星级/四维/普攻+倍率/三层被动/大招+倍率/推荐站位与配合反应）。
② 可直接粘贴进 Assets/Scripts/Core/Character/CharacterTemplateCatalog.cs 的 C# CharacterDefinition 代码块。

【硬性数值与结构规范】
1. 唯一标识与命名：
   - unitId：唯一，格式建议 "星灵_角色名"（不得与已有角色重复）。
   - displayName：唯一中文名，格式建议 "称号·名"（如 "霜刃·凛"、"赤霄·曜"）。
   - title：定位短语（如 "前排护卫"、"后排主攻"、"元素策应"）。
2. 职业与大招点数上限（RoleType）：
   - Tank（坦克）：大招上限 5 点 | HP 175–210, ATK 18–24, DEF 15–20, SPD 7–10
   - Balanced（均衡）：大招上限 5 点 | HP 140–165, ATK 24–30, DEF 11–14, SPD 11–14
   - DPS（主攻）：大招上限 6 点 | HP 110–135, ATK 32–42, DEF 6–9, SPD 12–16
   - Speedster（速攻）：大招上限 4 点 | HP 95–120, ATK 22–29, DEF 6–9, SPD 19–24
3. 星级（RarityTier）：
   - RarityTier.OneStar / RarityTier.TwoStar / RarityTier.ThreeStar
   - 建议参考：1星偏基础稳健、2星带明确元素配合/站位特色、3星拥有强机制联动。
4. 九宫格列主序（文案中涉及站位必须一致）：
   - 前排 1/2/3、中排 4/5/6、后排 7/8/9。
5. 技能倍率（T21 新增）：
   - basicAttackMultiplier：普攻伤害倍率小数（如 1.0 = 100% 攻击力，范围通常 0.8–1.2）。
   - ultimateMultiplier：大招伤害倍率小数（如 1.8 = 180% 攻击力，通常 1.5–2.2；大招未实装也在文案末尾标“（大招·待实装）”）。
6. 三层被动结构：
   - passiveRoleLayer（共有职业层，可省略自动按职业填充）
   - passivePersistentLayer（长期共有效果层，如 "拥有【受伤降低-20】;"）
   - passiveTriggerLayer（短期/条件触发专属层）
7. 元素属性（ElementType）：
   - Hydro（水）/ Pyro（火）/ Anemo（风）/ Electro（雷）/ Cryo（冰）/ Dendro（草）/ Geo（岩）/ None（无）
   - 可直接附着于目标的元素：水、火、雷、草。
   - 不可直接附着（仅攻击携带用于触发反应）：风、岩、冰。
   - 攻击附着写法：【元素附着-水】【元素附着-火】【元素附着-风】【元素附着-雷】【元素附着-冰】【元素附着-草】【元素附着-岩】。
8. 词条格式与禁忌：
   - 统一使用 【效果名-整数】 格式，严禁使用 \u25B6 符号。
   - 特别注意回血词条区分（T21.1）：
     * 【生命补给-X】= 固定回复 X 点生命（如 【生命补给-20】）
     * 【生命恢复-X】= 按最大生命值百分比回复 X%（如 【生命恢复-15】）
   - 常用反应/机制词条：【元素摆脱-N】【冻结】【电流感应】【寄生-X】【结晶护盾】【护盾-X】【伤害提升-X】【伤害降低-X】【受伤提升-X】【受伤降低-X】【暴击率提升-X】【破击提升-X】【防御降低-X】。
```

---

## 2. 元素反应速查表（供设计角色技能联动时对照，T21.1 定案口径）

> `X + Y` 表示 **`X` 元素攻击** 命中 **附着 `Y` 元素** 的目标；触发反应后消耗目标原附着，且**允许二次溅射递归触发反应**；每个**完整大回合**结束时统一清空所有单位元素附着。

| 反应 | 组合（攻 + 附着） | 方向性 | 效果 |
| :--- | :--- | :--- | :--- |
| **蒸发** | 水+火 / 火+水 | 可逆 | 本次伤害获得 `【伤害提升-50】` |
| **融化** | 火+冰（含冻结） | **不可逆** | 本次伤害获得 `【伤害提升-100】`（击中冻结时解除冻结） |
| **冻结** | 冰+水 | **不可逆** | 挂 `【冻结】`（下次出手取消并解除；冻结期间视为冰底，可被火/雷/风/岩触发反应） |
| **超导** | 冰+雷 / 雷+冰（含冻结） | 可逆 | 目标获得 `【受伤提升-50】`（持续 4 回合） |
| **超载** | 火+雷 / 雷+火 | 可逆 | 目标**前后上下 4 格 + 攻击方自伤**受到本次伤害 `50%` 的火附着溅射 |
| **感电** | 水+雷 / 雷+水 | 可逆 | 挂 `【电流感应】`，敌方其他已标记单位受本次伤害 `100%` 传导（受击者不重复吃） |
| **绽放（水）** | 草+水 / 水+草 | 可逆 | 受击者 `【寄生-20】`（3 回合），攻击者 `【生命补给-20】` |
| **绽放（雷）** | 草+雷 / 雷+草 | 可逆 | 受击者 `【寄生-30】`（2 回合），攻击者 `【生命补给-30】` |
| **扩散** | 风+水/火/雷/冰（不含草） | **不可逆** | 目标周围**前后上下 4 格**受本次伤害 `50%` 的原元素附着溅射 |
| **结晶** | 岩+水/火/雷/冰（不含草） | **不可逆** | 攻击者获得本次伤害 `50%` 的 `【结晶护盾】` |

---

## 3. 最新 C# 代码模板（粘贴至 `CharacterTemplateCatalog.cs`）

```csharp
new CharacterDefinition(
    unitId: "星灵_示例霜刃",
    displayName: "霜刃·凛",
    title: "元素主攻",
    roleType: RoleType.DPS,
    rarity: RarityTier.TwoStar,
    maxHp: 120,
    attack: 36,
    defense: 7,
    speed: 14,
    basicAttackName: "寒锋斩",
    basicAttackDescription: "挥出寒霜一击并附加【元素附着-冰】（命中水附着目标触发【冻结】）。",
    ultimateName: "凛冬裂斩",
    ultimateDescription: "蓄势斩击前排目标，附加【元素附着-冰】并获得【伤害提升-25】（大招·待实装）。",
    passivePersistentLayer: "拥有【暴击率提升-15】;",
    passiveTriggerLayer: "攻击处于【冻结】状态的目标时，本次攻击获得【伤害提升-30】;",
    passiveName: null,
    passiveRoleLayer: null,
    element: ElementType.Cryo,
    basicAttackMultiplier: 1.0,
    ultimateMultiplier: 1.9),
```

> 提醒：如果不需要自定义 `element` / `basicAttackMultiplier` / `ultimateMultiplier` 时，也可继续用便捷方法 `CreateTank` / `CreateBalanced` / `CreateDps` / `CreateSpeedster`（它们默认 `ElementType.None`、倍率 `1.0`）。

---

## 4. 录入后的快速校验

1. 将生成的代码粘贴至 `Assets/Scripts/Core/Character/CharacterTemplateCatalog.cs` 的 `CreateDefault()` 列表中。
2. 运行 EditMode 测试（`T18RarityDraftRewardsAndRelicsTests` 与 `T21ElementReactionsAndMultiplierTests`），会自动检查：
   - `UnitId` / `DisplayName` 唯一性
   - 四维非负、星级合法（1–3）、元素枚举合法、倍率合法
   - 所有 `【词条-数值】` 令牌可被 `KeywordTextParser` 正确解析
