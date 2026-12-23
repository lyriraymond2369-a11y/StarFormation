# T07：Canvas 极简几何发光 UI 薄壳

> **快捷导航**：[返回看板](../design/MVP_开发计划与任务看板_v1.0.md) | [AGENTS.md](../../AGENTS.md) | [策划执行单 v1.4](../design/GDD_策划执行单_v1.4.md)

## 1. 任务目标与关联版本
- **关联版本**：StarFormation MVP v1.0（前置基线 `f0f570f`，`T00–T06.6` 383/383 EditMode 绿灯）。
- **核心目标**：在**不修改 `StarGrid.Core` 一行代码**的前提下，搭建 PC `16:10`（`1920×1200` 参考分辨率 / 兼容 `1440×900`）深色极简几何发光风 UGUI 薄壳场景，完整呈现：
  1. **主界面 / 战前备战与战斗同屏视图**（严格按用户 Axure 线框图落地）；
  2. **玩家布阵弹窗/面板**（点击 `布阵` 进入，支持 1–9 格自由放置、换位、移除及关间 `Roster` 新角色上阵）；
  3. **当前关卡规则说明弹窗**（点击右下角 `关卡规则` 弹出）；
  4. **战斗播放表现层**（按 `BattleResult.ActionLog` 逐条回放出手高亮、飘字、HP 变化、阵亡置灰、Boss 阶段切换提示）；
  5. **战后 3 选 1 Buff / 胜利 / 失败结算弹窗**。

## 2. 本任务关联策划规则摘录（冷启动自包含）
- **画布与视觉风格**：PC 纯端游，`16:10`（参考分辨率 `1920×1200`，`Match Width Or Height = 0.5`）；深色背景 `#0F172A`、面板底色 `#1E293B`、极简几何发光边框。
- **双阵型朝向与槽位编号（严格按线框图）**：
  - 核心层 `GridFormation` 的 `SlotIndex` 统一为 `1..9`。
  - **我方 3×3 九宫格（左侧，前排朝右面向中线）**：
    - 第 1 行：`7 | 4 | 1`
    - 第 2 行：`8 | 5 | 2`
    - 第 3 行：`9 | 6 | 3`
  - **敌方 3×3 九宫格（右侧，前排朝左面向中线）**：
    - 第 1 行：`1 | 4 | 7`
    - 第 2 行：`2 | 5 | 8`
    - 第 3 行：`3 | 6 | 9`
- **先手与速度实时显示**：`我方速度` = 我方存活单位 `SPD` 总和；`敌方速度` = 敌方存活单位 `SPD` 总和；`先手方` 实时显示当前更高方（相同显示我方先手）。
- **关间流程**：每关胜利后触发 3 选 1 永久 Buff；通过 `StageManager.AdvanceAfterBattle` 推进 `Stage1 → Stage2 → Stage3 → Win / GameOver`；关间可点击 `布阵` 解锁重摆并编入新角色。
- **纯表现层原则**：`StarGrid.Core` 保持 `noEngineReferences: true`；UI 层只读取快照/只读属性，并订阅 `ICharacterBase` 与 `StageManager` 事件驱动刷新。

## 3. 负责方与前置依赖
- **前置依赖**：T04–T06.6 已完成（`f0f570f`）。
- **负责方分工**：
  - **Unity AI Assistant（编辑器内，建议选 `Default` 档省点数）**：场景与 Canvas 层级创建、锚点与美术资源绑定、Inspector 连线、Console 排查。**严禁修改 `Assets/Scripts/StarGrid.Core.asmdef` 及其下任何 `.cs` 文件。**
  - **Neon（按需）**：编写 `Assets/Scripts/UI/` 下的薄壳 C# 控制器脚本（纯表现层，独立 `.asmdef` 引用 `StarGrid.Core` 与 `Unity.TextMeshPro`）。
  - **WorkBuddy**：UI 映射/槽位镜像 EditMode 单测、规范审查、本地 Git 提交。

## 4. 硬性规范、主界面布局契约与现有资源

### 4.1 现有美术资源（`Assets/Art/`，直接复用）
| 用途 | 路径 | 分辨率 / 说明 | 导入注意事项 |
| :--- | :--- | :--- | :--- |
| 整屏动态背景 | `Assets/Art/Videos/Concentric_circles_pulsing_on_grid_62ac3009.mp4` | MP4 循环视频 | 搭配 `Assets/Art/Videos/RT_MainBg.renderTexture`（`1280×720`，关闭 mipmaps），通过 `RawImage` + `VideoPlayer`（`Play On Awake`、`Loop`、`Audio Output Mode = None`）+ `AspectRatioFitter (EnvelopeParent)` 铺满 `16:10` |
| 静态备用背景 | `Assets/Art/Background/Formation_Background.jpg` | `2048×2048`（1:1） | 保留作静态备用，当前主场景未使用 |
| 我方阵型盘底图 | `Assets/Art/Background/Player_Grid.jpg` | `2048×2048`（1:1） | 放入左侧正方形容器（如 `560×560`），`1:1` 等比显示不变形 |
| 敌方阵型盘底图 | `Assets/Art/Background/Enemy_Grid.jpg` | `2048×2048`（1:1） | 放入右侧正方形容器（如 `560×560`），`1:1` 等比显示不变形 |
| 中文 TMP 字体 | `Assets/Art/Fonts/AlibabaPuHuiTi-3-35-Thin SDF.asset` | 已生成 SDF | 全 UI TextMeshPro 文本统一引用此字体 |

> 注：`Assets/Art/UI/Boards/`、`Assets/Art/UI/Slots/`、`Assets/Art/Icons/` 当前为空，槽位底框先用半透明几何发光 `Image`（`#1E293B` 底 + 细描边）占位。

### 4.2 主界面 Canvas 层级树（严格对应用户 Axure 线框图，`1920×1200`）
```text
MainCanvas (Screen Space - Overlay, CanvasScaler: Scale With Screen Size, 1920x1200, Match 0.5)
├── Background_Layer (Full Stretch)
│   └── Img_MainBg (RawImage 绑定 RT_MainBg.renderTexture + VideoPlayer 播放 Concentric_circles_pulsing_on_grid_62ac3009.mp4 + AspectRatioFitter EnvelopeParent)
├── HUD_MainView (Full Stretch)
│   ├── Panel_PlayerBuffBar (左侧竖条，约 X: 48..192，居中高约 960；标题 "我方Buff及Debuff")
│   ├── Panel_EnemyBuffBar (右侧竖条，约 X: 1728..1872，居中高约 960；标题 "敌方Buff及Debuff")
│   ├── Badge_PlayerSpeed (我方九宫格正上方；"我方速度：{sum}")
│   ├── Badge_EnemySpeed (敌方九宫格正上方；"敌方速度：{sum}")
│   ├── Badge_FirstMover (左右九宫格正中央；"先手方：{我方/敌方}")
│   ├── Grid_Player (左侧正方形 560x560，底图 Player_Grid.jpg；按行 7-4-1 / 8-5-2 / 9-6-3 排布 9 个 Slot)
│   ├── Grid_Enemy (右侧正方形 560x560，底图 Enemy_Grid.jpg；按行 1-4-7 / 2-5-8 / 3-6-9 排布 9 个 Slot)
│   ├── Btn_Deploy (我方九宫格正下方；文本 "布阵" → 打开 Panel_Deploy)
│   ├── Btn_StartBattle (中线下方；文本 "开始战斗" → 锁定阵型并执行战斗回放)
│   └── Btn_StageRules (右下角；文本 "关卡规则" → 打开 Panel_StageRules)
├── Panel_HeaderStatus (顶部居中窄条，默认弱化显示；"第 {1-3} 关 | 回合 {R} | Boss 阶段 {P1-P3}")
└── Modals_Layer (父节点启用，以下 4 个子弹窗默认 SetActive(false))
    ├── Panel_Deploy (布阵界面：左侧 3x3 目标格，右侧已拥有 Roster 列表，底部 "确认返回")
    ├── Panel_StageRules (关卡规则说明弹窗：动态读取当前关号/Boss 阈值说明，含 "关闭" 按钮)
    ├── Panel_BuffDraft (战后 3 选 1 永久 Buff 弹窗)
    └── Panel_Result (通关 Win / 失败 GameOver 弹窗，含 "重新开始")
```

### 4.3 表现层脚本与核心层接口绑定范围
- **新增目录与程序集**：`Assets/Scripts/UI/` + `Assets/Scripts/UI/StarGrid.UI.asmdef`（引用 `StarGrid.Core` 与 `Unity.TextMeshPro`，**不修改** `StarGrid.Core.asmdef`）。
- **核心接口契约映射**（严禁绕过接口直接读私有字段）：
  - **单位显示**：`ICharacterBase`（`InstanceId`、`RoleType`、`TeamSide`、`SlotIndex`、`Hp`、`MaxHp`、`Spd`、`IsAlive`）
  - **事件驱动刷新**：订阅 `HpChanged`、`Died`、`TurnStarted`、`TurnEnded`、`SlotChanged`；销毁/重置时务必退订（或在重置时调用 `Cleanup()`）
  - **阵型读写**：`IGridFormation`（`CanDeploy`、`TryDeploy`、`TryRemove`、`LockFormation`、`TryGetUnitAt`、`GetDeployedSnapshot`）
  - **战斗推进与回放**：`BattleResult`（`Outcome`、`FirstMover`、`TotalRounds`、`ActionLog`）与 `BattleActionRecord`（`ActorSlot`、`TargetSlot`、`ActualDamage`、`TargetRemainingHp`、`TargetDefeated`）
  - **关卡状态机**：`StageManager`（`CurrentState`、`CurrentStageIndex`、`StateChanged`、`StartRun`、`AdvanceAfterBattle`）
- **新增文件清单**：
  - `Assets/Scenes/MainBattle.unity`（主场景，加入 Build Settings 索引 0）
  - `Assets/Scripts/UI/StarGrid.UI.asmdef`
  - `Assets/Scripts/UI/GridSlotMapping.cs`（纯静态映射表：把 `TeamSide + SlotIndex` 映射到左右棋盘的 UI 行/列索引）
  - `Assets/Scripts/UI/MainBattleView.cs`（主界面视图绑定 + 速度/先手计算展示 + Buff 竖条渲染 + 弹窗开关）
  - `Assets/Scripts/UI/UnitSlotView.cs`（单格槽位视图：HP 条、职业简称、速度值、受击闪白、阵亡置灰、当前出手高亮）
  - `Assets/Scripts/UI/GameSessionPresenter.cs`（编排一次完整 3 关试玩流程：初始化、布阵、战斗回放协程、3 选 1 Buff、重开）

## 5. 明确排除项（Out of Scope）
- 不引入 Spine/Live2D 角色立绘动画、粒子 VFX 或音效系统。
- 不修改 `StarGrid.Core` 任何战斗数值、索敌、Buff 或 Boss 阶段规则。
- 不做复杂拖拽手势（布阵弹窗支持“点击 Roster 角色 → 点击目标格”两段式点击即可，稳定零 Bug）。
- 不做多分辨率移动端竖屏适配（仅 PC `16:10`，验收 `1920×1200` 与 `1440×900`）。

## 6. 黄金验收真值表与检查点

| 编号 | 验收场景 | 期望结果 |
| :--- | :--- | :--- |
| A01 | 我方 3×3 网格视觉排列 | 从上到下三行严格为 `7-4-1`、`8-5-2`、`9-6-3`（1/2/3 靠中线朝敌方） |
| A02 | 敌方 3×3 网格视觉排列 | 从上到下三行严格为 `1-4-7`、`2-5-8`、`3-6-9`（1/2/3 靠中线朝我方） |
| A03 | 速度与先手实时显示 | 改动布阵或单位阵亡后，`我方速度`/`敌方速度` 同步重算，`先手方` 正确更新（平速显示我方） |
| A04 | `布阵` 按钮交互 | 点击打开 `Panel_Deploy`，可放置/移除/换位并同步刷新主界面网格；战斗中按钮禁用 |
| A05 | `开始战斗` 按钮交互 | 点击锁定阵型，逐条播放 `BattleActionRecord`（出手高亮、HP 变化、阵亡置灰） |
| A06 | `关卡规则` 按钮交互 | 点击弹出 `Panel_StageRules`，展示当前关号与对应规则说明，点击关闭可回到主界面 |
| A07 | 3 关完整闭环 | Stage1 胜 → 3 选 1 Buff → 可重摆并编入新角色 → Stage2 → Stage3（显示 Boss 阶段）→ Win/GameOver → 重开 |
| A08 | 核心层纯净度与编译 | `StarGrid.Core.asmdef` 保持 `noEngineReferences: true`；Unity Console **0 Error**；383/383 EditMode 单测仍全绿 |
| A09 | 分辨率检查 | `1920×1200` 与 `1440×900` 下无文字重叠、无按钮裁切、九宫格保持 `1:1` 正方形不变形 |

- **Git 提交规范**（由 WorkBuddy 统一执行）：
  - 代码与场景提交：`feat(ui): add T07 minimal glowing canvas presentation shell`
  - 单测提交（槽位镜像映射单测）：`test(ui): add GridSlotMapping EditMode tests`

---

## 7. Unity AI Assistant 分步省 Token 提示词（复制即用）

> 建议切换至 **`Default`** 档模型；每做完一步确认 Console 无报错后，**新开对话**执行下一步，最省 Credits。

**第 1 步（导入设置 + 主界面静态层级）：**
```text
不要修改 StarGrid.Core 目录下的任何文件。
1. 将 Assets/Art/Background/ 下的 Formation_Background.jpg、Player_Grid.jpg、Enemy_Grid.jpg 导入类型改为 Sprite (2D and UI) 并 Apply。
2. 新建场景 Assets/Scenes/MainBattle.unity（深色背景 #0F172A），创建 Screen Space - Overlay 的 MainCanvas（CanvasScaler: Scale With Screen Size, 1920x1200, Match 0.5）。
3. 严格按以下层级搭建主界面静态 UI（字体统一使用 Assets/Art/Fonts/AlibabaPuHuiTi-3-35-Thin SDF.asset）：
   - Img_MainBg：铺满全屏，使用 RawImage（绑定 RT_MainBg.renderTexture，1280x720，关闭 mipmaps）+ VideoPlayer（播放 Assets/Art/Videos/Concentric_circles_pulsing_on_grid_62ac3009.mp4，Play On Awake + Loop，Audio Output Mode = None）+ AspectRatioFitter (EnvelopeParent)。
   - 左侧竖条 Panel_PlayerBuffBar（标题“我方Buff及Debuff”），右侧竖条 Panel_EnemyBuffBar（标题“敌方Buff及Debuff”）。
   - 左侧 560x560 Grid_Player（底图 Player_Grid.jpg，9 个子槽位按行排列为 7,4,1 / 8,5,2 / 9,6,3）。
   - 右侧 560x560 Grid_Enemy（底图 Enemy_Grid.jpg，9 个子槽位按行排列为 1,4,7 / 2,5,8 / 3,6,9）。
   - 上方 Badge_PlayerSpeed（“我方速度”）、Badge_EnemySpeed（“敌方速度”）；中间 Badge_FirstMover（“先手方”）。
   - 底部 Btn_Deploy（“布阵”）、Btn_StartBattle（“开始战斗”）、右下角 Btn_StageRules（“关卡规则”）。
   - 默认隐藏的 Modals_Layer：Panel_Deploy、Panel_StageRules、Panel_BuffDraft、Panel_Result。
完成后保存场景并报告 Console 是否有报错。
```

**第 2 步（薄壳脚本挂载与连线）：**
```text
在 Assets/Scripts/UI/ 下检查已创建的 StarGrid.UI.asmdef、GridSlotMapping.cs、UnitSlotView.cs、MainBattleView.cs、GameSessionPresenter.cs。
将 MainBattleView 与 GameSessionPresenter 挂到 MainCanvas 下并完成所有 Inspector 引用连线，确保 18 个格子、两个 Buff 竖条、速度/先手标签、3 个主按钮和 4 个弹窗全部绑定。
严禁修改 StarGrid.Core 下任何文件。完成后运行 Play 校验并报告 Console 状态。
```
