# StarFormation 文档与上下文导航索引

> **冷启动推荐顺序**：[AGENTS.md](../AGENTS.md) → 当前任务包 `docs/tasks/Txx_*.md` → 有歧义时再点开下方对应总文档。

## 1. 核心定案文档（本地主源 + Google Docs 备份）

| 文档 | 本地路径（进 Git） | 云端 Google Docs | 用途与版本 |
| :--- | :--- | :--- | :--- |
| 策划执行单 | [GDD_策划执行单_v1.4.md](./design/GDD_策划执行单_v1.4.md) | [打开云文档](https://docs.google.com/document/d/1DERJ3S4u5PSMFtls3nJ8lQFYA4t8eZsOF7sjN_Osqas/edit?usp=drivesdk&ouid=114714893492191795830) | 玩法规则唯一总源（正文 v1.4 生效版；云端标题仍显示 v1.2） |
| CharacterBase 任务包 | [CharacterBase_设计任务包_v1.2.md](./design/CharacterBase_设计任务包_v1.2.md) | [打开云文档](https://docs.google.com/document/d/1AqyQdpKPAxvFaZ6DJqW9iGbbdmuJZN0M2AlhLtIyPGQ/edit?usp=drivesdk&ouid=114714893492191795830) | T00 角色基类与双契约规范（正文 v1.2 定案版；云端标题仍显示 v1.0） |
| MVP 开发计划与任务看板 | [MVP_开发计划与任务看板_v1.0.md](./design/MVP_开发计划与任务看板_v1.0.md) | [打开云文档](https://docs.google.com/document/d/1tmUIF53UgtNK8oXDrfYFWslp4_Ak9_n0yMl9hNJ4lk8/edit?usp=drivesdk&ouid=114714893492191795830) | 三方分工、T00–T07 看板与 `.md` 任务包模板 |

## 2. 项目已有代码入口

- 运行时程序集：[Assets/Scripts/StarGrid.Core.asmdef](../Assets/Scripts/StarGrid.Core.asmdef)
- 角色基类与契约：`Assets/Scripts/CharacterBase/`（`CharacterBase.cs`、`ICharacterBase.cs`、`IAttribute.cs`、`RoleType.cs`、`TeamSide.cs`、`IRandomSource.cs`、`SeededRandomSource.cs`、`RoleAttributeTemplate.cs`）
- 配置与网格接口：[Assets/Scripts/Core/Config/Config.cs](../Assets/Scripts/Core/Config/Config.cs)
- EditMode 单测目录：`Assets/Tests/EditMode/`（`StarGrid.Tests.EditMode.asmdef`、`CharacterBaseTests.cs`）

## 3. 历史/归档文档（位于 `docs/`，按需查阅）

- [GDD_StarFormation_v0.1.md](./GDD_StarFormation_v0.1.md)
- [核心规则审计与终版口径_v1.0.md](./核心规则审计与终版口径_v1.0.md)
- [MVP规则与配置清单_v0.2.md](./MVP规则与配置清单_v0.2.md)
- [数值表与平衡验证_v0.2.md](./数值表与平衡验证_v0.2.md)
- [玩法闭环衔接清单_v0.1.md](./玩法闭环衔接清单_v0.1.md)
- [链路边界与场景接线审查_v0.1.md](./链路边界与场景接线审查_v0.1.md)
- [P0_TECHNICAL_PLAN.md](./P0_TECHNICAL_PLAN.md)
- [PARITY_CLOSURE_REPORT_v0.1.md](./PARITY_CLOSURE_REPORT_v0.1.md)
- [UNITY_BATCH_SIMULATION_REPORT_v0.1.md](./UNITY_BATCH_SIMULATION_REPORT_v0.1.md)
- [V1.0实验假设清单_v0.1.md](./V1.0实验假设清单_v0.1.md)
- [存档对齐说明_v0.1.md](./存档对齐说明_v0.1.md)

## 4. 任务包目录约定

- 后续每个新任务统一放在 `docs/tasks/Txx_模块名.md`（一对话一任务）。
- 每个任务包内置 **「本任务关联策划规则摘录」**，新对话只需读 `AGENTS.md` + 对应 `Txx_*.md` 即可冷启动。
