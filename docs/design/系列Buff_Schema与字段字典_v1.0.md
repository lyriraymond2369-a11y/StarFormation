# 系列 Buff Schema v2 与字段字典（T60 地基 / T62 8 系列扩充）

> 本文档定义 `StarGrid.Core.Buff` 中新版 **系列共鸣 Buff（Schema v2）** 的枚举契约、JSON 字段规范、硬校验规则与共鸣/融合计算工具说明。T62 已清空 `Assets/Resources/Data/Buffs/` 下的旧版 18 份 `schemaVersion: 1` Buff 资产并启用空池安全降级，同时解析器保持对 `schemaVersion: 1` 的内存向下兼容。

## 1. 核心枚举（展示解耦，JSON 严禁数字下标）

所有枚举本身**不绑定中文显示名、色值或图标路径**；JSON 中必须按枚举名字符串存储，加载器严格拒绝纯数字字符串与 `None`。

### 1.1 `BuffSeries`（8 大系列流派）
| 枚举值 | 数值 | 规划对应系列（仅文档语义，不写死在枚举内） | 说明 |
| --- | --- | --- | --- |
| `None` | 0 | 无 | 仅默认兜底，配置加载硬拦截 |
| `Collapse` | 1 | 坍缩（融化 / 蒸发爆发） | 合法系列 |
| `Corrosion` | 2 | 蚀变（负面效果流） | 合法系列 |
| `FrostMirror` | 3 | 霜镜（冻结 / 时序控制） | 合法系列 |
| `Bastion` | 4 | 壁垒（护盾 / 晶化反制） | 合法系列 |
| `OrbitShift` | 5 | 变轨（回合获取 / 插队） | 合法系列 |
| `Resonance` | 6 | 谐振（扩散 / 元素反应连锁） | 合法系列（T62 新增） |
| `TwinStar` | 7 | 连星（连携 / 连击） | 合法系列（T62 新增） |
| `Starfall` | 8 | 星雨（群攻 / 多目标覆盖） | 合法系列（T62 新增） |

### 1.2 `BuffTier`（阶位）
| 枚举值 | 数值 | 说明 |
| --- | --- | --- |
| `None` | 0 | 仅旧版 v1 兼容兜底；v2 加载硬拦截 |
| `Star1` | 1 | 常规 1★ 系列 Buff |
| `Star2` | 2 | 常规 2★ 系列 Buff |
| `Star3Event` | 3 | 事件/商店独立 3★（必须 `sourceChannel == Event` 且总系列点数 `== 2`，每系列 1 张） |
| `FusionEx` | 4 | 商店融合产出 EX（必须 `sourceChannel == ShopFusion`、不进常规池且含 `sourceBuffIds`，每系列 2 张） |

> 3★ 渠道配比约定（T64）：每系列 3★ 含 **1 张事件/商店独立获取**（`Star3Event`，附带负面代价） + **2 张商店融合**（`FusionEx`，不带负面代价，由两张同系 2★ 融合继承 `1+1=2` 点）。

### 1.3 `BuffSourceChannel`（来源渠道）
| 枚举值 | 数值 | 说明 |
| --- | --- | --- |
| `None` | 0 | 仅旧版 v1 兼容兜底；v2 加载硬拦截 |
| `StandardPool` | 1 | 常规随机池（1★ / 2★） |
| `Event` | 2 | 事件专属产出（如 `Star3Event`） |
| `ShopFusion` | 3 | 商店融合产出（仅 `FusionEx`） |

## 2. Schema v2 JSON 字段字典

样板目录：`Assets/Resources/Data/BuffSeriesTemplates/`（与 `Assets/Resources/Data/Buffs/` 分离，避免被旧版 `UnityJsonBuffCatalogProvider` 自动全量扫描）。

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `schemaVersion` | `int` | 是 | 必须为 `2`（不匹配即硬拦截） |
| `id` | `string` | 是 | 全局唯一 Buff ID，不可为空、不可重复、禁 `U+25B6` |
| `displayName` | `string` | 否 | 可选展示名占位（展示解耦，默认空串），禁 `U+25B6` |
| `description` | `string` | 否 | 词条驱动效果描述，禁 `U+25B6` |
| `drawbackDescription` | `string` | 否 | 事件 3★ 可选代价文案占位，禁 `U+25B6` |
| `seriesPoints` | `Array<{series, points}>` | 是 | 非空数组；`series` 须为合法非 `None` 字符串且同 Buff 内不可重复；`points` 须为正整数 `> 0` |
| `tier` | `string` | 是 | `Star1` / `Star2` / `Star3Event` / `FusionEx` |
| `sourceChannel` | `string` | 是 | `StandardPool` / `Event` / `ShopFusion` |
| `allowInStandardPool` | `bool` | 否 | 缺省按 `sourceChannel == StandardPool` 推导；`Event` 与 `FusionEx` 强制为 `false` |
| `sourceBuffIds` | `string[]` | EX 必填 | `FusionEx` 须提供至少 2 个非空、不重复且不自引用的来源 Buff ID |
| `maxStacks` | `int` | 否 | 默认 `1`，须 `>= 1` |
| `triggerEffects` | `RelicEffectEntry[]` | 否 | 复用既有的词条驱动触发结构（`effectId` / `trigger` / `targetScope` / `effectType` / `keywordToken` / `value` / `duration` / `extraParams` / 回合与频次限制），禁止使用裸 `passiveStatBonus` |
| `costEffects` | `RelicEffectEntry[]` | 否 | 事件 3★ 可选结构化代价效果占位，复用 `RelicEffectEntry` 结构 |

## 3. Loader 硬校验清单（`BuffDatabaseJsonLoader`）

使用 `ParseSeriesBuffDefinition` / `TryParseSeriesBuffDefinition` / `LoadSeriesBuffsFromNamedJsonTexts` / `LoadSeriesBuffsFromDirectory` 加载时，以下情况直接抛出 `BuffDataValidationException`（携带 `SourceName` 与 `FieldPath`）：

1. `schemaVersion` 缺失或 `!= 2`。
2. `id` 为空、空白或同批/同目录重复。
3. `seriesPoints` 为空、`series` 为 `None`/数字下标/未知拼写、`points <= 0` 或存在重复 `series`。
4. `tier` 或 `sourceChannel` 为 `None`/数字下标/未知拼写。
5. `Star3Event` 的 `sourceChannel != Event`，或系列总点数 `!= 2`，或 `allowInStandardPool == true`。
6. `FusionEx` 的 `sourceChannel != ShopFusion`，或 `allowInStandardPool == true`，或缺少 `sourceBuffIds`（不足 2 个有效不同来源 ID / 含自引用）。
7. 包含裸属性字段 `passiveStatBonus`。
8. 任意文本、ID 或参数字段包含禁用字符 `U+25B6`。

## 4. 共鸣统计与融合点数继承（`BuffResonanceCalculator`）

- `CalculateSeriesPoints(IEnumerable<BuffDefinition> buffs)`：汇总当前持有 Buff 列表中全部 8 个合法 `BuffSeries` 的总点数（未持有系为 `0`，自动忽略 null 与旧版 v1 Buff）。
- `MergeSeriesPoints(a, b)`：商店融合时无损继承双方点数——同系相加（如 `1+1=2`、`2+1=3`），异系完整保留，结果按 `BuffSeries` 枚举顺序稳定输出。
