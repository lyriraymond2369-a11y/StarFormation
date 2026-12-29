# 数据管线冒烟核对记录（T47-Smoke）

> 核对日期：2026-12-29  
> 执行角色：Antigravity（多 Agent 协作链路冒烟测试，待 WorkBuddy 交叉复核）  
> 核对基准：`docs/design/模块化数据JSON字段与枚举字典_v1.0.md` 与 `Assets/Resources/Data/` 磁盘实测结果  
> 核心层检查：`Assets/Scripts/StarGrid.Core.asmdef` 保持 `"noEngineReferences": true`，未改动任何生产代码、场景或脏文件。

---

## 1. 七条 JSON 数据管线文件数量核对表

| 序号 | 数据管线 | 磁盘目录 | 实测 JSON 数量 | 字典（v1.0）记录 | 比对结论 | 备注 / 细项 |
| --- | --- | --- | ---: | --- | --- | --- |
| 1 | Characters | `Assets/Resources/Data/Characters/` | **22** | 明确记录“当前磁盘共 22 份” | **一致** | 8 名玩家角色/星灵 + 14 名敌方/Boss 单位 |
| 2 | Keywords | `Assets/Resources/Data/Keywords/` | **68** | 明确记录“当前磁盘共 68 份” | **一致** | 全量 `kw_*.json` 顶层扁平存放 |
| 3 | Relics | `Assets/Resources/Data/Relics/` | **8** | 记录“失败回退内置 8 件”（Schema v2） | **一致** | 与内置默认目录 8 件完全对齐 |
| 4 | Buffs | `Assets/Resources/Data/Buffs/` | **18** | 记录“失败回退内置 18 项” | **一致** | 与内置默认池 18 项完全对齐 |
| 5 | Rooms | `Assets/Resources/Data/Rooms/` | **7** | 未标总数；第 1 节仅列 5 类子目录，第 4.5/4.6 节已补 `shop`/`rest` 字段 | **存在轻微文档滞后** | 实际分布在 7 个子目录（`Battle`/`Elite`/`Boss`/`Event`/`Reward`/`Shop`/`Rest` 各 1 份） |
| 6 | BossPhases | `Assets/Resources/Data/BossPhases/` | **1** | 记录“失败回退内置默认档”（含 `BOSS_PROFILE_NINE_GEAR_OVERMIND`） | **一致** | `BOSS_PROFILE_NINE_GEAR_OVERMIND.json` |
| 7 | Maps | `Assets/Resources/Data/Maps/` | **1** | 记录“失败回退内置 12 层默认大地图”（含 `MAP_DEFAULT_ACT1`） | **一致** | `MAP_DEFAULT_ACT1.json` |
| — | **合计** | `Assets/Resources/Data/` | **125** | — | **7/7 管线文件完整，仅 Rooms 字典导航段略有滞后** | — |

### 1.1 Rooms 子目录明细实测

- `Assets/Resources/Data/Rooms/Battle/ROOM_BTL_S1_哨站巡逻.json`
- `Assets/Resources/Data/Rooms/Elite/ROOM_ELT_S2_裂隙守卫.json`
- `Assets/Resources/Data/Rooms/Boss/ROOM_BOSS_S3_九重齿轮主脑.json`
- `Assets/Resources/Data/Rooms/Event/ROOM_EVT_星海残响.json`
- `Assets/Resources/Data/Rooms/Reward/ROOM_RWD_星尘补给舱.json`
- `Assets/Resources/Data/Rooms/Shop/ROOM_SHP_星尘补给市集.json`
- `Assets/Resources/Data/Rooms/Rest/ROOM_RST_星火营地.json`

### 1.2 字典轻微滞后项（供后续同步修复）

在 `docs/design/模块化数据JSON字段与枚举字典_v1.0.md` 中发现以下 3 处非阻断的文档表述滞后（本次冒烟不修改字典正文，仅记录供后续一并同步）：
1. 文档顶部简介与第 2 节 `nodeType` 校验说明仍写“五类房间（`Battle` / `Elite` / `Boss` / `Event` / `Reward`）”，未同步体现第 4.5 / 4.6 节已新增的 `Shop` 与 `Rest` 两类房间。
2. 第 1 节“房间推荐子目录结构”漏列 `Rooms/Shop/` 与 `Rooms/Rest/`。
3. 第 1 节总览表可顺手补全 `Rooms`（7 份）、`Buffs`（18 份）、`Relics`（8 份）、`BossPhases`（1 份）、`Maps`（1 份）的磁盘实测数量标注，与 `Characters` / `Keywords` 保持口径统一。

---

## 2. 下一步 T47 拆分关注点建议

结合 T46（已完成 `CharacterPassiveRuntime.cs` 4 文件 `partial` 拆分）后的代码体量扫描，建议 T47 按以下优先级与边界推进：

1. **核心层优先候选项（保持 `StarGrid.Core` 零 `UnityEngine` 依赖）**：
   - `Assets/Scripts/CharacterBase/CharacterBase.cs`（约 79.6 KB / 1,826 行）：状态字段、词条/护盾/元素附着与属性计算已高度聚合，适合按职责拆分为 `partial class`（如基础属性与生命/护盾、词条状态与回合衰减、元素附着与异常状态）。
   - `Assets/Scripts/Core/Combat/BattlePipeline.AttackExecution.cs`（约 60.6 KB / 1,301 行）：可评估是否进一步抽离元素反应结算或连携/多段攻击子流程，降低单文件认知负担。
2. **UI 层大文件拆分候选项（注意不触碰 `.unity` 场景序列化 GUID）**：
   - `Assets/Scripts/UI/GameSessionPresenter.cs`（约 222.2 KB / 4,690 行）：当前全项目最大单文件，适合按路由/子页面（节点选择、战斗桥接、事件/商店/休整/奖励结算、开局/存档状态）做无行为变更的 `partial class` 拆分，且不改动 `MonoBehaviour` 类名与序列化字段名以避免场景丢脚本。
   - `EnemyDetailPageView.cs`（144.6 KB / 3,144 行）、`CharacterInfoPageView.cs`（130.7 KB / 2,965 行）、`MainBattleView.cs`（128.3 KB / 3,029 行）：后续可按 T47/T48 分批次拆解，避免单次 PR 改动面过大。
3. **协作与 CI 工程注意事项**：
   - 新增 `.cs` 文件（如 `partial` 拆分）在未打开 Unity 编辑器刷新 `.csproj` 前，`auto_ci.ps1` 的前置 `dotnet build` 可能因旧 `.csproj` 未包含新文件而报错，需按需使用 `skip_lint=true` 交由 Unity BatchMode 全量编译验证。
   - 当工作区存在未提交的辅助脚本或场景脏文件时，注意避免 `auto_ci.ps1` 的 `git add -A` 将无关脏文件一并卷入提交，建议先确认 `git status` 或采用“测试验证 + 精准 `git add` 提交”。
