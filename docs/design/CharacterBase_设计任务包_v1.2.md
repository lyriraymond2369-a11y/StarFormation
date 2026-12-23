# CharacterBase 精灵基类与 IAttribute / ICharacterBase 属性与角色契约设计任务包

> **快捷导航**：[返回索引](../CONTEXT_INDEX.md) | [AGENTS.md](../../AGENTS.md) | [策划执行单 v1.4](./GDD_策划执行单_v1.4.md) | [MVP 任务看板](./MVP_开发计划与任务看板_v1.0.md) | [Google Doc 云端原件](https://docs.google.com/document/d/1AqyQdpKPAxvFaZ6DJqW9iGbbdmuJZN0M2AlhLtIyPGQ/edit?usp=drivesdk&ouid=114714893492191795830)

**UNITY 6000.3.18f1 · 任务包 v1.2（MVP 定案版 · 本地同步版）**  
**当前状态**：T00（核心代码）与 T01（`.asmdef` + 71/71 EditMode 单测，提交 `b058f4f`）均已完成。

| 配置项 | 设定值 | 配置项 | 设定值 |
| :--- | :--- | :--- | :--- |
| 任务包名称 | CharacterBase 精灵基类（含 ICharacterBase / IAttribute） | 文档版本 | v1.2（MVP 定案版） |
| 主力引擎 | Unity 6000.3.18f1 | 目标平台 | 纯端游（Windows / PC） |
| 架构原则 | 原子化 · 接口化 · 数据驱动 | 测试要求 | Core 层无 MonoBehaviour 强依赖，支持 EditMode 单测 |
| 特别内容 | 新增 ICharacterBase 彻底封装；IAttribute 支持手动覆盖优先与默认随机浮动 | 是否已完成 | 是（代码与单测已合入 `main`） |

## 01 任务目标与核心设计定位
在 MVP 架构中，`CharacterBase` 是战斗运行时的“纯逻辑实体与身份容器”，直接实现 `ICharacterBase` 与 `IAttribute` 契约（`ICharacterBase : IAttribute`）。
- 玩家精灵、普通小怪与三阶段 Boss 共用同一套 `CharacterBase` 骨架。
- 职业定位差异由枚举 `RoleType`（`Tank`、`DPS`、`Balanced`、`Speedster`）驱动。
- 内部可变状态字段一律严格 `private` 私有化，外部统一面向接口交互。

## 02 架构演进与裁剪

| 原始思路（v1.0） | MVP 定案裁剪思路（v1.2） | 决策原因 |
| :--- | :--- | :--- |
| 独立 AttributeComponent | `CharacterBase` 实现 `ICharacterBase` 与 `IAttribute` | 消除跨组件查询开销，API 扁平直观 |
| 内部持有 Target 引用 | 砍掉 Target 字段，目标由 `ITargetSelector` 动态计算传入 | 消除状态残留与悬空引用 |
| 复杂 Config 与多级修改器 | `RoleType` 模板；手动 override 最高优先级且不浮动；未覆盖项默认随机浮动；支持固定种子 `IRandomSource` | 单测在固定种子下 100% 稳定复现 |
| 全量战斗词缀支持 | 首批仅保留 5 项基础属性（MaxHp/CurrentHp/Attack/Defense/Speed） | 聚焦战斗主循环 |

## 03 严格规范与避坑原则
- **纯 C# 零 MonoBehaviour 污染**：`StarGrid.Core` 严禁引用 `UnityEngine`（已由 `StarGrid.Core.asmdef` 的 `noEngineReferences: true` 强制锁死）。
- **严格字段私有化与接口隔离**：数值与状态字段严禁 `public` 或 `internal` 暴露，外部只能通过只读属性与受控方法（`TakeDamage`、`Heal`、`ClampHp`）交互。

## 04 与策划规则（v1.4）的衔接清单
- **先手速度判定**：遍历双方存活单位 `IAttribute.Speed` 求和，高者先手，相同我方优先。
- **敌我交替出手**：按存活单位槽位升序压缩顺位，先手 1 → 后手 1 → 先手 2 → 后手 2……。
- **双轨回合计数**：战斗控制器维护我方/敌方小回合与大回合独立计数器。
- **九宫格与索敌解耦**：`CharacterBase` 仅记录 `SlotIndex`（1–9），索敌由独立策略器纯计算返回。
- **Boss 三阶段衔接**：Boss 同样作为 `CharacterBase` 实体，监听 `CurrentHp / MaxHp` 比例触发阶段流转。
