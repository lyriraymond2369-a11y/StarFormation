#!/usr/bin/env python3
"""Local AI 4-stage pipeline relay & deterministic guardrail assistant for StarFormation.

Pipeline State Machine (watching TASK_BOARD.md):
1. `待软件测试` (written by Antigravity after coding):
   - Runs deterministic hard-constraint checks first (StarGrid.Core.asmdef
     noEngineReferences=true & zero U+25B6 in changed files). Violating either
     immediately rejects to `待处理` -> `Antigravity`.
   - Extracts changed code file list + related test file list from git diff/HEAD
     and TASK_BOARD.md.
   - Calls local Ollama (default: qwen3:8b) to distill a structured handoff for
     WorkBuddy, copies to clipboard, sends Windows Toast, and optionally writes
     a concise remark back to TASK_BOARD.md (--write-handoff-note).
2. `待Unity编译测试` (written by WorkBuddy after software testing):
   - Runs deterministic hard-constraint checks first.
   - Aggregates test conclusions and hands off to Antigravity (BatchMode compile
     / EditMode CI) or Unity AI Assistant (when editor/scene/asset wiring is needed).
3. Failure stages (`测试失败` / `编译失败` / `待修复`):
   - Extracts recent error logs from Logs/editmode_test.log (same source as MCP
     get_last_ci_log) and TASK_BOARD.md latest error summary.
   - Generates a concrete rework order, points `当前负责人` / next_owner to
     `Antigravity` in TASK_BOARD.md, copies to clipboard, and sends Toast.
4. Deterministic hard-constraint guardrail & legacy `待复核` compatibility:
   - Auto-rejection to `待处理` is strictly deterministic: ONLY triggered when
     StarGrid.Core.asmdef lacks `"noEngineReferences": true` or changed text
     files contain U+25B6.
   - qwen3:8b is forbidden from rejecting tasks based on vague claims such as
     "检查点存在待确认项".
"""

from __future__ import annotations

import argparse
import contextlib
import errno
import hashlib
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from typing import Iterator
from xml.sax.saxutils import escape as xml_escape

PROJECT_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_BOARD_PATH = PROJECT_ROOT / "TASK_BOARD.md"
DEFAULT_LOCK_PATH = PROJECT_ROOT / ".task_board.lock"
CORE_ASMDEF_REL_PATH = Path("Assets") / "Scripts" / "StarGrid.Core.asmdef"
EDITMODE_TEST_LOG_REL_PATH = Path("Logs") / "editmode_test.log"
DEFAULT_MODEL = "qwen3:8b"
DEFAULT_OLLAMA_URL = "http://localhost:11434/api/chat"
DEFAULT_INTERVAL = 3.0
DEFAULT_DEBOUNCE = 2.0
DEFAULT_TIMEOUT = 120
MAX_BOARD_CHARS = 8000
MAX_CONTEXT_CHARS = 4000
MAX_FILE_LIST_ITEMS = 30
FORBIDDEN_CHAR = "\u25b6"
FORBIDDEN_CHAR_LABEL = "U+25B6"

STATUS_AWAITING_SOFTWARE_TEST = "待软件测试"
STATUS_AWAITING_UNITY_CI = "待Unity编译测试"
STATUS_FAILURE_SET = frozenset({"测试失败", "编译失败", "待修复"})
STATUS_LEGACY_REVIEW = "待复核"
STATUS_REJECTED = "待处理"
STATUS_APPROVED = "复核通过"

DEFAULT_REVIEW_OWNERS = frozenset({"workbuddy", "localreviewer"})
RELAY_AGENT_PREFIX = "RelayAssistant"

ERROR_LOG_PATTERN = re.compile(
    r"(error\s+cs|exception|failed|\bfail\b|assertion|error:)",
    re.IGNORECASE,
)

BINARY_EXTENSIONS = frozenset(
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".gif",
        ".bmp",
        ".webp",
        ".ico",
        ".psd",
        ".mp4",
        ".mp3",
        ".wav",
        ".ogg",
        ".ttf",
        ".otf",
        ".woff",
        ".woff2",
        ".dll",
        ".exe",
        ".pdb",
        ".zip",
        ".7z",
        ".pdf",
        ".asset",
    }
)

CODE_EXTENSIONS = frozenset(
    {
        ".cs",
        ".py",
        ".ps1",
        ".asmdef",
        ".json",
        ".shader",
        ".hlsl",
        ".uxml",
        ".uss",
        ".md",
    }
)

UNITY_EDITOR_HINTS = (
    "unity ai assistant",
    "待 unity 接线",
    "场景接线",
    "prefab",
    "inspector",
    "资源导入",
    "挂脚本",
)

RELAY_SYSTEM_PROMPT = """你是 StarFormation 项目的交接传话助手。
请阅读用户提供的 TASK_BOARD.md 内容，判断下一步最合适的负责人，并直接生成一段可直接复制发给该 Agent 的中文交接口令。

严格要求：
1. 必须以【当前任务状态】和【交接记录】的最后一条最新记录为准（不要被历史初始化说明误导）。
2. 四阶段流水线状态语义：
   - 待软件测试 -> 下一步负责人：WorkBuddy
   - 待Unity编译测试 -> 下一步负责人：Antigravity（若涉及资源/场景/Prefab 接线则为 Unity AI Assistant）
   - 测试失败 / 编译失败 / 待修复 / 待处理 -> 下一步负责人：Antigravity
   - 已完成 / 复核通过（且负责人为 无 或 User）-> 下一步负责人：无需介入
3. 下一步负责人只能从以下四者中选一：Antigravity / Unity AI Assistant / WorkBuddy / 无需介入。
4. 严禁在输出中使用 U+25B6 符号。
5. 必须严格输出如下两行格式，不要输出任何额外解释、寒暄、Markdown 代码块或前后废话：
【下一步负责人】：<Antigravity | Unity AI Assistant | WorkBuddy | 无需介入>
【交接口令】：<不超过150字的中文指令，若无需介入则简要说明当前已完成/待人工决定下一任务>"""

SOFTWARE_TEST_SYSTEM_PROMPT = """你是 StarFormation 项目的四阶段流水线编排助手。
当前处于阶段 1【待软件测试】：Antigravity 已完成编码，硬约束已通过程序确定性校验，现在需要将任务交接给 WorkBuddy 执行软件测试与代码核对。

严格要求：
1. 只能基于提供的 TASK_BOARD.md、变更代码文件清单与关联测试文件清单提炼，禁止臆造未出现的文件或问题。
2. 严禁打回任务，也不要说“检查点存在待确认项”。
3. 严禁在输出中使用 U+25B6 符号。
4. 按以下简洁中文结构输出（不要输出 Markdown 代码块围栏或多余寒暄）：
【下一步负责人】：WorkBuddy
【阶段】：待软件测试
【测试目标】：<一句话概括本次需要验证的核心改动>
【变更代码文件】：<列出关键变更代码路径，逗号分隔>
【关联测试文件】：<列出关联测试文件路径，若无可写“暂无自动匹配测试文件，请按变更范围补充核对”>
【测试重点】：<2~3 条简明验证项，分号分隔>
【回传要求】：测试通过请将 TASK_BOARD.md 状态更新为“待Unity编译测试”（下一步：Antigravity，若需场景/资源接线则写 Unity AI Assistant）；发现问题请更新为“测试失败”并写明报错摘要。"""

UNITY_CI_SYSTEM_PROMPT = """你是 StarFormation 项目的四阶段流水线编排助手。
当前处于阶段 2【待Unity编译测试】：WorkBuddy 已完成软件测试，硬约束已通过程序确定性校验，现在需要将测试结论汇总并交接给目标负责人执行 Unity BatchMode 编译/EditMode 验收（或编辑器内接线）。

严格要求：
1. 只能基于提供的 TASK_BOARD.md、WorkBuddy 测试结论与变更文件提炼，禁止臆造。
2. 严禁打回任务，也不要说“检查点存在待确认项”。
3. 严禁在输出中使用 U+25B6 符号。
4. 按以下简洁中文结构输出（不要输出 Markdown 代码块围栏或多余寒暄）：
【下一步负责人】：<沿用提供的目标负责人：Antigravity 或 Unity AI Assistant>
【阶段】：待Unity编译测试
【软件测试结论汇总】：<不超过100字汇总 WorkBuddy 的测试结论与注意点>
【变更与测试文件】：<列出关键文件>
【执行指令】：<明确建议执行 run_auto_ci / Unity BatchMode EditMode 测试或编辑器接线；若编译或测试失败请将状态置为“编译失败”或“测试失败”>"""

FAILURE_REWORK_SYSTEM_PROMPT = """你是 StarFormation 项目的四阶段流水线故障返工助手。
当前流水线处于失败阶段（测试失败 / 编译失败 / 待修复），需要结合最近 CI 报错日志与 TASK_BOARD.md 摘要，生成发给 Antigravity 的明确“返工指令”。

严格要求：
1. 必须引用提供的具体报错日志或 TASK_BOARD.md 中的具体错误摘要作为依据；若日志未命中具体错误，则如实转述看板中的失败描述，严禁编造报错。
2. 下一步负责人固定为 Antigravity。
3. 严禁在输出中使用 U+25B6 符号。
4. 按以下简洁中文结构输出（不要输出 Markdown 代码块围栏或多余寒暄）：
【下一步负责人】：Antigravity
【失败阶段】：<测试失败 / 编译失败 / 待修复>
【关键报错证据】：<提炼不超过180字的具体报错行/失败用例/异常摘要>
【涉及文件】：<列出相关变更或报错文件>
【返工指令】：<不超过150字的明确修复与回归验证步骤，修复后请更新 TASK_BOARD.md 进入下一阶段>"""

REVIEW_SYSTEM_PROMPT = """你是 StarFormation 项目的本地轻量复核摘要助手（LocalReviewer）。
硬约束（StarGrid.Core.asmdef 的 noEngineReferences=true 与零 U+25B6 字符）已由程序确定性检查全部通过。
你的职责仅是提炼客观的检查点核对摘要与非阻塞提示，**禁止**以“检查点存在待确认项”等空泛理由打回任务。

严格要求：
1. 严禁在输出中使用 U+25B6 符号。
2. 必须仅输出一个合法 JSON 对象（不要包含 Markdown 代码块围栏或额外说明），字段如下：
{
  "checkpoints_summary": "不超过80字的中文检查点核对摘要",
  "risks": ["可选的非阻塞提醒1（无则写“无明显阻塞风险”）"],
  "summary": "不超过100字的中文复核总结"
}"""


@dataclass(frozen=True)
class BoardState:
    task_goal: str
    current_owner: str
    status: str
    latest_agent: str
    latest_status: str
    latest_next_owner: str
    latest_summary: str = ""
    latest_changed_files: str = ""
    latest_notes: str = ""
    latest_entry_raw: str = ""


@dataclass(frozen=True)
class HardConstraintResult:
    no_engine_ok: bool
    no_engine_detail: str
    no_forbidden_char_ok: bool
    no_forbidden_char_detail: str
    offending_files: tuple[str, ...] = ()

    @property
    def all_ok(self) -> bool:
        return self.no_engine_ok and self.no_forbidden_char_ok

    @property
    def summary_text(self) -> str:
        return f"{self.no_engine_detail}；{self.no_forbidden_char_detail}"


@dataclass(frozen=True)
class FileChangeContext:
    changed_code_files: list[str]
    related_test_files: list[str]
    all_changed_files: list[str]


@dataclass(frozen=True)
class ReviewResult:
    verdict: str  # "PASS" or "NEEDS_WORK"
    checkpoints_passed: bool
    checkpoints_summary: str
    hard_constraints_ok: bool
    hard_constraints_summary: str
    risks: list[str]
    summary: str

    @property
    def target_status(self) -> str:
        return STATUS_APPROVED if self.verdict == "PASS" else STATUS_REJECTED

    @property
    def target_next_owner(self) -> str:
        return "User" if self.verdict == "PASS" else "Antigravity"


@contextlib.contextmanager
def file_lock(
    lock_path: Path,
    stale_seconds: int = 60,
    wait_seconds: float = 5.0,
    poll_interval: float = 0.2,
) -> Iterator[None]:
    """Cross-process file lock compatible with tools/mcp/starformation_mcp.py."""
    lock_path = Path(lock_path)
    lock_path.parent.mkdir(parents=True, exist_ok=True)
    deadline = time.monotonic() + max(wait_seconds, 0.0)
    acquired = False

    while True:
        try:
            fd = os.open(str(lock_path), os.O_CREAT | os.O_EXCL | os.O_WRONLY)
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
            try:
                mtime = lock_path.stat().st_mtime
                if (time.time() - mtime) >= stale_seconds:
                    lock_path.unlink(missing_ok=True)
                    continue
            except FileNotFoundError:
                continue

            if time.monotonic() >= deadline:
                raise TimeoutError(
                    f"无法获取锁文件 {lock_path}（超过 {wait_seconds:.1f}s 未释放）。"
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


def _truncate_board(board_text: str, max_chars: int = MAX_BOARD_CHARS) -> str:
    text = board_text.strip()
    if len(text) > max_chars:
        head = text[:2000]
        tail = text[-(max_chars - 2000) :]
        text = f"{head}\n\n...（中间历史记录已省略）...\n\n{tail}"
    return text


def _truncate_text(text: str, max_chars: int = MAX_CONTEXT_CHARS) -> str:
    cleaned = text.strip()
    if len(cleaned) <= max_chars:
        return cleaned
    return cleaned[:max_chars] + "\n...（已截断）"


def strip_think_tags(text: str) -> str:
    """Remove <think>...</think> reasoning blocks if present."""
    cleaned = re.sub(r"<think>.*?</think>", "", text, flags=re.DOTALL | re.IGNORECASE)
    cleaned = re.sub(r"<think>.*$", "", cleaned, flags=re.DOTALL | re.IGNORECASE)
    return cleaned.strip()


def sanitize_forbidden_chars(text: str) -> str:
    """Ensure output never contains forbidden U+25B6 symbol."""
    return text.replace(FORBIDDEN_CHAR, ">")


def parse_board_state(board_text: str) -> BoardState:
    """Extract current status header and latest handoff metadata from TASK_BOARD.md."""

    def extract_field(field_name: str) -> str:
        match = re.search(
            rf"(?m)^-\s*\*\*{re.escape(field_name)}\*\*：\s*(.+?)\s*$",
            board_text,
        )
        return match.group(1).strip() if match else ""

    task_goal = extract_field("任务目标")
    current_owner = extract_field("当前负责人")
    status = extract_field("状态")

    entry_pattern = re.compile(
        r"(?m)^-\s*\*\*\[[^\]]+\]\s*([^*]+?)\*\*（状态：([^|）]+?)\s*\|\s*下一步：([^）]+?)）："
    )
    matches = list(entry_pattern.finditer(board_text))
    if matches:
        last = matches[-1]
        latest_agent = last.group(1).strip()
        latest_status = last.group(2).strip()
        latest_next_owner = last.group(3).strip()
        latest_entry_raw = board_text[last.start() :].strip()

        def extract_sub_field(label: str) -> str:
            sub = re.search(
                rf"(?m)^\s*-\s*{re.escape(label)}：\s*(.+?)\s*$",
                latest_entry_raw,
            )
            return sub.group(1).strip() if sub else ""

        latest_summary = extract_sub_field("已完成事项")
        latest_changed_files = extract_sub_field("改动文件")
        latest_notes = extract_sub_field("遗留问题/注意点")
    else:
        latest_agent = ""
        latest_status = ""
        latest_next_owner = ""
        latest_summary = ""
        latest_changed_files = ""
        latest_notes = ""
        latest_entry_raw = ""

    return BoardState(
        task_goal=task_goal,
        current_owner=current_owner,
        status=status,
        latest_agent=latest_agent,
        latest_status=latest_status,
        latest_next_owner=latest_next_owner,
        latest_summary=latest_summary,
        latest_changed_files=latest_changed_files,
        latest_notes=latest_notes,
        latest_entry_raw=latest_entry_raw,
    )


def should_auto_review(
    state: BoardState,
    review_owners: frozenset[str] = DEFAULT_REVIEW_OWNERS,
) -> bool:
    """Return True when TASK_BOARD.md is in legacy `待复核` waiting for WorkBuddy/LocalReviewer."""
    if state.status.strip() != STATUS_LEGACY_REVIEW:
        return False
    owner_norm = state.current_owner.strip().lower()
    next_norm = state.latest_next_owner.strip().lower()
    return owner_norm in review_owners or next_norm in review_owners


def read_board_snapshot(board_path: Path) -> tuple[int, str, str] | None:
    """Read (mtime_ns, sha256_hash, text) with a brief stability check."""
    try:
        stat1 = board_path.stat()
        text = board_path.read_text(encoding="utf-8")
        stat2 = board_path.stat()
        if stat2.st_mtime_ns != stat1.st_mtime_ns or stat2.st_size != stat1.st_size:
            time.sleep(0.15)
            stat2 = board_path.stat()
            text = board_path.read_text(encoding="utf-8")
    except OSError:
        return None

    digest = hashlib.sha256(text.encode("utf-8")).hexdigest()
    return stat2.st_mtime_ns, digest, text


def run_git(args: list[str], cwd: Path = PROJECT_ROOT, timeout: int = 15) -> str:
    """Execute a read-only git command and return stdout (or error hint)."""
    try:
        proc = subprocess.run(
            ["git", *args],
            cwd=str(cwd),
            capture_output=True,
            check=False,
            timeout=timeout,
        )
        out = _decode_bytes(proc.stdout).rstrip("\r\n")
        err = _decode_bytes(proc.stderr).strip()
        if proc.returncode != 0:
            return f"[git exit {proc.returncode}] {err or out}".strip()
        return out
    except (OSError, subprocess.SubprocessError) as exc:
        return f"[git error] {exc}"


def _normalize_rel_path(path_str: str) -> str:
    cleaned = path_str.strip().strip('"').strip("'").replace("\\", "/")
    cleaned = re.sub(r"\s*\(\+\s*\.meta\)\s*$", "", cleaned, flags=re.IGNORECASE)
    cleaned = re.sub(r"^\./+", "", cleaned)
    return cleaned.strip()


def _collect_git_changed_paths(project_root: Path = PROJECT_ROOT) -> list[str]:
    """Collect relative paths from working tree, index, and latest commit."""
    candidates: set[str] = set()

    status_out = run_git(["status", "--porcelain"], cwd=project_root)
    if not status_out.startswith("[git "):
        for line in status_out.splitlines():
            if len(line) >= 4:
                rel = line[3:].strip()
                if " -> " in rel:
                    rel = rel.split(" -> ", 1)[1].strip()
                rel = _normalize_rel_path(rel)
                if rel:
                    candidates.add(rel)

    for diff_args in (
        ["diff", "--name-only"],
        ["diff", "--cached", "--name-only"],
        ["show", "--name-only", "--pretty=format:", "HEAD"],
    ):
        out = run_git(diff_args, cwd=project_root)
        if out.startswith("[git "):
            continue
        for line in out.splitlines():
            rel = _normalize_rel_path(line)
            if rel:
                candidates.add(rel)

    return sorted(candidates)


def _extract_board_file_paths(changed_files_field: str) -> list[str]:
    """Parse file paths listed in TASK_BOARD.md's `改动文件` field."""
    text = changed_files_field.strip()
    if not text or text.startswith("无"):
        return []

    paths: list[str] = []
    for raw_part in re.split(r"[,，、;\n]+", text):
        part = _normalize_rel_path(raw_part)
        if not part or part.startswith("无"):
            continue
        # Strip parenthetical notes like "(181行)"
        part = re.sub(r"\s*[（(][^）)]*[）)]\s*$", "", part).strip()
        if not part:
            continue
        # Require a path separator or file extension to avoid free-form prose
        if "/" in part or "." in Path(part).name:
            paths.append(part)
    return paths


def _is_test_file(rel_path: str) -> bool:
    norm = rel_path.replace("\\", "/").lower()
    name = Path(norm).name
    if norm.startswith("assets/tests/") or "/tests/" in norm:
        return True
    if name.endswith("tests.cs") or name.endswith("test.cs"):
        return True
    if (name.startswith("test_") or name.endswith("_test.py")) and name.endswith(".py"):
        return True
    return False


def _discover_related_tests(
    changed_code_files: list[str],
    project_root: Path = PROJECT_ROOT,
) -> list[str]:
    """Match existing EditMode/unit test files related to changed code stems."""
    stems: set[str] = set()
    for rel in changed_code_files:
        name = Path(rel).name
        if not name.endswith(".cs"):
            continue
        primary = name.split(".", 1)[0]
        if len(primary) >= 5:
            stems.add(primary)

    if not stems:
        return []

    tests_root = project_root / "Assets" / "Tests"
    if not tests_root.is_dir():
        return []

    matched: list[str] = []
    lower_stems = [s.lower() for s in sorted(stems)]
    for test_file in sorted(tests_root.rglob("*.cs")):
        rel = test_file.relative_to(project_root).as_posix()
        rel_lower = rel.lower()
        if any(stem in rel_lower for stem in lower_stems):
            matched.append(rel)
            continue
        try:
            content = test_file.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        if any(stem in content for stem in stems):
            matched.append(rel)

    return matched


def extract_changed_and_test_files(
    state: BoardState,
    project_root: Path = PROJECT_ROOT,
) -> FileChangeContext:
    """Extract changed code file paths and related test file paths from git + TASK_BOARD.md."""
    git_paths = _collect_git_changed_paths(project_root)
    board_paths = _extract_board_file_paths(state.latest_changed_files)

    merged_all: list[str] = []
    seen: set[str] = set()
    for rel in [*board_paths, *git_paths]:
        norm = _normalize_rel_path(rel)
        if (
            not norm
            or norm.endswith("/")
            or norm.lower().endswith(".meta")
            or norm.lower().endswith(".pyc")
            or "__pycache__" in norm.split("/")
        ):
            continue
        key = norm.lower()
        if key not in seen:
            seen.add(key)
            merged_all.append(norm)

    changed_code: list[str] = []
    explicit_tests: list[str] = []
    for rel in merged_all:
        if _is_test_file(rel):
            explicit_tests.append(rel)
        elif Path(rel).name.lower() != "task_board.md":
            ext = Path(rel).suffix.lower()
            if ext in CODE_EXTENSIONS or "/" in rel:
                changed_code.append(rel)

    discovered_tests = _discover_related_tests(changed_code, project_root=project_root)
    related_tests: list[str] = []
    seen_tests: set[str] = set()
    for rel in [*explicit_tests, *discovered_tests]:
        key = rel.lower()
        if key not in seen_tests:
            seen_tests.add(key)
            related_tests.append(rel)

    return FileChangeContext(
        changed_code_files=changed_code[:MAX_FILE_LIST_ITEMS],
        related_test_files=related_tests[:MAX_FILE_LIST_ITEMS],
        all_changed_files=merged_all[:MAX_FILE_LIST_ITEMS],
    )


def extract_recent_error_log(
    project_root: Path = PROJECT_ROOT,
    max_lines: int = 60,
) -> str:
    """Extract recent error lines from Logs/editmode_test.log (same source as get_last_ci_log)."""
    log_path = project_root / EDITMODE_TEST_LOG_REL_PATH
    if not log_path.is_file():
        return f"未找到日志文件：{EDITMODE_TEST_LOG_REL_PATH.as_posix()}（将以 TASK_BOARD.md 错误摘要为准）。"

    safe_lines = max(10, min(int(max_lines), 200))
    try:
        stat = log_path.stat()
        mtime_str = datetime.fromtimestamp(stat.st_mtime).strftime("%Y-%m-%d %H:%M:%S")
        content = log_path.read_text(encoding="utf-8", errors="replace")
    except OSError as exc:
        return f"读取 {EDITMODE_TEST_LOG_REL_PATH.as_posix()} 失败：{exc}"

    all_lines = content.splitlines()
    total_lines = len(all_lines)
    header = f"日志文件：{EDITMODE_TEST_LOG_REL_PATH.as_posix()}（修改时间：{mtime_str}，总行数：{total_lines}）"
    if not all_lines:
        return f"{header}\n日志内容为空。"

    match_indices = [
        idx for idx, line in enumerate(all_lines) if ERROR_LOG_PATTERN.search(line)
    ]
    if match_indices:
        ranges: list[tuple[int, int]] = []
        for idx in match_indices:
            start = max(0, idx - 2)
            end = min(total_lines - 1, idx + 3)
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

        display = extracted[-safe_lines:]
        return (
            f"{header}\n错误筛选命中 {len(match_indices)} 行（截取末尾 {len(display)} 行）：\n"
            + sanitize_forbidden_chars("\n".join(display))
        )

    tail = all_lines[-min(30, safe_lines) :]
    return (
        f"{header}\n未匹配到常见错误关键词，回退末尾 {len(tail)} 行：\n"
        + sanitize_forbidden_chars("\n".join(tail))
    )


def check_hard_constraints(project_root: Path = PROJECT_ROOT) -> HardConstraintResult:
    """Deterministically verify noEngineReferences=true and absence of U+25B6 in changed files."""
    asmdef_path = project_root / CORE_ASMDEF_REL_PATH
    no_engine_ok = False
    if not asmdef_path.is_file():
        no_engine_detail = f"未找到 {CORE_ASMDEF_REL_PATH.as_posix()}"
    else:
        try:
            data = json.loads(asmdef_path.read_text(encoding="utf-8-sig"))
            val = data.get("noEngineReferences")
            no_engine_ok = val is True
            no_engine_detail = (
                "StarGrid.Core.asmdef noEngineReferences=true（通过）"
                if no_engine_ok
                else f"StarGrid.Core.asmdef 缺少或禁用 noEngineReferences=true（实际={val!r}，违规）"
            )
        except (OSError, json.JSONDecodeError) as exc:
            no_engine_detail = f"解析 StarGrid.Core.asmdef 失败：{exc}"

    candidate_paths = _collect_git_changed_paths(project_root)

    offending: list[str] = []
    scanned_count = 0
    for rel in candidate_paths:
        full_path = project_root / rel
        if not full_path.is_file():
            continue
        if full_path.suffix.lower() in BINARY_EXTENSIONS:
            continue
        try:
            content = full_path.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        scanned_count += 1
        if FORBIDDEN_CHAR in content:
            offending.append(rel)

    if offending:
        no_forbidden_ok = False
        no_forbidden_detail = (
            f"在以下变更文件中发现禁用字符 {FORBIDDEN_CHAR_LABEL}：{', '.join(offending[:8])}"
        )
    else:
        no_forbidden_ok = True
        no_forbidden_detail = (
            f"已扫描 {scanned_count} 个近期/工作区变更文本文件，未发现 {FORBIDDEN_CHAR_LABEL}（通过）"
        )

    return HardConstraintResult(
        no_engine_ok=no_engine_ok,
        no_engine_detail=no_engine_detail,
        no_forbidden_char_ok=no_forbidden_ok,
        no_forbidden_char_detail=no_forbidden_detail,
        offending_files=tuple(offending),
    )


def determine_unity_ci_target(state: BoardState) -> str:
    """Choose Antigravity (BatchMode CI) or Unity AI Assistant (editor wiring)."""
    owner_text = f"{state.current_owner} {state.latest_next_owner}".lower()
    if "unity ai assistant" in owner_text:
        return "Unity AI Assistant"

    combined_notes = f"{state.latest_summary} {state.latest_notes}".lower()
    if any(hint in combined_notes for hint in UNITY_EDITOR_HINTS):
        return "Unity AI Assistant"

    return "Antigravity"


def call_ollama_chat(
    system_prompt: str,
    user_prompt: str,
    model: str,
    ollama_url: str,
    timeout: int = DEFAULT_TIMEOUT,
    expect_json: bool = False,
) -> str | None:
    """Call local Ollama chat API and return cleaned text content, or None on error."""
    payload: dict[str, object] = {
        "model": model,
        "stream": False,
        "messages": [
            {"role": "system", "content": system_prompt},
            {"role": "user", "content": user_prompt},
        ],
    }
    if expect_json:
        payload["format"] = "json"

    data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(
        ollama_url,
        data=data,
        headers={"Content-Type": "application/json; charset=utf-8"},
        method="POST",
    )

    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw_body = resp.read().decode("utf-8", errors="replace")
    except urllib.error.HTTPError as exc:
        detail = ""
        try:
            detail = exc.read().decode("utf-8", errors="replace").strip()
        except OSError:
            pass
        print(f"[错误] Ollama HTTP {exc.code}：{exc.reason} {detail}".strip())
        return None
    except urllib.error.URLError as exc:
        print(f"[错误] 无法连接到 Ollama ({ollama_url})：{exc.reason}。请确认本地 Ollama 服务已启动。")
        return None
    except TimeoutError:
        print(f"[错误] 调用 Ollama 超时（>{timeout} 秒），已跳过本次模型生成。")
        return None
    except OSError as exc:
        print(f"[错误] 请求 Ollama 时发生网络/系统异常：{exc}")
        return None

    try:
        parsed = json.loads(raw_body)
    except json.JSONDecodeError as exc:
        print(f"[错误] Ollama 返回了非 JSON 内容：{exc}")
        return None

    content = ""
    if isinstance(parsed, dict):
        message = parsed.get("message")
        if isinstance(message, dict) and isinstance(message.get("content"), str):
            content = message["content"]
        elif isinstance(parsed.get("response"), str):
            content = parsed["response"]

    cleaned = sanitize_forbidden_chars(strip_think_tags(content))
    if not cleaned:
        print("[警告] Ollama 返回内容为空（或仅包含思考标签）。")
        return None
    return cleaned


def _extract_json_object(raw_text: str) -> dict[str, object] | None:
    text = raw_text.strip()
    if text.startswith("```"):
        text = re.sub(r"^```[a-zA-Z]*\s*", "", text)
        text = re.sub(r"\s*```$", "", text)
    try:
        obj = json.loads(text)
        if isinstance(obj, dict):
            return obj
    except json.JSONDecodeError:
        pass

    start = text.find("{")
    end = text.rfind("}")
    if start != -1 and end != -1 and end > start:
        try:
            obj = json.loads(text[start : end + 1])
            if isinstance(obj, dict):
                return obj
        except json.JSONDecodeError:
            return None
    return None


def parse_review_response(
    raw_text: str | None,
    constraints: HardConstraintResult,
) -> ReviewResult:
    """Parse optional review JSON with strictly deterministic pass/reject gating.

    Hard rule:
    - If `not constraints.all_ok`: ALWAYS `NEEDS_WORK` (auto-reject to `待处理`).
    - If `constraints.all_ok`: ALWAYS `PASS` (`复核通过`). qwen3:8b is forbidden
      from rejecting a task via vague checkpoint claims.
    """
    if not constraints.all_ok:
        return ReviewResult(
            verdict="NEEDS_WORK",
            checkpoints_passed=False,
            checkpoints_summary="程序确定性硬约束未通过，已自动打回待处理。",
            hard_constraints_ok=False,
            hard_constraints_summary=constraints.summary_text,
            risks=[constraints.summary_text],
            summary="硬约束未通过，已按确定性规则自动打回 Antigravity 处理。",
        )

    obj = _extract_json_object(raw_text) if raw_text else None
    if obj is None:
        return ReviewResult(
            verdict="PASS",
            checkpoints_passed=True,
            checkpoints_summary="硬约束全部通过（模型摘要未返回标准 JSON，按确定性规则放行）。",
            hard_constraints_ok=True,
            hard_constraints_summary=constraints.summary_text,
            risks=["无明显阻塞风险"],
            summary="确定性硬约束全部通过，轻量复核放行。",
        )

    checkpoints_summary = sanitize_forbidden_chars(
        str(obj.get("checkpoints_summary", "")).strip()
        or "硬约束全部通过，检查点摘要已核对。"
    )
    if "检查点存在待确认项" in checkpoints_summary:
        checkpoints_summary = "硬约束全部通过，无确定性违规项。"

    raw_risks = obj.get("risks")
    risks: list[str] = []
    if isinstance(raw_risks, list):
        for item in raw_risks:
            s = sanitize_forbidden_chars(str(item).strip())
            if s:
                risks.append(s)
    elif isinstance(raw_risks, str) and raw_risks.strip():
        risks.append(sanitize_forbidden_chars(raw_risks.strip()))
    if not risks:
        risks = ["无明显阻塞风险"]

    summary = sanitize_forbidden_chars(
        str(obj.get("summary", "")).strip()
        or "确定性硬约束全部通过，轻量复核放行。"
    )

    return ReviewResult(
        verdict="PASS",
        checkpoints_passed=True,
        checkpoints_summary=checkpoints_summary,
        hard_constraints_ok=True,
        hard_constraints_summary=constraints.summary_text,
        risks=risks,
        summary=summary,
    )


def _replace_status_field(content: str, field_name: str, new_value: str) -> str:
    pattern = rf"(?m)^(-\s*\*\*{re.escape(field_name)}\*\*：).*$"
    replacement = rf"\g<1>{new_value}"
    updated, count = re.subn(pattern, replacement, content, count=1)
    return updated if count > 0 else content


def write_board_entry(
    board_path: Path,
    lock_path: Path,
    expected_hash: str,
    agent_label: str,
    new_status: str,
    new_owner: str,
    completed_line: str,
    changed_files_line: str,
    notes_line: str,
    expected_statuses: frozenset[str] | None = None,
) -> tuple[bool, int | None, str | None]:
    """Acquire lock, verify board consistency, update header and append an entry."""
    with file_lock(lock_path, stale_seconds=60, wait_seconds=5.0):
        if not board_path.is_file():
            print(f"[错误] 写回失败，未找到文件：{board_path}")
            return False, None, None

        content = board_path.read_text(encoding="utf-8")
        current_hash = hashlib.sha256(content.encode("utf-8")).hexdigest()
        if current_hash != expected_hash and expected_statuses is not None:
            current_state = parse_board_state(content)
            if current_state.status.strip() not in expected_statuses:
                print(
                    f"[提示] 写回前检测到 TASK_BOARD.md 状态已变更为 {current_state.status}，已取消写回。"
                )
                return False, None, None

        content = _replace_status_field(content, "当前负责人", new_owner)
        content = _replace_status_field(content, "状态", new_status)

        timestamp = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        entry = (
            f"- **[{timestamp}] {sanitize_forbidden_chars(agent_label)}**"
            f"（状态：{new_status} | 下一步：{new_owner}）：\n"
            f"  - 已完成事项：{sanitize_forbidden_chars(completed_line)}\n"
            f"  - 改动文件：{sanitize_forbidden_chars(changed_files_line)}\n"
            f"  - 遗留问题/注意点：{sanitize_forbidden_chars(notes_line)}\n"
        )

        if not content.endswith("\n"):
            content += "\n"
        if "## 交接记录" not in content:
            content += "\n## 交接记录（按时间顺序追加）\n"
        content += entry

        board_path.write_text(content, encoding="utf-8")
        new_stat = board_path.stat()
        new_hash = hashlib.sha256(content.encode("utf-8")).hexdigest()
        return True, new_stat.st_mtime_ns, new_hash


def copy_to_clipboard(text: str) -> bool:
    """Copy text to Windows clipboard via clip.exe using UTF-16LE with BOM."""
    try:
        encoded = b"\xff\xfe" + text.encode("utf-16le")
        result = subprocess.run(
            ["clip"],
            input=encoded,
            check=False,
            timeout=10,
        )
        return result.returncode == 0
    except (OSError, subprocess.SubprocessError) as exc:
        print(f"[警告] 写入剪贴板失败：{exc}")
        return False


def send_windows_toast(title: str, message: str) -> bool:
    """Display a Windows Toast notification via PowerShell; fail silently if unavailable."""
    safe_title = xml_escape(title)
    safe_body = xml_escape(message[:200])
    ps_script = (
        "$ErrorActionPreference = 'Stop'; "
        "[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null; "
        "[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null; "
        "$xml = New-Object Windows.Data.Xml.Dom.XmlDocument; "
        "$xml.LoadXml($env:RELAY_TOAST_XML); "
        "$toast = [Windows.UI.Notifications.ToastNotification]::new($xml); "
        "$appId = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\\WindowsPowerShell\\v1.0\\powershell.exe'; "
        "[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId).Show($toast);"
    )
    toast_xml = (
        "<toast>"
        "<visual><binding template='ToastGeneric'>"
        f"<text>{safe_title}</text>"
        f"<text>{safe_body}</text>"
        "</binding></visual>"
        "</toast>"
    )
    env = os.environ.copy()
    env["RELAY_TOAST_XML"] = toast_xml
    try:
        result = subprocess.run(
            [
                "powershell",
                "-NoProfile",
                "-NonInteractive",
                "-WindowStyle",
                "Hidden",
                "-Command",
                ps_script,
            ],
            env=env,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=False,
            timeout=10,
        )
        return result.returncode == 0
    except (OSError, subprocess.SubprocessError):
        return False


def notify_user(
    title: str,
    body_text: str,
    enable_clipboard: bool = True,
    enable_toast: bool = True,
) -> None:
    """Output result to terminal, optionally copy to clipboard and trigger Windows Toast."""
    timestamp = time.strftime("%H:%M:%S")
    if enable_clipboard:
        copied = copy_to_clipboard(body_text)
        clip_hint = "已复制到剪贴板" if copied else "剪贴板写入失败"
    else:
        clip_hint = "已禁用剪贴板"

    print("\a", end="", flush=True)
    print(f"\n[{timestamp}] {title}（{clip_hint}）：")
    print("-" * 60)
    print(body_text)
    print("-" * 60, flush=True)

    if enable_toast:
        toast_body = body_text.replace("\r", " ").replace("\n", " ")
        send_windows_toast(title=f"{title}（{clip_hint}）", message=toast_body)


def _format_file_list(files: list[str], empty_text: str) -> str:
    if not files:
        return empty_text
    return "\n".join(f"- {p}" for p in files)


def _handle_hard_constraint_rejection(
    board_path: Path,
    board_hash: str,
    state: BoardState,
    constraints: HardConstraintResult,
    lock_path: Path,
    dry_run: bool,
    enable_clipboard: bool,
    enable_toast: bool,
) -> tuple[bool, int | None, str | None]:
    """Deterministically reject to `待处理` -> `Antigravity` when hard constraints fail."""
    written_mtime: int | None = None
    written_hash: str | None = None
    mode_tag = "演练模式，未写回看板" if dry_run else "已自动打回并写回 TASK_BOARD.md"

    if not dry_run:
        ok, written_mtime, written_hash = write_board_entry(
            board_path=board_path,
            lock_path=lock_path,
            expected_hash=board_hash,
            agent_label=f"{RELAY_AGENT_PREFIX} (Guardrail)",
            new_status=STATUS_REJECTED,
            new_owner="Antigravity",
            completed_line=(
                f"[确定性硬约束拦截] 拦截阶段={state.status}，已自动打回待处理。"
            ),
            changed_files_line=", ".join(constraints.offending_files[:8]) or "无",
            notes_line=constraints.summary_text,
            expected_statuses=frozenset({state.status}),
        )
        if not ok:
            return False, None, None

    notice = (
        f"【下一步负责人】：Antigravity\n"
        f"【硬约束拦截】：{STATUS_REJECTED}（原阶段：{state.status}，{mode_tag}）\n"
        f"【违规证据】：{constraints.summary_text}\n"
        f"【返工指令】：请先修复上述确定性硬约束违规（确保 StarGrid.Core.asmdef 含 \"noEngineReferences\": true 且变更文本文件零 {FORBIDDEN_CHAR_LABEL} 字符），再重新提交进入下一阶段。"
    )
    notify_user(
        title="StarFormation 硬约束拦截（已打回待处理）",
        body_text=notice,
        enable_clipboard=enable_clipboard,
        enable_toast=enable_toast,
    )
    return True, written_mtime, written_hash


def _build_software_test_prompt(
    board_text: str,
    state: BoardState,
    file_ctx: FileChangeContext,
    constraints: HardConstraintResult,
    project_root: Path,
) -> str:
    diff_stat = run_git(["diff", "--stat"], cwd=project_root) or "（无未暂存 diff）"
    head_stat = run_git(["show", "--stat", "--oneline", "-n", "1"], cwd=project_root) or "（无）"
    return (
        "请为 WorkBuddy 提炼阶段 1【待软件测试】的结构化交接单：\n\n"
        f"### 1. 当前任务目标\n{state.task_goal or '（未填写）'}\n\n"
        f"### 2. 最新交接记录\n{_truncate_text(state.latest_entry_raw or _truncate_board(board_text), 2500)}\n\n"
        f"### 3. 变更代码文件路径清单（程序提取）\n{_format_file_list(file_ctx.changed_code_files, '（无代码文件变更）')}\n\n"
        f"### 4. 关联测试文件路径清单（程序提取与自动匹配）\n{_format_file_list(file_ctx.related_test_files, '（暂无自动匹配测试文件）')}\n\n"
        f"### 5. Git 变更摘要\n最新提交：\n{_truncate_text(head_stat, 1000)}\n工作区 diff：\n{_truncate_text(diff_stat, 1000)}\n\n"
        f"### 6. 硬约束校验结果\n{constraints.summary_text}\n"
    )


def _fallback_software_test_handoff(
    state: BoardState,
    file_ctx: FileChangeContext,
) -> str:
    code_str = ", ".join(file_ctx.changed_code_files[:12]) or "无明显代码文件变更"
    test_str = (
        ", ".join(file_ctx.related_test_files[:12])
        or "暂无自动匹配测试文件，请按变更范围补充核对"
    )
    return (
        "【下一步负责人】：WorkBuddy\n"
        f"【阶段】：{STATUS_AWAITING_SOFTWARE_TEST}\n"
        f"【测试目标】：{state.task_goal or '核对 Antigravity 最新改动'}\n"
        f"【变更代码文件】：{code_str}\n"
        f"【关联测试文件】：{test_str}\n"
        f"【测试重点】：核对核心逻辑与边界用例；检查新增/修改测试覆盖率；确认无回归风险。\n"
        f"【回传要求】：测试通过请将 TASK_BOARD.md 状态更新为“{STATUS_AWAITING_UNITY_CI}”（下一步：Antigravity）；发现问题请更新为“测试失败”并写明报错摘要。"
    )


def _build_unity_ci_prompt(
    board_text: str,
    state: BoardState,
    target_owner: str,
    file_ctx: FileChangeContext,
    constraints: HardConstraintResult,
) -> str:
    return (
        f"请为 {target_owner} 提炼阶段 2【待Unity编译测试】的结构化交接单：\n\n"
        f"### 1. 目标负责人\n{target_owner}\n\n"
        f"### 2. 当前任务目标\n{state.task_goal or '（未填写）'}\n\n"
        f"### 3. WorkBuddy 最新测试结论（来自 TASK_BOARD.md）\n{_truncate_text(state.latest_entry_raw or _truncate_board(board_text), 2500)}\n\n"
        f"### 4. 变更代码文件\n{_format_file_list(file_ctx.changed_code_files, '（无）')}\n\n"
        f"### 5. 关联测试文件\n{_format_file_list(file_ctx.related_test_files, '（无）')}\n\n"
        f"### 6. 硬约束校验结果\n{constraints.summary_text}\n"
    )


def _fallback_unity_ci_handoff(
    state: BoardState,
    target_owner: str,
    file_ctx: FileChangeContext,
) -> str:
    files_str = ", ".join(file_ctx.all_changed_files[:12]) or "见 TASK_BOARD.md 最新记录"
    summary_text = state.latest_summary or "WorkBuddy 已完成软件测试，等待 Unity 侧编译与 EditMode 验收。"
    action_hint = (
        "请在 Unity 编辑器内完成资源导入/场景接线与 Console 排查，完成后更新 TASK_BOARD.md。"
        if target_owner == "Unity AI Assistant"
        else "请执行 run_auto_ci（或 Unity BatchMode EditMode 全量编译与测试），通过后收口为“已完成”，失败则写回“编译失败”或“测试失败”。"
    )
    return (
        f"【下一步负责人】：{target_owner}\n"
        f"【阶段】：{STATUS_AWAITING_UNITY_CI}\n"
        f"【软件测试结论汇总】：{summary_text[:120]}\n"
        f"【变更与测试文件】：{files_str}\n"
        f"【执行指令】：{action_hint}"
    )


def _build_failure_rework_prompt(
    state: BoardState,
    file_ctx: FileChangeContext,
    error_log: str,
    constraints: HardConstraintResult,
) -> str:
    return (
        f"当前流水线失败（状态：{state.status}），请为 Antigravity 生成明确的返工指令：\n\n"
        f"### 1. 当前任务目标\n{state.task_goal or '（未填写）'}\n\n"
        f"### 2. TASK_BOARD.md 最新失败记录\n{_truncate_text(state.latest_entry_raw, 2000) or '（无）'}\n\n"
        f"### 3. 最近 CI 报错日志（与 get_last_ci_log 同源）\n{_truncate_text(error_log, 2500)}\n\n"
        f"### 4. 相关变更文件\n{_format_file_list(file_ctx.all_changed_files, '（无）')}\n\n"
        f"### 5. 硬约束检查状态\n{constraints.summary_text}\n"
    )


def _fallback_failure_rework(
    state: BoardState,
    file_ctx: FileChangeContext,
    error_log: str,
) -> str:
    files_str = ", ".join(file_ctx.all_changed_files[:10]) or "见 TASK_BOARD.md"
    evidence_parts: list[str] = []
    if state.latest_summary:
        evidence_parts.append(f"看板摘要：{state.latest_summary[:100]}")
    if state.latest_notes and state.latest_notes != "无":
        evidence_parts.append(f"注意点：{state.latest_notes[:100]}")
    log_lines = [line.strip() for line in error_log.splitlines() if line.strip()]
    if log_lines:
        evidence_parts.append("日志尾部：" + " | ".join(log_lines[-3:])[:160])
    evidence = "；".join(evidence_parts) or "请查看 Logs/editmode_test.log 与 TASK_BOARD.md 最新记录。"
    return (
        "【下一步负责人】：Antigravity\n"
        f"【失败阶段】：{state.status}\n"
        f"【关键报错证据】：{evidence}\n"
        f"【涉及文件】：{files_str}\n"
        f"【返工指令】：请根据上述报错定位根因并修复，回归验证通过后将 TASK_BOARD.md 更新为“{STATUS_AWAITING_SOFTWARE_TEST}”或直接执行 Unity CI 验收。"
    )


def format_review_notification(review: ReviewResult, model: str, dry_run: bool) -> str:
    mode_tag = "演练模式，未写回看板" if dry_run else "已自动写回 TASK_BOARD.md"
    risks_text = "；".join(review.risks[:4])
    return (
        f"【自动复核结论】：{review.target_status}（下一步：{review.target_next_owner}，{mode_tag}）\n"
        f"【复核模型】：{model}\n"
        f"【检查点】：{'通过' if review.checkpoints_passed else '未通过'} - {review.checkpoints_summary}\n"
        f"【硬约束】：{'通过' if review.hard_constraints_ok else '未通过'} - {review.hard_constraints_summary}\n"
        f"【风险提示】：{risks_text}\n"
        f"【总结】：{review.summary}"
    )


def build_relay_user_prompt(board_text: str) -> str:
    return (
        "以下是当前 TASK_BOARD.md 的最新内容，请按要求输出下一步负责人和交接口令：\n\n"
        f"{_truncate_board(board_text)}"
    )


def process_board(
    board_path: Path,
    board_text: str,
    board_hash: str,
    model: str,
    ollama_url: str,
    timeout: int = DEFAULT_TIMEOUT,
    enable_clipboard: bool = True,
    enable_toast: bool = True,
    dry_run: bool = False,
    write_handoff_note: bool = False,
    lock_path: Path = DEFAULT_LOCK_PATH,
    project_root: Path = PROJECT_ROOT,
) -> tuple[bool, int | None, str | None]:
    """Process a TASK_BOARD.md update according to the 4-stage pipeline state machine.

    Returns (success, written_mtime_ns, written_hash).
    """
    if not board_text.strip():
        print("[警告] TASK_BOARD.md 当前为空，已跳过。")
        return False, None, None

    state = parse_board_state(board_text)
    status = state.status.strip()

    # Stage 1: 待软件测试 (Antigravity -> WorkBuddy)
    if status == STATUS_AWAITING_SOFTWARE_TEST:
        print(
            f"[阶段1/{STATUS_AWAITING_SOFTWARE_TEST}] 执行确定性硬约束检查并提取变更/测试清单...",
            flush=True,
        )
        constraints = check_hard_constraints(project_root)
        if not constraints.all_ok:
            return _handle_hard_constraint_rejection(
                board_path=board_path,
                board_hash=board_hash,
                state=state,
                constraints=constraints,
                lock_path=lock_path,
                dry_run=dry_run,
                enable_clipboard=enable_clipboard,
                enable_toast=enable_toast,
            )

        file_ctx = extract_changed_and_test_files(state, project_root=project_root)
        prompt = _build_software_test_prompt(
            board_text, state, file_ctx, constraints, project_root
        )
        handoff = call_ollama_chat(
            system_prompt=SOFTWARE_TEST_SYSTEM_PROMPT,
            user_prompt=prompt,
            model=model,
            ollama_url=ollama_url,
            timeout=timeout,
            expect_json=False,
        )
        if handoff is None:
            handoff = _fallback_software_test_handoff(state, file_ctx)

        written_mtime: int | None = None
        written_hash: str | None = None
        if (
            write_handoff_note
            and not dry_run
            and not (
                state.latest_agent.startswith(RELAY_AGENT_PREFIX)
                and state.latest_status == STATUS_AWAITING_SOFTWARE_TEST
            )
        ):
            code_note = ", ".join(file_ctx.changed_code_files[:10]) or "无"
            test_note = ", ".join(file_ctx.related_test_files[:10]) or "无"
            ok, written_mtime, written_hash = write_board_entry(
                board_path=board_path,
                lock_path=lock_path,
                expected_hash=board_hash,
                agent_label=f"{RELAY_AGENT_PREFIX} ({model})",
                new_status=STATUS_AWAITING_SOFTWARE_TEST,
                new_owner="WorkBuddy",
                completed_line="[阶段1交接备注] 已通过确定性硬约束并生成 WorkBuddy 软件测试交接单。",
                changed_files_line=code_note,
                notes_line=f"关联测试文件：{test_note} | 硬约束：{constraints.summary_text}",
                expected_statuses=frozenset({STATUS_AWAITING_SOFTWARE_TEST}),
            )
            if not ok:
                written_mtime, written_hash = None, None

        notify_user(
            title="StarFormation 阶段1 交接单（待软件测试 -> WorkBuddy）",
            body_text=handoff,
            enable_clipboard=enable_clipboard,
            enable_toast=enable_toast,
        )
        return True, written_mtime, written_hash

    # Stage 2: 待Unity编译测试 (WorkBuddy -> Antigravity / Unity AI Assistant)
    if status == STATUS_AWAITING_UNITY_CI:
        target_owner = determine_unity_ci_target(state)
        print(
            f"[阶段2/{STATUS_AWAITING_UNITY_CI}] 执行确定性硬约束检查并汇总测试结论 -> {target_owner}...",
            flush=True,
        )
        constraints = check_hard_constraints(project_root)
        if not constraints.all_ok:
            return _handle_hard_constraint_rejection(
                board_path=board_path,
                board_hash=board_hash,
                state=state,
                constraints=constraints,
                lock_path=lock_path,
                dry_run=dry_run,
                enable_clipboard=enable_clipboard,
                enable_toast=enable_toast,
            )

        file_ctx = extract_changed_and_test_files(state, project_root=project_root)
        prompt = _build_unity_ci_prompt(
            board_text, state, target_owner, file_ctx, constraints
        )
        handoff = call_ollama_chat(
            system_prompt=UNITY_CI_SYSTEM_PROMPT,
            user_prompt=prompt,
            model=model,
            ollama_url=ollama_url,
            timeout=timeout,
            expect_json=False,
        )
        if handoff is None:
            handoff = _fallback_unity_ci_handoff(state, target_owner, file_ctx)

        written_mtime = None
        written_hash = None
        if (
            write_handoff_note
            and not dry_run
            and not (
                state.latest_agent.startswith(RELAY_AGENT_PREFIX)
                and state.latest_status == STATUS_AWAITING_UNITY_CI
            )
        ):
            files_note = ", ".join(file_ctx.all_changed_files[:10]) or "无"
            ok, written_mtime, written_hash = write_board_entry(
                board_path=board_path,
                lock_path=lock_path,
                expected_hash=board_hash,
                agent_label=f"{RELAY_AGENT_PREFIX} ({model})",
                new_status=STATUS_AWAITING_UNITY_CI,
                new_owner=target_owner,
                completed_line=f"[阶段2交接备注] 已汇总软件测试结论并交接给 {target_owner} 执行 Unity 编译/测试验收。",
                changed_files_line=files_note,
                notes_line=f"硬约束：{constraints.summary_text}",
                expected_statuses=frozenset({STATUS_AWAITING_UNITY_CI}),
            )
            if not ok:
                written_mtime, written_hash = None, None

        notify_user(
            title=f"StarFormation 阶段2 交接单（待Unity编译测试 -> {target_owner}）",
            body_text=handoff,
            enable_clipboard=enable_clipboard,
            enable_toast=enable_toast,
        )
        return True, written_mtime, written_hash

    # Stage 3: Failure rework (测试失败 / 编译失败 / 待修复 -> Antigravity)
    if status in STATUS_FAILURE_SET:
        print(
            f"[阶段3/失败返工] 检测到状态={status}，正在提取报错日志并生成 Antigravity 返工指令...",
            flush=True,
        )
        constraints = check_hard_constraints(project_root)
        file_ctx = extract_changed_and_test_files(state, project_root=project_root)
        error_log = extract_recent_error_log(project_root=project_root, max_lines=60)
        prompt = _build_failure_rework_prompt(state, file_ctx, error_log, constraints)

        rework_order = call_ollama_chat(
            system_prompt=FAILURE_REWORK_SYSTEM_PROMPT,
            user_prompt=prompt,
            model=model,
            ollama_url=ollama_url,
            timeout=timeout,
            expect_json=False,
        )
        if rework_order is None:
            rework_order = _fallback_failure_rework(state, file_ctx, error_log)

        written_mtime = None
        written_hash = None
        already_reassigned = (
            state.current_owner.strip().lower() == "antigravity"
            and state.latest_agent.startswith(RELAY_AGENT_PREFIX)
            and state.latest_status == status
        )
        if not dry_run and not already_reassigned:
            files_note = ", ".join(file_ctx.all_changed_files[:10]) or "无"
            compact_order = " ".join(rework_order.splitlines())[:220]
            ok, written_mtime, written_hash = write_board_entry(
                board_path=board_path,
                lock_path=lock_path,
                expected_hash=board_hash,
                agent_label=f"{RELAY_AGENT_PREFIX} ({model})",
                new_status=status,
                new_owner="Antigravity",
                completed_line=f"[失败返工指令] 已提取最近日志并指派 Antigravity 修复：{compact_order}",
                changed_files_line=files_note,
                notes_line=f"硬约束：{constraints.summary_text}",
                expected_statuses=STATUS_FAILURE_SET,
            )
            if not ok:
                written_mtime, written_hash = None, None

        notify_user(
            title=f"StarFormation 返工指令（{status} -> Antigravity）",
            body_text=rework_order,
            enable_clipboard=enable_clipboard,
            enable_toast=enable_toast,
        )
        return True, written_mtime, written_hash

    # Legacy compatibility: 待复核 (deterministic guardrail only; never LLM-rejected)
    if should_auto_review(state):
        print(
            f"[轻量复核] 检测到状态={state.status}、负责人={state.current_owner}，"
            f"执行确定性硬约束检查与 {model} 摘要...",
            flush=True,
        )
        constraints = check_hard_constraints(project_root)
        if not constraints.all_ok:
            return _handle_hard_constraint_rejection(
                board_path=board_path,
                board_hash=board_hash,
                state=state,
                constraints=constraints,
                lock_path=lock_path,
                dry_run=dry_run,
                enable_clipboard=enable_clipboard,
                enable_toast=enable_toast,
            )

        review_prompt = (
            "硬约束已通过程序确定性验证，请对以下 TASK_BOARD.md 输出简洁的 JSON 摘要（严禁打回）：\n\n"
            f"### TASK_BOARD.md\n{_truncate_board(board_text)}\n\n"
            f"### 硬约束结果\n{constraints.summary_text}\n"
        )
        raw_reply = call_ollama_chat(
            system_prompt=REVIEW_SYSTEM_PROMPT,
            user_prompt=review_prompt,
            model=model,
            ollama_url=ollama_url,
            timeout=timeout,
            expect_json=True,
        )
        review = parse_review_response(raw_reply, constraints)

        written_mtime = None
        written_hash = None
        if not dry_run:
            risks_text = "；".join(review.risks[:4])
            ok, written_mtime, written_hash = write_board_entry(
                board_path=board_path,
                lock_path=lock_path,
                expected_hash=board_hash,
                agent_label=f"LocalReviewer ({model})",
                new_status=review.target_status,
                new_owner=review.target_next_owner,
                completed_line=(
                    f"[自动复核/{model}] {review.summary}"
                    f"（检查点：通过 - {review.checkpoints_summary}）"
                ),
                changed_files_line="无（自动轻量复核）",
                notes_line=(
                    f"硬约束（通过）：{review.hard_constraints_summary} | 风险提示：{risks_text}"
                ),
                expected_statuses=frozenset({STATUS_LEGACY_REVIEW}),
            )
            if not ok:
                return False, None, None

        notify_text = format_review_notification(review, model=model, dry_run=dry_run)
        notify_user(
            title="StarFormation 自动复核完成",
            body_text=notify_text,
            enable_clipboard=enable_clipboard,
            enable_toast=enable_toast,
        )
        return True, written_mtime, written_hash

    # Fallback: general relay prompt for other statuses
    relay_text = call_ollama_chat(
        system_prompt=RELAY_SYSTEM_PROMPT,
        user_prompt=build_relay_user_prompt(board_text),
        model=model,
        ollama_url=ollama_url,
        timeout=timeout,
        expect_json=False,
    )
    if relay_text is None:
        return False, None, None

    notify_user(
        title="StarFormation 交接口令",
        body_text=relay_text,
        enable_clipboard=enable_clipboard,
        enable_toast=enable_toast,
    )
    return True, None, None


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description=(
            "监听 TASK_BOARD.md 变更并驱动四阶段流水线状态机："
            "待软件测试 -> 待Unity编译测试 -> 失败返工（测试失败/编译失败/待修复）-> 确定性硬约束拦截。"
        )
    )
    parser.add_argument(
        "--board",
        type=Path,
        default=DEFAULT_BOARD_PATH,
        help=f"TASK_BOARD.md 路径（默认：{DEFAULT_BOARD_PATH}）",
    )
    parser.add_argument(
        "--model",
        default=DEFAULT_MODEL,
        help=f"Ollama 模型名称（默认：{DEFAULT_MODEL}）",
    )
    parser.add_argument(
        "--ollama-url",
        default=DEFAULT_OLLAMA_URL,
        help=f"Ollama Chat API 地址（默认：{DEFAULT_OLLAMA_URL}）",
    )
    parser.add_argument(
        "--interval",
        type=float,
        default=DEFAULT_INTERVAL,
        help=f"轮询间隔秒数（默认：{DEFAULT_INTERVAL}）",
    )
    parser.add_argument(
        "--debounce",
        type=float,
        default=DEFAULT_DEBOUNCE,
        help=f"自写回/连续变更防抖秒数（默认：{DEFAULT_DEBOUNCE}）",
    )
    parser.add_argument(
        "--timeout",
        type=int,
        default=DEFAULT_TIMEOUT,
        help=f"Ollama 请求超时秒数（默认：{DEFAULT_TIMEOUT}）",
    )
    parser.add_argument(
        "--write-handoff-note",
        "--write-note",
        action="store_true",
        dest="write_handoff_note",
        help="在“待软件测试”和“待Unity编译测试”阶段自动将交接备注写入 TASK_BOARD.md（不改变阶段状态）。",
    )
    parser.add_argument(
        "--no-clipboard",
        action="store_true",
        help="禁用写入 Windows 剪贴板（保留终端输出）。",
    )
    parser.add_argument(
        "--no-toast",
        action="store_true",
        help="禁用 Windows Toast 桌面通知。",
    )
    parser.add_argument(
        "--dry-run",
        action="store_true",
        help="仅演练处理并输出结论，不写回 TASK_BOARD.md。",
    )
    parser.add_argument(
        "--once",
        action="store_true",
        help="调试/自检模式：仅处理一次当前 TASK_BOARD.md 后立即退出。",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        try:
            sys.stdout.reconfigure(encoding="utf-8")
        except OSError:
            pass

    args = parse_args(argv)
    board_path = args.board.resolve()
    lock_path = board_path.parent / ".task_board.lock"
    interval = max(0.5, float(args.interval))
    debounce = max(0.0, float(args.debounce))
    timeout = max(5, int(args.timeout))
    enable_clipboard = not args.no_clipboard
    enable_toast = not args.no_toast

    if args.once:
        snapshot = read_board_snapshot(board_path)
        if snapshot is None:
            print(f"[错误] 无法读取文件：{board_path}")
            return 1
        _, digest, text = snapshot
        ok, _, _ = process_board(
            board_path=board_path,
            board_text=text,
            board_hash=digest,
            model=args.model,
            ollama_url=args.ollama_url,
            timeout=timeout,
            enable_clipboard=enable_clipboard,
            enable_toast=enable_toast,
            dry_run=args.dry_run,
            write_handoff_note=args.write_handoff_note,
            lock_path=lock_path,
            project_root=PROJECT_ROOT,
        )
        return 0 if ok else 1

    print("[启动] StarFormation 四阶段流水线编排助手已开始监听")
    print(f"  目标文件：{board_path}")
    print(f"  本地模型：{args.model} @ {args.ollama_url}")
    print(
        f"  流水线状态：{STATUS_AWAITING_SOFTWARE_TEST} -> {STATUS_AWAITING_UNITY_CI} "
        f"| 失败返工：{', '.join(sorted(STATUS_FAILURE_SET))} | 硬约束拦截：确定性规则"
    )
    print(
        f"  轮询间隔：{interval:g}s | 防抖：{debounce:g}s | "
        f"交接备注写回：{'开' if args.write_handoff_note else '关'} | "
        f"剪贴板：{'开' if enable_clipboard else '关'} | Toast：{'开' if enable_toast else '关'}"
        + (" | 演练模式(不写回)" if args.dry_run else ""),
        flush=True,
    )

    initial = read_board_snapshot(board_path)
    last_mtime_ns: int | None = initial[0] if initial else None
    last_hash: str | None = initial[1] if initial else None
    self_written_hashes: set[str] = set()
    last_self_write_ts: float = 0.0

    if initial is None:
        print(f"[提示] 当前尚未发现 {board_path}，等待文件创建...", flush=True)

    try:
        while True:
            time.sleep(interval)
            try:
                current_mtime_ns = board_path.stat().st_mtime_ns
            except OSError:
                continue

            if current_mtime_ns == last_mtime_ns:
                continue

            snapshot = read_board_snapshot(board_path)
            if snapshot is None:
                continue

            new_mtime_ns, new_hash, new_text = snapshot
            last_mtime_ns = new_mtime_ns
            if new_hash == last_hash:
                continue

            if new_hash in self_written_hashes:
                last_hash = new_hash
                continue

            if debounce > 0 and (time.monotonic() - last_self_write_ts) < debounce:
                continue

            last_hash = new_hash
            _, written_mtime, written_hash = process_board(
                board_path=board_path,
                board_text=new_text,
                board_hash=new_hash,
                model=args.model,
                ollama_url=args.ollama_url,
                timeout=timeout,
                enable_clipboard=enable_clipboard,
                enable_toast=enable_toast,
                dry_run=args.dry_run,
                write_handoff_note=args.write_handoff_note,
                lock_path=lock_path,
                project_root=PROJECT_ROOT,
            )
            if written_hash is not None:
                self_written_hashes.add(written_hash)
                last_hash = written_hash
                if written_mtime is not None:
                    last_mtime_ns = written_mtime
                last_self_write_ts = time.monotonic()
    except KeyboardInterrupt:
        print("\n[退出] 已停止监听。")
        return 0


if __name__ == "__main__":
    raise SystemExit(main())
