"""StarFormation local multi-agent collaboration MCP Server."""

from __future__ import annotations

import contextlib
import errno
import json
import os
import re
import subprocess
import time
from datetime import datetime
from pathlib import Path
from typing import Iterator

from fastmcp import FastMCP

DEFAULT_PROJECT_ROOT = r"E:\UnityProjects\StarFormation"
PROJECT_ROOT = Path(os.environ.get("STARFORMATION_ROOT") or DEFAULT_PROJECT_ROOT)
TASK_BOARD_FILE = PROJECT_ROOT / "TASK_BOARD.md"
TASK_BOARD_LOCK = PROJECT_ROOT / ".task_board.lock"
AUTO_CI_LOCK = PROJECT_ROOT / ".auto_ci.lock"
AUTO_CI_SCRIPT = PROJECT_ROOT / "auto_ci.ps1"
EDITMODE_TEST_LOG = PROJECT_ROOT / "Logs" / "editmode_test.log"

_ERROR_LOG_PATTERN = re.compile(
    r"(error\s+cs|exception|failed|\bfail\b|assertion|error:)",
    re.IGNORECASE,
)

mcp = FastMCP("StarFormation-Collab")


@contextlib.contextmanager
def file_lock(
    lock_path: Path,
    stale_seconds: int = 120,
    wait_seconds: float = 5.0,
    poll_interval: float = 0.2,
) -> Iterator[None]:
    """Cross-process file lock using atomic O_CREAT | O_EXCL creation."""
    lock_path = Path(lock_path)
    lock_path.parent.mkdir(parents=True, exist_ok=True)
    deadline = time.monotonic() + max(wait_seconds, 0.0)
    acquired = False

    while True:
        try:
            fd = os.open(
                str(lock_path),
                os.O_CREAT | os.O_EXCL | os.O_WRONLY,
            )
            try:
                payload = f"pid={os.getpid()}\ntimestamp={datetime.now().isoformat()}\n"
                os.write(fd, payload.encode("utf-8"))
            finally:
                os.close(fd)
            acquired = True
            break
        except OSError as exc:
            if exc.errno != errno.EEXIST:
                raise

            # Clean up stale lock if it has exceeded stale_seconds
            try:
                mtime = lock_path.stat().st_mtime
                if (time.time() - mtime) >= stale_seconds:
                    lock_path.unlink(missing_ok=True)
                    continue
            except FileNotFoundError:
                continue

            if time.monotonic() >= deadline:
                raise TimeoutError(
                    f"无法获取锁文件 {lock_path}（已有其他进程占用，超过 {wait_seconds:.1f}s 未释放）。"
                ) from exc
            time.sleep(poll_interval)

    try:
        yield
    finally:
        if acquired:
            try:
                lock_path.unlink(missing_ok=True)
            except OSError:
                pass


def _decode_bytes(data: bytes | None) -> str:
    if not data:
        return ""
    for encoding in ("utf-8", "gbk"):
        try:
            return data.decode(encoding)
        except UnicodeDecodeError:
            continue
    return data.decode("utf-8", errors="replace")


def _tail_lines(text: str, max_lines: int) -> str:
    if not text:
        return ""
    lines = text.splitlines()
    return "\n".join(lines[-max_lines:])


def _default_task_board_template() -> str:
    return (
        "# StarFormation 任务交接板 (TASK_BOARD.md)\n\n"
        "> 规则：任意 Agent 开始工作前先读本文件；结束后更新【当前任务状态】并在【交接记录】末尾追加一条记录。\n\n"
        "## 当前任务状态\n"
        "- **任务目标**：（待填写）\n"
        "- **当前负责人**：无\n"
        "- **状态**：空闲（可选：开发中 / 待 Unity 接线 / 待验收 / 阻塞 / 已完成）\n"
        '- **验收命令**：`powershell -ExecutionPolicy Bypass -File .\\auto_ci.ps1 -Message "<type>: <提交信息>"`\n\n'
        "## 交接记录（按时间顺序追加）\n"
        "- **[初始化]**：交接板已创建。协作流程：Antigravity（核心代码/管线）→ Unity AI Assistant（资源导入/场景接线）→ WorkBuddy（测试验收与 `auto_ci.ps1` 提交）。\n"
    )


def _replace_status_field(content: str, field_name: str, new_value: str) -> str:
    pattern = rf"(?m)^(-\s*\*\*{re.escape(field_name)}\*\*：).*$"
    replacement = rf"\g<1>{new_value}"
    updated, count = re.subn(pattern, replacement, content, count=1)
    if count > 0:
        return updated
    return content


@mcp.tool()
def read_task_board() -> str:
    """读取项目根目录的 TASK_BOARD.md 内容。"""
    if not TASK_BOARD_FILE.is_file():
        return f"未找到任务交接板：{TASK_BOARD_FILE}"
    return TASK_BOARD_FILE.read_text(encoding="utf-8")


@mcp.tool()
def update_task_board(
    agent_name: str,
    status: str,
    next_owner: str,
    summary: str,
    changed_files: str = "",
    notes: str = "",
    task_goal: str = "",
) -> str:
    """加锁更新 TASK_BOARD.md 的【当前任务状态】并在【交接记录】末尾追加带时间戳的新条目。"""
    with file_lock(TASK_BOARD_LOCK, stale_seconds=60, wait_seconds=5.0):
        if TASK_BOARD_FILE.is_file():
            content = TASK_BOARD_FILE.read_text(encoding="utf-8")
        else:
            content = _default_task_board_template()

        if task_goal.strip():
            content = _replace_status_field(content, "任务目标", task_goal.strip())
        content = _replace_status_field(content, "当前负责人", next_owner.strip())
        content = _replace_status_field(content, "状态", status.strip())

        timestamp = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        files_text = changed_files.strip() or "无"
        notes_text = notes.strip() or "无"

        entry = (
            f"- **[{timestamp}] {agent_name.strip()}**（状态：{status.strip()} | 下一步：{next_owner.strip()}）：\n"
            f"  - 已完成事项：{summary.strip()}\n"
            f"  - 改动文件：{files_text}\n"
            f"  - 遗留问题/注意点：{notes_text}\n"
        )

        if not content.endswith("\n"):
            content += "\n"
        if "## 交接记录" not in content:
            content += "\n## 交接记录（按时间顺序追加）\n"
        content += entry

        TASK_BOARD_FILE.write_text(content, encoding="utf-8")

    return (
        f"已更新 {TASK_BOARD_FILE}\n"
        f"- 操作人: {agent_name}\n"
        f"- 状态: {status}\n"
        f"- 下一步负责人: {next_owner}\n"
        f"- 时间戳: {timestamp}"
    )


@mcp.tool()
def run_auto_ci(
    message: str,
    push: bool = False,
    skip_lint: bool = False,
    timeout_seconds: int = 600,
) -> str:
    """加锁执行 auto_ci.ps1 自动化流水线，返回退出码及关键日志尾部。"""
    if not message or not message.strip():
        return json.dumps(
            {
                "exit_code": -1,
                "error": "参数 message 不能为空。",
                "stdout_tail": "",
                "stderr_tail": "",
            },
            ensure_ascii=False,
            indent=2,
        )

    if not AUTO_CI_SCRIPT.is_file():
        return json.dumps(
            {
                "exit_code": -1,
                "error": f"未找到脚本：{AUTO_CI_SCRIPT}",
                "stdout_tail": "",
                "stderr_tail": "",
            },
            ensure_ascii=False,
            indent=2,
        )

    stale_seconds = max(int(timeout_seconds) + 60, 660)
    cmd = [
        "powershell",
        "-ExecutionPolicy",
        "Bypass",
        "-File",
        str(AUTO_CI_SCRIPT),
        "-Message",
        message.strip(),
    ]
    if push:
        cmd.append("-Push")
    if skip_lint:
        cmd.append("-SkipLint")

    with file_lock(AUTO_CI_LOCK, stale_seconds=stale_seconds, wait_seconds=5.0):
        try:
            proc = subprocess.run(
                cmd,
                cwd=str(PROJECT_ROOT),
                capture_output=True,
                timeout=timeout_seconds,
                check=False,
            )
            stdout_text = _decode_bytes(proc.stdout)
            stderr_text = _decode_bytes(proc.stderr)
            result = {
                "exit_code": proc.returncode,
                "stdout_tail": _tail_lines(stdout_text, 40),
                "stderr_tail": _tail_lines(stderr_text, 20),
            }
        except subprocess.TimeoutExpired as exc:
            stdout_text = _decode_bytes(exc.stdout if isinstance(exc.stdout, bytes) else None)
            stderr_text = _decode_bytes(exc.stderr if isinstance(exc.stderr, bytes) else None)
            result = {
                "exit_code": -1,
                "error": f"auto_ci.ps1 执行超时（>{timeout_seconds}s）。",
                "stdout_tail": _tail_lines(stdout_text, 40),
                "stderr_tail": _tail_lines(stderr_text, 20),
            }

    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_last_ci_log(lines: int = 80, only_errors: bool = False) -> str:
    """读取最近一次 EditMode CI 测试日志（Logs/editmode_test.log），支持末尾截取与错误关键词筛选。"""
    if not EDITMODE_TEST_LOG.is_file():
        return (
            f"未找到日志文件：{EDITMODE_TEST_LOG}\n"
            "请先运行一次 run_auto_ci 以生成 Logs/editmode_test.log。"
        )

    safe_lines = max(1, min(int(lines), 500))
    stat = EDITMODE_TEST_LOG.stat()
    mtime_str = datetime.fromtimestamp(stat.st_mtime).strftime("%Y-%m-%d %H:%M:%S")

    content = EDITMODE_TEST_LOG.read_text(encoding="utf-8", errors="replace")
    all_lines = content.splitlines()
    total_lines = len(all_lines)

    header_lines = [
        f"日志文件: {EDITMODE_TEST_LOG}",
        f"最后修改时间: {mtime_str}",
        f"总行数: {total_lines}",
    ]

    if not all_lines:
        header_lines.append("说明: 日志文件为空。")
        return "\n".join(header_lines)

    if only_errors:
        match_indices = [
            idx for idx, line in enumerate(all_lines) if _ERROR_LOG_PATTERN.search(line)
        ]
        if match_indices:
            context_before = 2
            context_after = 3
            ranges: list[tuple[int, int]] = []
            for idx in match_indices:
                start = max(0, idx - context_before)
                end = min(total_lines - 1, idx + context_after)
                if ranges and start <= ranges[-1][1] + 1:
                    ranges[-1] = (ranges[-1][0], max(ranges[-1][1], end))
                else:
                    ranges.append((start, end))

            extracted: list[str] = []
            for range_idx, (start, end) in enumerate(ranges):
                if range_idx > 0:
                    extracted.append("---")
                for line_idx in range(start, end + 1):
                    extracted.append(f"L{line_idx + 1}: {all_lines[line_idx]}")

            truncated = len(extracted) > safe_lines
            display_lines = extracted[-safe_lines:] if truncated else extracted
            mode_note = (
                f"模式: 仅错误筛选（命中 {len(match_indices)} 行，含上下文共 {len(extracted)} 行"
                + (f"，已截取末尾 {safe_lines} 行" if truncated else "")
                + "）"
            )
            header_lines.append(mode_note)
            return "\n".join(header_lines) + "\n\n" + "\n".join(display_lines)

        tail = all_lines[-safe_lines:]
        header_lines.append(
            f"模式: 仅错误筛选（未匹配到常见错误关键词，已回退返回末尾 {len(tail)} 行）"
        )
        return "\n".join(header_lines) + "\n\n" + "\n".join(tail)

    tail = all_lines[-safe_lines:]
    header_lines.append(f"模式: 末尾 {len(tail)} 行")
    return "\n".join(header_lines) + "\n\n" + "\n".join(tail)


if __name__ == "__main__":
    mcp.run()
