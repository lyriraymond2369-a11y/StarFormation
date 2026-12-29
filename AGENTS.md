# AGENTS.md — StarFormation 项目冷启动入口

> 新对话冷启动说明：开工前先读本文件 + 当前任务对应的 `docs/tasks/Txx_*.md`。**无需**通读整份策划案或历史文档。

## 快捷导航（本地 + 云端超链接）
- **统一索引页**：[docs/CONTEXT_INDEX.md](./docs/CONTEXT_INDEX.md)
- **策划执行单（当前生效 v1.4）**：[本地版](./docs/design/GDD_策划执行单_v1.4.md) | [Google Doc](https://docs.google.com/document/d/1DERJ3S4u5PSMFtls3nJ8lQFYA4t8eZsOF7sjN_Osqas/edit?usp=drivesdk&ouid=114714893492191795830)
- **CharacterBase 设计任务包（MVP 定案 v1.2）**：[本地版](./docs/design/CharacterBase_设计任务包_v1.2.md) | [Google Doc](https://docs.google.com/document/d/1AqyQdpKPAxvFaZ6DJqW9iGbbdmuJZN0M2AlhLtIyPGQ/edit?usp=drivesdk&ouid=114714893492191795830)
- **MVP 开发计划与任务看板（v1.0）**：[本地版](./docs/design/MVP_开发计划与任务看板_v1.0.md) | [Google Doc](https://docs.google.com/document/d/1tmUIF53UgtNK8oXDrfYFWslp4_Ak9_n0yMl9hNJ4lk8/edit?usp=drivesdk&ouid=114714893492191795830)

## 项目硬性铁律
- **引擎与平台**：Unity `6000.3.18f1`，纯 PC 端游（16:10，1440×900 / 1920×1200）。
- **核心层纯净度**：`StarGrid.Core`（`Assets/Scripts/StarGrid.Core.asmdef`）必须保持 **`noEngineReferences: true`**，严禁引用 `UnityEngine`。
- **封装与接口化**：可变状态字段一律 `private`，外部统一面向接口（`ICharacterBase`、`IAttribute`、`IGameConfig`、`IGridFormation`、`ITargetSelector`）交互。
- **单一事实源**：开发期任务包与规则索引以本地 `docs/`（随 Git 管理）为准；大里程碑收口后同步更新 Google Docs 看板。

## 当前 Agent 分工
- **Antigravity（反重力）**：日常默认主闭环负责人。通过 `starformation-collab` MCP 独立完成代码/文档开发、编译检查、EditMode 测试验收、报错排查自修复（最多 3 次）、本地 `git commit` 及 `TASK_BOARD.md` 更新。
- **Unity AI Assistant（编辑器内）**：职责不变，负责资源导入、Prefab/场景节点挂载、UI 布局与 Inspector 接线及 Console 排查，不碰 `StarGrid.Core`。
- **WorkBuddy**：调整为**按需人工复核 / 专项补测**（不作为日常必经自动化节点；仅在用户明确指定时介入补充 EditMode 测试或复核验收）。原因：其桌面端内嵌的 `codebuddy-lite-wb.mjs` 为 headless lite bundle，不支持独立无头 CLI 鉴权，暂不通过脚本自动派单。

## 当前进度基线
- **T00** `CharacterBase` 与双接口契约：**已完成**
- **T01** `.asmdef` + `CharacterBase` EditMode 单测：**已完成**（`b058f4f`，71/71 通过）
- **T02** `GameConfig` 与 `GridFormation` 实现与验收：**已完成**（`83e5e8a` / `aab4164`，125/125 通过，4/4 变异捕获）
- **T03** 横排顺位索敌器 `ITargetSelector`：**已完成**（`390d573` / `0c5fe11` / `bd89a90`，166/166 通过，5/5 变异捕获）
- **T04** 战斗调度器与伤害结算管线 `BattlePipeline`：**已完成**（`475f2aa` / `bf3223e` / `b3dbac7`，213/213 通过，5/5 变异捕获）
- **T05** 3 关关卡流转与 Boss 三阶段机制：**已完成**（`6d221ce` / `db94d35` / `4cae8b6`，281/281 通过，5/5 变异捕获）
- **T06** 纯随机选精灵与 3 选 1 永久 Buff + 整局闭环文字回放：**已完成**（`7c682dd` / `abaaec3` / `940a15d`，371/371 通过，5/5 变异捕获，60 局冒烟胜率 78.3% / 0 死循环）
- **T06.5** 核心小修单（允许 0 伤害 + P3 过载拆耦）：**已完成**（`93840ce` / `9f28a78` / `8396d48`，376/376 通过，3/3 变异捕获，60 局冒烟胜率 80.0% / 0 死循环）
- **T06.6** 极简补丁（`UnlockFormation` + `Roster` 关间追加）：**已完成**（`06cb0cf` / `7ef0494`，383/383 通过，2/2 变异捕获）
- **T07** Canvas 极简几何发光 UI 薄壳（含 MP4 动态背景与 Axure 主界面布局）：**已完成**（`0622446` / `922870b` / `ca8f677`，433/433 通过）
- **T07.5** 九宫格统一为列主序（`GridCoord` + `CharacterBase.Row/Col` 对齐 UI/Axure 前中后排）：**已完成**（`a9aa563` / `7c5460e`，436/436 通过）
- **T08** 扩充 Buff 池（实际 18 项）与战斗可读性事件 + UI 表现：**已完成**（`0aba436` / `1974ed1` / `04d407f`，465/465 通过，5/5 变异捕获）
- **T08.5** 300 局数值平衡诊断报告（定位 80%→40% 根因：Stage 3 `DEF=14` 断崖 + 3 纯 SPD 陷阱 Buff）：**已完成**（`ba54c5b`，`docs/design/T08_Balance_Report.md`）
- **T09** 关卡/Boss/Buff 只读配置数据化（Schema v1 + JSON 往返）：**已完成**（`fd77528`，22 项单测）
- **T10** `GameSettings` 设置模型与 `Revive(int hp)` 复活语义契约：**已完成**（`16fce79`，50 项单测）
- **T08.6** 方案 3 数值微调 + `17→18` 过时注释修正：**已完成**（`1dc9602`，累计 **537/537 全绿**，60 局 **70.0%** / 300 局无闪避 **75.0%** / 300 局含 P2 闪避 **63.0%**）
- **T11** 标题主界面与设置页闭环（`startpage` + `settingpage` 接入 `GameSettings`）：**已完成**（`0665488`，**537/537 全绿**，8 张 Axure 线框全部落地）
- **T12–T17** 角色档案与关键词、独立伤害乘区、分层被动与悬停提示、设置/关卡扩展、Roguelike 节点地图与 UI：**已完成**（T17 `5c7ef54`，**661/661 全绿**，5/5 变异捕获）
- **T18** 星级分级（`RarityTier`）、开局/援军随机化与前排保底、Battle/Elite/Boss 分档奖励、`RelicCatalog` 与角色单点创建校验：**已完成**（`a920465`，**687/687 全绿**，5/5 变异捕获）
- **T18.1** 目录静态构造环修复、空起始布阵与护盾显示/事件透传：**已完成**（`8350fa0`，692/692 通过；T181 护盾管线用例已注入确定性随机源消除随机格挡抖动）
- **T18.2** 全路径必经 Event+Reward 保底、Reward 新节点与桥接奖励：**已完成**（`b7fc2bc`，**705/705 全绿**，3/3 变异捕获）
- **T19** 基础战斗表现反馈（掉血缓冲残影条、分类战斗飘字对象池、受击闪白基线防漂移、单位/棋盘轻度微震与倍速开关）：**已完成**（**713/713 全绿**，3/3 变异捕获）
- **T20** 每层 2–3 选 1 选关（`NextNodeChoiceGenerator` / `RunStepController`）+ 独立页面基座与互斥路由（`NextNodeChoice / Reward / Event / Shop / Rest`）+ 元素属性与【元素附着】地基：**已完成**（**726/726 全绿**，4/4 变异捕获）
- **T21** 元素反应系统（蒸发/融化/超导/超载/感电/绽放水雷/扩散/结晶）、【元素摆脱-N】、技能倍率解释窗与独立页字体修复：**已完成**（**747/747 全绿**，5/5 变异捕获）
- **T21.1** 元素反应精修（风/岩+草不反应、风/岩/冰不可直接附着、冻结与冰底联动、超载 4 邻格+攻击方自伤、完整大回合清空、【生命补给】/【生命恢复】拆分、反应递归与 `MaxReactionRecursionDepth=8` 上限）：**已完成**（**753/753 全绿**，5/5 变异捕获）
- **T22** 角色战斗属性可选覆写（暴击/防暴/格挡/破击/大招上限）：`CharacterDefinition -> UnitTemplate -> CharacterBase` 全链路透传、三层非法值校验、UI 属性摘要与悬停属性行一致性：**已完成**（**761/761 全绿**，3/3 变异捕获）
- **T23** 新增 10 项核心战斗词条与结算机制（连携 / 连携储备 / 连击 / 群攻 / 集中-全体/横向/纵向 / 点数储备 / 灵力枷锁 / 枷锁抵抗 / 固伤提升 / 固伤降低，词条总数 `41 -> 51`、效果定义 `24 -> 26`）：**已完成**（`T23NewKeywordsTests` 28 项，**789/789 全绿**，4/4 变异捕获；已修复多段攻击/连携击杀最后敌方时 `BattleEnded` 早于 `TurnEnded` 的事件顺序回归）
- **T23.1** 角色效果比对器 `CharacterKeywordAuditor`（纯 C# 零引擎依赖：【...】令牌三态分类、未知/非法参数令牌别名与编辑距离推荐、裸关键词掩码扫描、禁用符号 `U+25B6` 检测与 `FormatSummary()` 中文报告、`AuditCatalog` 批量审计）：**已完成**（`T231CharacterKeywordAuditorTests` 36 项，**825/825 全绿**，3/3 变异捕获；`FormatSummary()` 对禁用三角符号统一降级为 ASCII `>`）
- **T23.2** 角色专有词条契约 + 双层解释窗 + 审计器联动：`CharacterCustomKeyword` 只读值对象（Trim/非法字符/重名/与全局词条重名校验）、`CharacterDefinition/Profile` 全链路透传 `CustomKeywords`（含 `WithStats/WithRarity/WithElement`）、审计器新增 `RegisteredCustom` 并递归审计专有词条描述、主解释窗右侧自动专有词条卡（按序去重，普通词条维持二级浮窗，无专有词条自动隐藏）、角色创建模板 v2.2：**已完成**（`T232CharacterCustomKeywordsTests` 16 项，**841/841 全绿**，4/4 变异捕获）
- **下一步 → 人工 Play 复测 T23.2 后按下一阶段新构想推进**
- **T23.3** 新增【生命提升-X】与【格挡之力-X】（`KeywordCatalog` 总数 `51 -> 53`、审计器纳入 `RegisteredImplemented`、`ApplyHpBoostPercent` 同步提升 MaxHp/CurrentHp 且阵亡不复活、`ApplyBlockPower`/`ConsumeBlockPowerOnHit` 与有效格挡率 `[0,1]` 钳制、`BattlePipeline` 受击结算后立即解除）：**已完成**（`T233HpBoostAndBlockPowerTests` 15 项，**856/856 全绿**，2/2 变异捕获）
- **下一步 → 人工 Play 复测 T23.3 后按下一阶段新构想推进**

## 多 Agent 共享状态交接协议
- **日常默认协作模式**：日常任务默认由 **Antigravity**（或 Cursor）单人通过 `starformation-collab` MCP 一条龙完成（开发 → 编译与 EditMode 验收 → 自修复 → 本地提交 → 更新交接板）；WorkBuddy 改为按需人工复核/专项补测。
- **四阶段流水线状态机（`tools/relay_assistant.py` 编排）**：
  1. **`待软件测试`**：Antigravity 编码完成后写入（`next_owner: WorkBuddy`）；`relay_assistant.py` 先执行确定性硬约束检查，再自动提取变更代码与关联测试清单，调用本地 `qwen3:8b` 生成 WorkBuddy 测试交接单（剪贴板 + Toast，可选 `--write-handoff-note` 写入看板备注）。
  2. **`待Unity编译测试`**：WorkBuddy 完成软件测试后写入；`relay_assistant.py` 自动汇总测试结论并交接给 `Antigravity`（BatchMode 编译/EditMode 验收）或 `Unity AI Assistant`（涉及资源/场景/Prefab 接线）。
  3. **失败返工（`测试失败` / `编译失败` / `待修复`）**：任意阶段失败写入上述状态时，`relay_assistant.py` 自动提取 `Logs/editmode_test.log`（与 `get_last_ci_log` 同源）报错上下文与看板错误摘要，生成返工指令并将 `当前负责人` 指向 `Antigravity`。
  4. **纯确定性硬约束拦截（打回 `待处理`）**：仅当 `Assets/Scripts/StarGrid.Core.asmdef` 缺少 `"noEngineReferences": true` 或变更文本文件包含禁用字符 `U+25B6` 时，才自动打回 `待处理`（`next_owner: Antigravity`）；严禁 `qwen3:8b` 仅凭空泛的“检查点存在待确认项”打回任务（兼容历史 `待复核` 状态亦遵循同一确定性放行/拦截规则）。
- **Goal 模式验收规范**：优先通过 MCP 执行 `read_task_board()` → 编码/改文档 → `run_auto_ci(message="...", push=false)` → 若失败则 `get_last_ci_log(lines=80, only_errors=true)` 排查并修复（最多重试 **3 次**，仍未通过则标记为阻塞并交接）→ `update_task_board(...)`。未接入 MCP 时回退执行 `powershell -ExecutionPolicy Bypass -File .\auto_ci.ps1 -Message "<type>: <提交信息>"`。
- **Unity 接线交接条件**：仅当任务涉及 Unity 资源导入或场景/Prefab 接线时，才将 [TASK_BOARD.md](./TASK_BOARD.md) 的 `status` 设为 `待 Unity 接线`、`next_owner` 设为 `Unity AI Assistant`；其余纯代码/文档任务直接收口为 `已完成`。
- **开工先读**：先读取项目根目录的 [TASK_BOARD.md](./TASK_BOARD.md)（优先 `read_task_board()`），确认当前目标、负责人和上一个 Agent 的改动。
- **完工必写**：任务结束或卡住时，更新 [TASK_BOARD.md](./TASK_BOARD.md)（优先 `update_task_board(...)`）的【当前任务状态】，并在【交接记录】末尾追加：`改动文件`、`已完成事项`、`遗留问题/注意点`、`下一步建议负责人`。

## 本地 MCP 工具调用规范 (`starformation-collab`)

### 1. 工具清单与优先原则
已接入 `starformation-collab` MCP 的 Agent（如 Antigravity、Cursor 等），应优先通过以下 MCP 工具进行交接与验收，避免直接并发编辑 `TASK_BOARD.md` 或手动启动 Unity BatchMode：
- `read_task_board()`：开工前调用，读取 `TASK_BOARD.md` 获取当前任务目标、负责人与历史交接记录。
- `update_task_board(agent_name, status, next_owner, summary, changed_files="", notes="", task_goal="")`：完工、交接或阻塞时调用，自动加锁更新状态并追加带时间戳记录。
- `run_auto_ci(message, push=False, skip_lint=False, timeout_seconds=600)`：验收提交时调用，内置 `.auto_ci.lock` 防止多 Agent 并发冲突，默认 `push=false`（除非用户明确要求推送远端）。
- `get_last_ci_log(lines=80, only_errors=False)`：当 `run_auto_ci` 返回非 `0` 退出码时调用，建议先传 `only_errors=True` 快速定位报错上下文；若信息不足再传 `only_errors=False` 查看末尾完整日志。

### 2. 日常默认 MCP Goal 闭环顺序
日常任务默认由 **Antigravity**（或 Cursor）通过 `starformation-collab` MCP 独立走完：
1. `read_task_board()` 确认上下文与分工。
2. 完成代码/文档/配置修改。
3. 确认无 Unity 编辑器占用项目后，调用 `run_auto_ci(message="<type>: <简明提交信息>", push=false)`。
4. 若失败，调用 `get_last_ci_log(lines=80, only_errors=true)` 排查并修复后重试（最多 3 次）。
5. 无论成功或阻塞，最后必须调用 `update_task_board(...)` 写明改动文件、测试结果、遗留问题与下一步建议负责人：
   - 纯代码/文档任务验收通过后直接收口为 `已完成`；
   - 仅当涉及 Unity 资源导入或场景/Prefab 接线时，将 `status` 设为 `待 Unity 接线`、`next_owner` 设为 `Unity AI Assistant`。

### 3. 未接入 MCP 时的回退方案
未连接 `starformation-collab` 的 Agent（如当前尚未配置 MCP 的客户端），仍按原有约定直接读写 [TASK_BOARD.md](./TASK_BOARD.md) 并通过终端调用 `powershell -ExecutionPolicy Bypass -File .\auto_ci.ps1 -Message "<type>: <提交信息>"`。
