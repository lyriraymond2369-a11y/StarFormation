# StarFormation 任务交接板 (TASK_BOARD.md)

> 规则：任意 Agent 开始工作前先读本文件；结束后更新【当前任务状态】并在【交接记录】末尾追加一条记录。

## 当前任务状态
- **任务目标**：（待填写）
- **当前负责人**：无
- **状态**：空闲（可选：开发中 / 待 Unity 接线 / 待验收 / 阻塞 / 已完成）
- **验收命令**：`powershell -ExecutionPolicy Bypass -File .\auto_ci.ps1 -Message "<type>: <提交信息>"`

## 交接记录（按时间顺序追加）
- **[初始化]**：交接板已创建。协作流程：Antigravity（核心代码/管线）→ Unity AI Assistant（资源导入/场景接线）→ WorkBuddy（测试验收与 `auto_ci.ps1` 提交）。
