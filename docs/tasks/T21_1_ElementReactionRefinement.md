# T21.1 任务包：元素反应规则精修、冻结联动、反应递归与词条拆分（`T21_1_ElementReactionRefinement`）

> **冷启动导航**：[AGENTS.md](../../AGENTS.md) | [T21 任务包](./T21_ElementReactions_And_SkillMultiplierDisplay.md)
> **基准基线**：T21 已完成并入库（最新提交 `0c6946a`，EditMode `747/747` 全绿，`StarGrid.Core` 保持 `noEngineReferences: true`）。

---

## 1. 本轮修改清单（相对 T21 的全部增量与修订）

1. **取消 `风+草` 扩散、`岩+草` 结晶**：`IsSwirlOrCrystallizeTarget` 仅允许 `Hydro / Pyro / Electro / Cryo`（移除 `Dendro`）。
2. **取消风、岩、冰的直接附着**：
   - 保留 `【元素附着-风】` / `【元素附着-岩】` / `【元素附着-冰】` 攻击词条与攻击携带元素能力（用于触发反应）。
   - 普通命中后，**禁止**将 `Anemo`、`Geo`、`Cryo` 直接写入目标的 `AttachedElement`（仅 `Hydro / Pyro / Electro / Dendro` 可直接附着）。
3. **新增「冻结」元素反应（不可逆向：`冰+水`）**：
   - 冰元素攻击命中水附着目标时触发 `ElementReactionType.Freeze`：受击者获得 **`【冻结】`** 状态。
   - **行动控制**：单位处于 `【冻结】` 时，下一次轮到该单位出手时**取消本次出手**，随后解除 `【冻结】`。
   - **冻结视为冰元素附着**：被 `【冻结】` 的目标在反应判定中视同已附着 `Cryo`：
     - `火` 攻打冻结目标 → 触发 **融化**（`+100%` 伤害提升）并解除 `【冻结】`；
     - `雷` 攻打冻结目标 → 触发 **超导**（`【受伤提升-50】`）并解除 `【冻结】`；
     - `风` / `岩` 攻打冻结目标 → 触发 **扩散（冰）** / **结晶（冰）** 并解除 `【冻结】`。
4. **超载范围调整**：
   - 溅射范围改为与扩散一致的 **受击目标周围前后上下 4 格** + **保留攻击方自身 50% 自伤**（全部带 `【元素附着-火】`；受击目标本身不重复吃超载）。
5. **感电保持不变**：受击目标本身不重复吃 100% 传导。
6. **【元素摆脱】口径改为【完整大回合】**：
   - 每完成 **1 个完整大回合（Round）** 后，统一清空所有存活单位当前的元素附着（`AttachedElement -> None`）。
   - 同步更新 `kw_element_clear` 词条说明与单位/回合推进逻辑，不再按“每个己方单位小回合”推进清空。
7. **词条拆分与改名**：
   - 原固定值回血 **`【生命恢复】`** 改名为 **`【生命补给】`**（如 `【生命补给-20】` = 回复 `20` 点生命；绽放触发者获得 **`【生命补给-20】` / `【生命补给-30】`**）。
   - **`【生命恢复】`** 改为 **按最大生命值百分比回血**（如 `【生命恢复-20】` = 回复最大生命值的 `20%`）。
8. **反应消耗原附着 + 允许反应递归**：
   - 触发元素反应后，目标身上参与反应的附着元素立即清除（`【冻结】` 一并解除）。
   - **允许反应递归**：超载（火附着）与扩散（`X` 附着）产生的二次伤害，在命中新目标时**重新进入元素反应判定**（例如超载火伤炸到水附着友/敌军可连锁触发蒸发）。
   - **安全防护**：保留硬性最大递归深度上限（如 `MaxReactionRecursionDepth = 8`）防止极端构筑栈溢出死循环。

---

## 2. 硬性铁律（冷启动自包含）

1. **引擎与平台**：Unity `6000.3.18f1`，纯 PC 16:10（1920×1200）。
2. **核心层纯净度**：`StarGrid.Core` 保持 **`noEngineReferences: true`**。
3. **封装与向后兼容**：可变字段一律 `private`；新增构造参数一律默认值/保留旧重载。
4. **九宫格列主序**：前排 `1/2/3`、中排 `4/5/6`、后排 `7/8/9`（前后上下 = 同排相邻列 + 同列相邻槽）。
5. **UI 符号规范**：统一使用 ASCII `>` 或中文文本，**严禁使用 `\u25B6`**。
6. **Git 排除项**：`ProjectSettings/ProjectSettings.asset`、`Assets/Editor/`（含 `.meta`）及字体 reimport 噪声默认不提交。

---

## 3. 代码改造落点

- **`ElementReactionType.cs`**：新增 `Freeze` 枚举项。
- **`ElementType.cs`**：新增辅助方法 `IsDirectlyAttachable(ElementType)`（仅 `Hydro / Pyro / Electro / Dendro` 返回 `true`）。
- **`ElementReactionResolver.cs`**：
  - `IsSwirlOrCrystallizeTarget` 剔除 `Dendro`，保留 `Hydro / Pyro / Electro / Cryo`。
  - 新增 `冰+水 -> Freeze`（不可逆；`水+冰` 不触发冻结）。
- **`CharacterBase` / `ICharacterBase`**：
  - 新增 `IsFrozen`（或 `FreezeTurns`）状态、`ApplyFreeze()`、`ConsumeFreezeOnTurnStart()`（返回是否跳过本次出手并解除冻结）。
  - 提供有效反应底元素解析：若 `IsFrozen` 则视同 `ElementType.Cryo`，否则返回 `AttachedElement`。
  - `ApplyElementAttachment` 仅对可直接附着元素生效（`Anemo / Geo / Cryo` 不直接写入）。
- **`KeywordCatalog`**：
  - 新增 `kw_freeze`（`冻结`）。
  - 新增/改名：`kw_hp_supply`（`生命补给`：固定值回血）；`kw_hp_regen`（`生命恢复`：百分比回血 `{0}%`）。
  - 更新 `kw_element_clear`（`元素摆脱`：完整大回合结束清空附着）与 `kw_parasite` 文案引用 `【生命补给-X】`。
- **`BattlePipeline`**：
  - 在 `Round` 结束时统一清空所有单位元素附着（不再在每个单位小回合推进元素摆脱）。
  - 在单位行动开始时检查 `ConsumeFreezeOnTurnStart()`：若被冻结则记录跳过事件并解除冻结，不执行攻击。
  - 反应后消耗原附着/解除冻结；超载范围改为 **周围前后上下 4 格 + 攻击方自身 50% 自伤**。
  - 允许二次反应溅射走递归判定，携带 `int recursionDepth` 并受 `MaxReactionRecursionDepth = 8` 保护。
- **`UnitSlotView`**：状态标签支持显示 `冻结`（禁 `\u25B6`）。

---

## 4. 验收标准（WorkBuddy EditMode 单测 + 变异抽查）

1. `StarGrid.Core` 保持 `noEngineReferences: true`；无 `\u25B6`。
2. **核心新增/更新用例**：
   - `风+草` / `岩+草` 不触发扩散/结晶；`风+水/火/雷/冰` 与 `岩+水/火/雷/冰` 正常触发。
   - 风/岩/冰普通命中无法直接挂附着（`AttachedElement == None`）。
   - `冰+水` 触发 `Freeze`，受击者下一次出手被跳过且之后解除 `IsFrozen`。
   - 冻结目标作为冰底：火打冻结触发 `Melt`（+100%）并解除冻结；雷打冻结触发 `Superconduct` 并解除冻结；风/岩打冻结触发 `Swirl`/`Crystallize` 并解除冻结。
   - 超载溅射精确命中受击目标前后上下 4 格 + 攻击方自身自伤 50% 火附着伤害。
   - 每个完整大回合结束时统一清空所有元素附着（大回合中途不提前清空）。
   - `【生命补给-20】` 固定回血 20；`【生命恢复-20】` 按 `MaxHp * 20%` 回血；绽放触发者获得 `【生命补给】`。
   - 反应递归链式触发有效（如超载火伤命中水附着目标触发蒸发），且深度上限防止死循环。
3. **变异抽查（≥4/4）**：放开 `风+草` 扩散、允许冰直接附着、冻结未跳过出手、去掉反应递归或大回合清空逻辑，均需被单测捕获并还原。
4. 全量 EditMode 绿灯，同步更新 `AGENTS.md` 至 **T21.1** 并提交（排除噪声文件）。
