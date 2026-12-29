#!/usr/bin/env python3
"""Local AI relay & auto-review assistant for StarFormation TASK_BOARD.md.

Modes:
1. Auto-Review mode (Plan B closed loop):
   When TASK_BOARD.md has status "待复核" and owner/next_owner is "WorkBuddy" or
   "LocalReviewer", collects TASK_BOARD.md, git status/log/diff summary, and
   deterministic hard-constraint checks (StarGrid.Core.asmdef noEngineReferences
   and zero U+25B6 characters), calls local Ollama (default: qwen3:8b) to run
   a lightweight structured review, and writes the conclusion back to
   TASK_BOARD.md (status -> "复核通过" or "待处理") with lock + hash/debounce
   protection to prevent self-triggering.
2. Relay fallback mode:
   For other TASK_BOARD.md changes, generates a concise Chinese handoff prompt
   via local Ollama, copies it to the Windows clipboard, and shows a Toast.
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
DEFAULT_MODEL = "qwen3:8b"
DEFAULT_OLLAMA_URL = "http://localhost:11434/api/chat"
DEFAULT_INTERVAL = 3.0
DEFAULT_DEBOUNCE = 2.0
DEFAULT_TIMEOUT = 120
MAX_BOARD_CHARS = 8000
MAX_CONTEXT_CHARS = 4000
FORBIDDEN_CHAR = "\u25b6"
FORBIDDEN_CHAR_LABEL = "U+25B6"

REVIEW_TRIGGER_STATUS = "待复核"
DEFAULT_REVIEW_OWNERS = frozenset({"workbuddy", "localreviewer"})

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

RELAY_SYSTEM_PROMPT = """你是 StarFormation 项目的交接传话助手。
请阅读用户提供的 TASK_BOARD.md 内容，判断下一步最合适的负责人，并直接生成一段可直接复制发给该 Agent 的中文交接口令。

严格要求：
1. 必须以【当前任务状态】和【交接记录】的最后一条最新记录为准（不要被历史初始化说明误导）。
2. 下一步负责人只能从以下四者中选一：Antigravity / Unity AI Assistant / WorkBuddy / 无需介入。若最新状态为“已完成”或“复核通过”且当前负责人/下一步为“无”或“User”，必须判断为“无需介入”。
3. 必须严格输出如下两行格式，不要输出任何额外解释、寒暄、Markdown 代码块或前后废话：
【下一步负责人】：<Antigravity | Unity AI Assistant | WorkBuddy | 无需介入>
【交接口令】：<不超过150字的中文指令，若无需介入则简要说明当前已完成/待人工决定下一任务>
4. 交接口令需结合最新状态、改动文件与遗留注意点，简洁明确，可直接粘贴发送。"""

REVIEW_SYSTEM_PROMPT = """你是 StarFormation 项目的本地自动轻量复核员（LocalReviewer）。
请根据提供的 TASK_BOARD.md、git status、最近提交记录、变更摘要以及脚本预检出的硬约束事实，执行客观、克制、结构化的复核。

复核规则：
1. 重点核对：最新交接记录中的检查点是否完整闭环、改动范围是否克制、硬约束（StarGrid.Core.asmdef 的 noEngineReferences 为 true、无 U+25B6 禁用字符）是否满足、是否存在明显风险或遗漏。
2. 硬约束预检结果由程序直接读取磁盘生成，属于确定性事实；若任一硬约束未通过，verdict 必须为 "NEEDS_WORK"。
3. 若最新记录中已给出明确验收数据、改动文件清晰、硬约束全部通过且无阻塞性缺陷，则 verdict 应为 "PASS"；仅在存在硬约束违规、明显错误或未闭环缺陷时返回 "NEEDS_WORK"。
4. 严禁在输出中使用 U+25B6 符号。
5. 必须仅输出一个合法 JSON 对象（不要包含 Markdown 代码块围栏或额外说明），字段如下：
{
  "verdict": "PASS" 或 "NEEDS_WORK",
  "checkpoints_passed": true 或 false,
  "checkpoints_summary": "不超过80字的中文检查点核对结论",
  "hard_constraints_ok": true 或 false,
  "hard_constraints_summary": "不超过80字的硬约束核对说明（涵盖 noEngineReferences 与 U+25B6）",
  "risks": ["风险或建议1（不超过60字）"],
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


@dataclass(frozen=True)
class HardConstraintResult:
    no_engine_ok: bool
    no_engine_detail: str
    no_forbidden_char_ok: bool
    no_forbidden_char_detail: str

    @property
    def all_ok(self) -> bool:
        return self.no_engine_ok and self.no_forbidden_char_ok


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
        return "复核通过" if self.verdict == "PASS" else "待处理"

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
    else:
        latest_agent = ""
        latest_status = ""
        latest_next_owner = ""

    return BoardState(
        task_goal=task_goal,
        current_owner=current_owner,
        status=status,
        latest_agent=latest_agent,
        latest_status=latest_status,
        latest_next_owner=latest_next_owner,
    )


def should_auto_review(
    state: BoardState,
    review_owners: frozenset[str] = DEFAULT_REVIEW_OWNERS,
) -> bool:
    """Return True when TASK_BOARD.md is waiting for WorkBuddy/LocalReviewer review."""
    if state.status.strip() != REVIEW_TRIGGER_STATUS:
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
        out = _decode_bytes(proc.stdout).strip()
        err = _decode_bytes(proc.stderr).strip()
        if proc.returncode != 0:
            return f"[git exit {proc.returncode}] {err or out}".strip()
        return out
    except (OSError, subprocess.SubprocessError) as exc:
        return f"[git error] {exc}"


def check_hard_constraints(project_root: Path = PROJECT_ROOT) -> HardConstraintResult:
    """Deterministically verify noEngineReferences and absence of U+25B6 in recent changes."""
    asmdef_path = project_root / CORE_ASMDEF_REL_PATH
    no_engine_ok = False
    if not asmdef_path.is_file():
        no_engine_detail = f"未找到 {CORE_ASMDEF_REL_PATH}"
    else:
        try:
            data = json.loads(asmdef_path.read_text(encoding="utf-8-sig"))
            val = data.get("noEngineReferences")
            no_engine_ok = val is True
            no_engine_detail = (
                "StarGrid.Core.asmdef noEngineReferences=true（通过）"
                if no_engine_ok
                else f"StarGrid.Core.asmdef noEngineReferences={val!r}（违规）"
            )
        except (OSError, json.JSONDecodeError) as exc:
            no_engine_detail = f"解析 StarGrid.Core.asmdef 失败：{exc}"

    candidate_paths: set[str] = set()
    status_out = run_git(["status", "--porcelain"], cwd=project_root)
    for line in status_out.splitlines():
        if len(line) >= 4:
            rel = line[3:].strip()
            if " -> " in rel:
                rel = rel.split(" -> ", 1)[1].strip()
            rel = rel.strip('"')
            if rel:
                candidate_paths.add(rel)

    latest_files_out = run_git(
        ["show", "--name-only", "--pretty=format:", "HEAD"], cwd=project_root
    )
    for line in latest_files_out.splitlines():
        rel = line.strip().strip('"')
        if rel and not rel.startswith("[git "):
            candidate_paths.add(rel)

    offending: list[str] = []
    scanned_count = 0
    for rel in sorted(candidate_paths):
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
            f"在以下文件中发现禁用字符 {FORBIDDEN_CHAR_LABEL}：{', '.join(offending[:5])}"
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
    )


def collect_review_context(
    board_text: str,
    project_root: Path = PROJECT_ROOT,
) -> tuple[str, HardConstraintResult]:
    """Build the full review prompt payload and deterministic hard-constraint check."""
    git_status = run_git(["status", "--short"], cwd=project_root) or "（工作区干净）"
    git_log = run_git(["log", "-n", "3", "--oneline"], cwd=project_root) or "（无提交记录）"
    head_stat = run_git(["show", "--stat", "--oneline", "-n", "1"], cwd=project_root) or "（无）"
    diff_stat = run_git(["diff", "--stat"], cwd=project_root) or "（无未暂存代码 diff）"
    constraints = check_hard_constraints(project_root)

    user_prompt = (
        "请对以下 StarFormation 项目状态执行自动轻量复核，并严格按要求输出 JSON：\n\n"
        f"### 1. TASK_BOARD.md\n{_truncate_board(board_text)}\n\n"
        f"### 2. git status --short\n{_truncate_text(git_status, 1500)}\n\n"
        f"### 3. git log -n 3 --oneline\n{_truncate_text(git_log, 1000)}\n\n"
        f"### 4. 最新提交变更摘要 (git show --stat -n 1)\n{_truncate_text(head_stat, 1500)}\n\n"
        f"### 5. 工作区未暂存变更摘要 (git diff --stat)\n{_truncate_text(diff_stat, 1500)}\n\n"
        "### 6. 程序确定性硬约束预检结果\n"
        f"- noEngineReferences 检查：{constraints.no_engine_detail}\n"
        f"- {FORBIDDEN_CHAR_LABEL} 字符检查：{constraints.no_forbidden_char_detail}\n"
        f"- 硬约束总计：{'全部通过' if constraints.all_ok else '存在违规（必须判定 NEEDS_WORK）'}\n"
    )
    return user_prompt, constraints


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
        print(f"[错误] 调用 Ollama 超时（>{timeout} 秒），已跳过本次触发。")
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
    raw_text: str,
    constraints: HardConstraintResult,
) -> ReviewResult:
    """Parse Ollama review JSON and enforce deterministic hard-constraint guardrails."""
    obj = _extract_json_object(raw_text)
    if obj is None:
        compact = sanitize_forbidden_chars(" ".join(raw_text.split()))[:160]
        verdict = "NEEDS_WORK" if not constraints.all_ok else "NEEDS_WORK"
        return ReviewResult(
            verdict=verdict,
            checkpoints_passed=False,
            checkpoints_summary="模型未返回标准 JSON，请人工确认复核内容。",
            hard_constraints_ok=constraints.all_ok,
            hard_constraints_summary=(
                f"{constraints.no_engine_detail}；{constraints.no_forbidden_char_detail}"
            ),
            risks=[f"原始输出摘要：{compact}"],
            summary="自动复核输出解析失败，已保守置为待处理。",
        )

    raw_verdict = str(obj.get("verdict", "")).strip().upper()
    verdict = "PASS" if raw_verdict in {"PASS", "APPROVED", "OK", "复核通过"} else "NEEDS_WORK"
    checkpoints_passed = bool(obj.get("checkpoints_passed", verdict == "PASS"))
    checkpoints_summary = sanitize_forbidden_chars(
        str(obj.get("checkpoints_summary", "")).strip()
        or ("检查点核对通过" if checkpoints_passed else "检查点存在待确认项")
    )
    llm_hc_ok = bool(obj.get("hard_constraints_ok", constraints.all_ok))
    hard_constraints_ok = constraints.all_ok and llm_hc_ok
    hard_constraints_summary = sanitize_forbidden_chars(
        str(obj.get("hard_constraints_summary", "")).strip()
        or f"{constraints.no_engine_detail}；{constraints.no_forbidden_char_detail}"
    )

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
        or ("自动复核通过，满足硬约束与当前交接检查点。" if verdict == "PASS" else "自动复核发现待处理项。")
    )

    # Deterministic guardrail: never pass if disk hard-constraint check failed
    if not constraints.all_ok:
        verdict = "NEEDS_WORK"
        hard_constraints_ok = False
        hard_constraints_summary = (
            f"{constraints.no_engine_detail}；{constraints.no_forbidden_char_detail}"
        )
        if "硬约束未通过" not in summary:
            summary = f"硬约束未通过，已拦截为待处理。{summary}"

    return ReviewResult(
        verdict=verdict,
        checkpoints_passed=checkpoints_passed,
        checkpoints_summary=checkpoints_summary,
        hard_constraints_ok=hard_constraints_ok,
        hard_constraints_summary=hard_constraints_summary,
        risks=risks,
        summary=summary,
    )


def _replace_status_field(content: str, field_name: str, new_value: str) -> str:
    pattern = rf"(?m)^(-\s*\*\*{re.escape(field_name)}\*\*：).*$"
    replacement = rf"\g<1>{new_value}"
    updated, count = re.subn(pattern, replacement, content, count=1)
    return updated if count > 0 else content


def write_review_to_board(
    board_path: Path,
    lock_path: Path,
    expected_hash: str,
    review: ReviewResult,
    model: str,
) -> tuple[bool, int | None, str | None]:
    """Acquire lock, verify board unchanged, and append review result to TASK_BOARD.md."""
    with file_lock(lock_path, stale_seconds=60, wait_seconds=5.0):
        if not board_path.is_file():
            print(f"[错误] 写回失败，未找到文件：{board_path}")
            return False, None, None

        content = board_path.read_text(encoding="utf-8")
        current_hash = hashlib.sha256(content.encode("utf-8")).hexdigest()
        if current_hash != expected_hash:
            current_state = parse_board_state(content)
            if not should_auto_review(current_state):
                print("[提示] 写回前检测到 TASK_BOARD.md 已被其他进程更新且不再处于待复核状态，已取消写回。")
                return False, None, None

        new_status = review.target_status
        new_owner = review.target_next_owner
        content = _replace_status_field(content, "当前负责人", new_owner)
        content = _replace_status_field(content, "状态", new_status)

        timestamp = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        checkpoint_flag = "通过" if review.checkpoints_passed else "未通过"
        hc_flag = "通过" if review.hard_constraints_ok else "未通过"
        risks_text = "；".join(review.risks[:4])
        completed_line = sanitize_forbidden_chars(
            f"[自动复核/{model}] {review.summary}（检查点：{checkpoint_flag} - {review.checkpoints_summary}）"
        )
        notes_line = sanitize_forbidden_chars(
            f"硬约束（{hc_flag}）：{review.hard_constraints_summary} | 风险提示：{risks_text}"
        )

        entry = (
            f"- **[{timestamp}] LocalReviewer ({model})**（状态：{new_status} | 下一步：{new_owner}）：\n"
            f"  - 已完成事项：{completed_line}\n"
            f"  - 改动文件：无（自动轻量复核）\n"
            f"  - 遗留问题/注意点：{notes_line}\n"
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
    lock_path: Path = DEFAULT_LOCK_PATH,
    project_root: Path = PROJECT_ROOT,
) -> tuple[bool, int | None, str | None]:
    """Process a board update: auto-review if eligible, otherwise generate relay prompt.

    Returns (success, written_mtime_ns, written_hash).
    """
    if not board_text.strip():
        print("[警告] TASK_BOARD.md 当前为空，已跳过。")
        return False, None, None

    state = parse_board_state(board_text)
    if should_auto_review(state):
        print(
            f"[自动复核] 检测到状态={state.status}、负责人={state.current_owner}、"
            f"最新下一步={state.latest_next_owner}，启动本地 {model} 自动复核...",
            flush=True,
        )
        review_prompt, constraints = collect_review_context(
            board_text, project_root=project_root
        )
        raw_reply = call_ollama_chat(
            system_prompt=REVIEW_SYSTEM_PROMPT,
            user_prompt=review_prompt,
            model=model,
            ollama_url=ollama_url,
            timeout=timeout,
            expect_json=True,
        )
        if raw_reply is None:
            return False, None, None

        review = parse_review_response(raw_reply, constraints)
        written_mtime: int | None = None
        written_hash: str | None = None
        if not dry_run:
            ok, written_mtime, written_hash = write_review_to_board(
                board_path=board_path,
                lock_path=lock_path,
                expected_hash=board_hash,
                review=review,
                model=model,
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
            "监听 TASK_BOARD.md 变更：当处于“待复核”且负责人为 WorkBuddy/LocalReviewer 时，"
            "调用本地 Ollama 执行自动轻量复核并写回看板；其余场景生成交接口令并兜底通知。"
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
        help="仅演练自动复核并输出结论，不写回 TASK_BOARD.md。",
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
            lock_path=lock_path,
            project_root=PROJECT_ROOT,
        )
        return 0 if ok else 1

    print("[启动] StarFormation AI 自动复核 / 传话编排脚本已开始监听")
    print(f"  目标文件：{board_path}")
    print(f"  本地模型：{args.model} @ {args.ollama_url}")
    print(f"  自动复核触发：状态={REVIEW_TRIGGER_STATUS} 且 负责人/下一步 in {{WorkBuddy, LocalReviewer}}")
    print(
        f"  轮询间隔：{interval:g}s | 防抖：{debounce:g}s | "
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
