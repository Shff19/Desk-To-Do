"""Portable Windows desktop To-do widget.

Runs with the Python standard library only (Python 3.10+).  It intentionally
keeps task data local and uses Tk's native Windows window support for the
always-on-top task panel and sticky notes.
"""

from __future__ import annotations

import argparse
import copy
import json
import os
import sys
import time
import traceback
import uuid
import webbrowser
from datetime import date, datetime, timedelta
from pathlib import Path
from typing import Any, Callable

import tkinter as tk
import tkinter.font as tkfont
from tkinter import filedialog, messagebox, ttk


APP_NAME = "Desk Todo"
APP_VERSION = "2.5.3"
FONT = "Noto Sans CJK SC Regular"
FONT_CANDIDATES = ("思源黑体 CN Regular", "Source Han Sans CN Regular", "Noto Sans CJK SC Regular", "Microsoft YaHei UI")

BG = "#F2F1EC"
SURFACE = "#FCFBF8"
TEXT = "#192321"
MUTED = "#737C78"
BORDER = "#DEDCD4"
ACCENT = "#176B59"
ACCENT_SOFT = "#DDECE6"
DANGER = "#D95C4F"
SUCCESS = "#2E906B"
WIDGET_TRANSPARENT = "#080B12"
MAX_HISTORY = 500

WIDGET_THEMES: dict[str, dict[str, str]] = {
    "light": {
        "label": "极简浅色",
        "panel": "#F3F5F7",
        "row": "#FFFFFF",
        "row_hover": "#E8EDF2",
        "text": "#182230",
        "muted": "#667085",
        "accent": "#2563EB",
        "accent_text": "#FFFFFF",
        "bar": "#E9EDF2",
        "border": "#CBD5E1",
        "input": "#FFFFFF",
        "chip": "#E2E8F0",
        "chip_selected": "#D9E6FF",
        "note": "#FFF1C2",
        "note_text": "#765315",
        "danger": "#D92D20",
        "warning": "#B76E00",
        "success": "#16805D",
        "shortcut": "#E2E8F0",
        "shortcut_hover": "#CBD5E1",
    },
    "dark": {
        "label": "深邃黑",
        "panel": "#111315",
        "row": "#1B1E22",
        "row_hover": "#262A30",
        "text": "#F5F7FA",
        "muted": "#98A2B3",
        "accent": "#8AA4FF",
        "accent_text": "#111722",
        "bar": "#171A1E",
        "border": "#343A43",
        "input": "#F8FAFC",
        "chip": "#292E35",
        "chip_selected": "#364363",
        "note": "#352B19",
        "note_text": "#F4CD84",
        "danger": "#FF7B72",
        "warning": "#F2C66D",
        "success": "#65D6AD",
        "shortcut": "#292E35",
        "shortcut_hover": "#363C45",
    },
    "ocean": {
        "label": "海湾蓝",
        "panel": "#0C1B2A",
        "row": "#13283C",
        "row_hover": "#1B3650",
        "text": "#F3F8FC",
        "muted": "#91AAC0",
        "accent": "#4CC9F0",
        "accent_text": "#082030",
        "bar": "#102235",
        "border": "#294760",
        "input": "#F4F8FB",
        "chip": "#1D3850",
        "chip_selected": "#24506D",
        "note": "#332C1D",
        "note_text": "#F7D589",
        "danger": "#FF8A80",
        "warning": "#FFD080",
        "success": "#5DE0B2",
        "shortcut": "#1D3850",
        "shortcut_hover": "#294A64",
    },
    "violet": {
        "label": "柔雾紫",
        "panel": "#211A2A",
        "row": "#30263C",
        "row_hover": "#403250",
        "text": "#FAF7FC",
        "muted": "#B4A6C0",
        "accent": "#C4A7FF",
        "accent_text": "#241A33",
        "bar": "#291F34",
        "border": "#514260",
        "input": "#FAF8FC",
        "chip": "#3A2D48",
        "chip_selected": "#51406A",
        "note": "#3A2E22",
        "note_text": "#F3D18D",
        "danger": "#FF9292",
        "warning": "#F0C978",
        "success": "#75DBB4",
        "shortcut": "#3A2D48",
        "shortcut_hover": "#4B3A5D",
    },
}

WIDGET_VIEWS = ("today", "overdue", "week", "undated", "all")
TASK_SORTS = {
    "smart": "智能排序",
    "priority": "优先级",
    "due": "截止日期",
    "progress": "完成进度",
    "updated": "最近更新",
    "title": "事项名称",
}

STATUSES = ("未开始", "进行中", "已完成", "受阻")
PRIORITIES = ("低", "普通", "高", "紧急")
NOTE_COLORS = {
    "柔黄 · 普通提醒": "#FFF4B8",
    "浅红 · 紧急提醒": "#FFD6D6",
    "浅绿 · 已准备好": "#D9F7E6",
    "浅蓝 · 信息": "#DCE7FF",
    "浅紫 · 灵感": "#EBDDFF",
}


def default_data_path() -> Path:
    """Use LocalAppData on Windows without depending on a cloud account."""
    base = os.environ.get("LOCALAPPDATA")
    if not base:
        base = str(Path.cwd())
    return Path(base) / "DeskTodoWidget" / "desk-todo-portable.json"


def select_chinese_font(root: tk.Misc) -> str:
    installed = set(tkfont.families(root))
    return next((name for name in FONT_CANDIDATES if name in installed), "Microsoft YaHei UI")


def default_log_path() -> Path:
    return default_data_path().with_name("desk-todo-errors.log")


def now_iso() -> str:
    return datetime.now().isoformat(timespec="seconds")


def new_id() -> str:
    return str(uuid.uuid4())


def as_date(value: str | None) -> date | None:
    if not value:
        return None
    try:
        return date.fromisoformat(value)
    except (TypeError, ValueError):
        return None


def as_datetime(value: str | None) -> datetime | None:
    if not value:
        return None
    try:
        return datetime.fromisoformat(value)
    except (TypeError, ValueError):
        return None


def format_date(value: str | None) -> str:
    parsed = as_date(value)
    return parsed.strftime("%m/%d") if parsed else "—"


def format_datetime(value: str | None) -> str:
    parsed = as_datetime(value)
    return parsed.strftime("%m/%d %H:%M") if parsed else "未设提醒"


def relative_date_text(value: str | None, today: date | None = None) -> str:
    """Return a glanceable deadline label for the compact widget."""
    parsed = as_date(value)
    if parsed is None:
        return "无截止"
    delta = (parsed - (today or date.today())).days
    if delta < 0:
        return f"逾期 {abs(delta)} 天"
    if delta == 0:
        return "今天截止"
    if delta == 1:
        return "明天截止"
    if delta < 7:
        return f"{delta} 天后"
    return parsed.strftime("%m月%d日")


def clamp_int(value: Any, lower: int, upper: int, fallback: int) -> int:
    try:
        return max(lower, min(upper, int(value)))
    except (TypeError, ValueError):
        return fallback


def priority_rank(task: dict[str, Any]) -> int:
    return {"紧急": 0, "高": 1, "普通": 2, "低": 3}.get(task.get("priority"), 2)


def is_completed(task: dict[str, Any]) -> bool:
    return task.get("status") == "已完成"


def is_overdue(task: dict[str, Any], today: date | None = None) -> bool:
    due = as_date(task.get("due_date"))
    return not is_completed(task) and due is not None and due < (today or date.today())


def is_due_today(task: dict[str, Any], today: date | None = None) -> bool:
    due = as_date(task.get("due_date"))
    return not is_completed(task) and due == (today or date.today())


def blank_state() -> dict[str, Any]:
    return {
        "schema_version": 3,
        "tasks": [],
        "shortcuts": [],
        "notes": [],
        "history": [],
        "settings": {
            "widget_visible": True,
            "widget_locked": False,
            "widget_position": [72, 120],
            "widget_view": "all",
            "widget_theme": "light",
            "widget_opacity": 94,
            "widget_background_opacity": 28,
            "widget_content_opacity": 100,
            "widget_title_lines": 2,
            "widget_item_filter": "",
            "widget_category_filter": "",
            "widget_shortcut_ids": [],
            "widget_shortcuts_initialized": False,
            "task_sort": "smart",
        },
    }


def normalize_history_item(raw: Any) -> dict[str, Any]:
    raw = raw if isinstance(raw, dict) else {}
    return {
        "id": str(raw.get("id") or new_id()),
        "timestamp": str(raw.get("timestamp") or now_iso()),
        "action": str(raw.get("action") or "更新"),
        "title": str(raw.get("title") or "未命名事项"),
        "detail": str(raw.get("detail") or ""),
        "entity_type": str(raw.get("entity_type") or "task"),
        "entity_id": str(raw.get("entity_id") or ""),
    }


def normalize_task(raw: Any) -> dict[str, Any]:
    raw = raw if isinstance(raw, dict) else {}
    status = raw.get("status") if raw.get("status") in STATUSES else "未开始"
    progress = clamp_int(raw.get("progress"), 0, 100, 0)
    step_total = clamp_int(raw.get("step_total"), 0, 99, 0)
    step_current = clamp_int(raw.get("step_current"), 0, step_total, 0) if step_total else 0
    if step_total:
        progress = round(step_current * 100 / step_total)
    if status == "已完成":
        progress = 100
        step_current = step_total
    start = as_date(str(raw.get("start_date") or ""))
    due = as_date(str(raw.get("due_date") or ""))
    if start and due and due < start:
        due = None
    reminder = as_datetime(str(raw.get("reminder_at") or ""))
    return {
        "id": str(raw.get("id") or new_id()),
        "title": str(raw.get("title") or "").strip(),
        "project": str(raw.get("project") or "").strip(),
        "category": str(raw.get("category") or "").strip(),
        "start_date": start.isoformat() if start else "",
        "due_date": due.isoformat() if due else "",
        "reminder_at": reminder.isoformat(timespec="minutes") if reminder else "",
        "reminder_sent": bool(raw.get("reminder_sent", False)),
        "progress": progress,
        "step_current": step_current,
        "step_total": step_total,
        "status": status,
        "priority": raw.get("priority") if raw.get("priority") in PRIORITIES else "普通",
        "notes": str(raw.get("notes") or "").strip(),
        "show_on_widget": bool(raw.get("show_on_widget", True)),
        "created_at": str(raw.get("created_at") or now_iso()),
        "updated_at": str(raw.get("updated_at") or now_iso()),
    }


def normalize_shortcut(raw: Any) -> dict[str, Any]:
    raw = raw if isinstance(raw, dict) else {}
    icon = str(raw.get("icon") or "↗").strip() or "↗"
    return {
        "id": str(raw.get("id") or new_id()),
        "name": str(raw.get("name") or "").strip(),
        "target": str(raw.get("target") or "").strip(),
        "icon": icon,
        "created_at": str(raw.get("created_at") or now_iso()),
    }


def normalize_note(raw: Any) -> dict[str, Any]:
    raw = raw if isinstance(raw, dict) else {}
    color = str(raw.get("color") or "#FFF4B8")
    if color not in NOTE_COLORS.values():
        color = "#FFF4B8"
    position = raw.get("position")
    if not isinstance(position, list) or len(position) != 2:
        position = [360, 160]
    left = clamp_int(position[0], -300, 5000, 360)
    top = clamp_int(position[1], 0, 3000, 160)
    return {
        "id": str(raw.get("id") or new_id()),
        "title": str(raw.get("title") or "提醒").strip() or "提醒",
        "content": str(raw.get("content") or "").strip(),
        "color": color,
        "desktop_visible": bool(raw.get("desktop_visible", True)),
        "pin_on_top": bool(raw.get("pin_on_top", True)),
        "position": [left, top],
        "created_at": str(raw.get("created_at") or now_iso()),
        "updated_at": str(raw.get("updated_at") or now_iso()),
    }


def normalize_state(raw: Any) -> dict[str, Any]:
    state = blank_state()
    raw = raw if isinstance(raw, dict) else {}
    state["schema_version"] = max(3, clamp_int(raw.get("schema_version"), 1, 99, 3))
    raw_tasks = raw.get("tasks", [])
    raw_shortcuts = raw.get("shortcuts", [])
    raw_notes = raw.get("notes", [])
    raw_history = raw.get("history", [])
    state["tasks"] = [normalize_task(item) for item in (raw_tasks if isinstance(raw_tasks, list) else []) if isinstance(item, dict)]
    state["shortcuts"] = [normalize_shortcut(item) for item in (raw_shortcuts if isinstance(raw_shortcuts, list) else []) if isinstance(item, dict)]
    state["notes"] = [normalize_note(item) for item in (raw_notes if isinstance(raw_notes, list) else []) if isinstance(item, dict)]
    state["history"] = [
        normalize_history_item(item)
        for item in (raw_history if isinstance(raw_history, list) else [])[-MAX_HISTORY:]
        if isinstance(item, dict)
    ]
    settings = raw.get("settings") if isinstance(raw.get("settings"), dict) else {}
    position = settings.get("widget_position")
    if not isinstance(position, list) or len(position) != 2:
        position = [72, 120]
    shortcut_ids = settings.get("widget_shortcut_ids", [])
    if not isinstance(shortcut_ids, list):
        shortcut_ids = []
    valid_shortcut_ids = {item["id"] for item in state["shortcuts"]}
    shortcut_ids = [str(item) for item in shortcut_ids if str(item) in valid_shortcut_ids][:4]
    legacy_opacity = clamp_int(settings.get("widget_opacity"), 55, 100, 94)
    state["settings"] = {
        "widget_visible": bool(settings.get("widget_visible", True)),
        "widget_locked": bool(settings.get("widget_locked", False)),
        "widget_position": [clamp_int(position[0], -300, 5000, 72), clamp_int(position[1], 0, 3000, 120)],
        "widget_view": settings.get("widget_view") if settings.get("widget_view") in WIDGET_VIEWS else "all",
        "widget_theme": settings.get("widget_theme") if settings.get("widget_theme") in WIDGET_THEMES else "light",
        "widget_opacity": legacy_opacity,
        "widget_background_opacity": clamp_int(settings.get("widget_background_opacity"), 0, 100, 28),
        "widget_content_opacity": clamp_int(settings.get("widget_content_opacity"), 35, 100, legacy_opacity),
        "widget_title_lines": clamp_int(settings.get("widget_title_lines"), 1, 3, 2),
        "widget_item_filter": str(settings.get("widget_item_filter") or "").strip(),
        "widget_category_filter": str(settings.get("widget_category_filter") or "").strip(),
        "widget_shortcut_ids": shortcut_ids,
        "widget_shortcuts_initialized": bool(settings.get("widget_shortcuts_initialized", False)),
        "task_sort": settings.get("task_sort") if settings.get("task_sort") in TASK_SORTS else "smart",
    }
    return state


class JsonStore:
    """A small atomic local store; corrupt data is copied aside rather than discarded."""

    def __init__(self, path: Path):
        self.path = path
        self.warning = ""

    def load(self) -> dict[str, Any]:
        if not self.path.exists():
            return blank_state()
        try:
            with self.path.open("r", encoding="utf-8") as handle:
                return normalize_state(json.load(handle))
        except (OSError, UnicodeDecodeError, json.JSONDecodeError) as exc:
            self.warning = f"无法读取旧数据（{exc.__class__.__name__}），已保留原文件并建立空白清单。"
            try:
                backup = self.path.with_name(
                    f"{self.path.stem}.unreadable-{datetime.now():%Y%m%d-%H%M%S}{self.path.suffix}"
                )
                self.path.replace(backup)
            except OSError:
                pass
            return blank_state()

    def save(self, state: dict[str, Any]) -> None:
        state = normalize_state(state)
        self.path.parent.mkdir(parents=True, exist_ok=True)
        temporary = self.path.with_name(f".{self.path.name}.{uuid.uuid4().hex}.tmp")
        try:
            with temporary.open("w", encoding="utf-8", newline="\n") as handle:
                json.dump(state, handle, ensure_ascii=False, indent=2)
                handle.flush()
                os.fsync(handle.fileno())
            os.replace(temporary, self.path)
        finally:
            try:
                temporary.unlink(missing_ok=True)
            except OSError:
                pass


class TaskEditor(tk.Toplevel):
    def __init__(
        self,
        app: "DeskTodoApp",
        task: dict[str, Any] | None,
        draft: dict[str, Any] | None = None,
        owner: tk.Misc | None = None,
    ):
        owner = owner or app.visible_owner()
        super().__init__(owner)
        self.app = app
        self.source = copy.deepcopy(task) if task else None
        self.title("待办详情")
        self.configure(bg=BG)
        self.geometry("540x680")
        self.minsize(500, 630)
        self.transient(owner)

        initial = normalize_task(draft or task or {})
        self.title_var = tk.StringVar(value=initial.get("title", ""))
        self.project_var = tk.StringVar(value=initial.get("project", ""))
        self.category_var = tk.StringVar(value=initial.get("category", ""))
        self.start_var = tk.StringVar(value=initial.get("start_date", ""))
        self.due_var = tk.StringVar(value=initial.get("due_date", ""))
        self.reminder_var = tk.StringVar(value=initial.get("reminder_at", ""))
        self.status_var = tk.StringVar(value=initial.get("status", "未开始"))
        self.priority_var = tk.StringVar(value=initial.get("priority", "普通"))
        self.progress_var = tk.IntVar(value=clamp_int(initial.get("progress"), 0, 100, 0))
        self.step_current_var = tk.IntVar(value=clamp_int(initial.get("step_current"), 0, 99, 0))
        self.step_total_var = tk.IntVar(value=clamp_int(initial.get("step_total"), 0, 99, 0))
        self.show_widget_var = tk.BooleanVar(value=bool(initial.get("show_on_widget", True)))
        self.progress_text = tk.StringVar(value=f"{self.progress_var.get()}%")

        card = tk.Frame(self, bg=SURFACE, highlightbackground=BORDER, highlightthickness=1)
        card.pack(fill="both", expand=True, padx=20, pady=(20, 10))
        # Reserve the bottom action bar even on a short laptop screen; the save action must never scroll away.
        card.pack_propagate(False)
        body = tk.Frame(card, bg=SURFACE)
        body.pack(fill="both", expand=True, padx=24, pady=22)

        tk.Label(body, text="新建待办" if task is None else "编辑待办", font=(FONT, 19, "bold"), bg=SURFACE, fg=TEXT).grid(
            row=0, column=0, columnspan=3, sticky="w"
        )
        tk.Label(
            body,
            text="补全事项、分类、日期、提醒和备注，让悬浮窗真正替你盯住下一步。",
            font=(FONT, 10), bg=SURFACE, fg=MUTED,
        ).grid(row=1, column=0, columnspan=3, sticky="w", pady=(5, 18))

        self._label(body, "待办名称 *", 2, 0, columnspan=3)
        title_entry = self._entry(body, self.title_var, 3, 0, columnspan=3)
        title_entry.focus_set()

        self._label(body, "事项", 4, 0)
        self._label(body, "类别", 4, 2)
        self._combo(body, self.project_var, self.app.projects(), 5, 0)
        self._combo(body, self.category_var, self.app.categories(), 5, 2)

        self._label(body, "开始日期", 6, 0)
        self._label(body, "结束 / 截止日期", 6, 2)
        self._entry(body, self.start_var, 7, 0, tooltip="YYYY-MM-DD，例如 2026-08-27")
        self._entry(body, self.due_var, 7, 2, tooltip="YYYY-MM-DD，例如 2026-08-30")

        self._label(body, "提醒时间（可选）", 8, 0, columnspan=3)
        self._entry(body, self.reminder_var, 9, 0, columnspan=3, tooltip="YYYY-MM-DD HH:MM，例如 2026-08-27 09:30")

        self._label(body, "状态", 10, 0)
        self._label(body, "优先级", 10, 2)
        self._combo(body, self.status_var, list(STATUSES), 11, 0, readonly=True)
        self._combo(body, self.priority_var, list(PRIORITIES), 11, 2, readonly=True)

        self._label(body, "完成进度", 12, 0)
        tk.Label(body, textvariable=self.progress_text, font=(FONT, 13, "bold"), bg=SURFACE, fg=ACCENT).grid(row=12, column=2, sticky="e")
        scale = tk.Scale(
            body, variable=self.progress_var, from_=0, to=100, resolution=5, orient="horizontal",
            command=lambda value: self.progress_text.set(f"{round(float(value))}%"), bg=SURFACE,
            fg=TEXT, highlightthickness=0, troughcolor=ACCENT_SOFT, activebackground=ACCENT,
        )
        scale.grid(row=13, column=0, columnspan=3, sticky="ew", pady=(0, 7))

        self._label(body, "持续事项步骤（可选）", 14, 0, columnspan=3)
        step_row = tk.Frame(body, bg=SURFACE)
        step_row.grid(row=15, column=0, columnspan=3, sticky="ew", pady=(0, 5))
        tk.Label(step_row, text="当前", font=(FONT, 9), bg=SURFACE, fg=MUTED).pack(side="left")
        current_spin = tk.Spinbox(
            step_row, from_=0, to=99, textvariable=self.step_current_var, width=5,
            font=(FONT, 10), bg="#FFFFFF", fg=TEXT, relief="solid", bd=1,
        )
        current_spin.pack(side="left", padx=(6, 16), ipady=2)
        tk.Label(step_row, text="总步骤", font=(FONT, 9), bg=SURFACE, fg=MUTED).pack(side="left")
        total_spin = tk.Spinbox(
            step_row, from_=0, to=99, textvariable=self.step_total_var, width=5,
            font=(FONT, 10), bg="#FFFFFF", fg=TEXT, relief="solid", bd=1,
        )
        total_spin.pack(side="left", padx=(6, 10), ipady=2)
        tk.Label(step_row, text="例如 2 / 5；设为 0 则只使用百分比", font=(FONT, 8), bg=SURFACE, fg=MUTED).pack(side="left")
        for variable in (self.step_current_var, self.step_total_var):
            variable.trace_add("write", self._sync_step_progress)

        tk.Checkbutton(
            body, text="在桌面悬浮窗中显示此待办", variable=self.show_widget_var, font=(FONT, 10),
            bg=SURFACE, fg=TEXT, activebackground=SURFACE, selectcolor=SURFACE,
        ).grid(row=16, column=0, columnspan=3, sticky="w", pady=(1, 12))

        self._label(body, "备注", 17, 0, columnspan=3)
        self.notes_box = tk.Text(body, height=3, font=(FONT, 10), bg="#FFFFFF", fg=TEXT, relief="solid", bd=1, highlightthickness=0)
        self.notes_box.grid(row=18, column=0, columnspan=3, sticky="nsew", pady=(5, 0))
        self.notes_box.insert("1.0", initial.get("notes", ""))

        body.grid_columnconfigure(0, weight=1)
        body.grid_columnconfigure(1, minsize=16)
        body.grid_columnconfigure(2, weight=1)
        body.grid_rowconfigure(18, weight=0)

        footer = tk.Frame(self, bg=BG)
        footer.pack(fill="x", padx=20, pady=(0, 20))
        self.app.button(footer, "取消", self.destroy, kind="ghost").pack(side="right")
        self.save_button = self.app.button(footer, "保存待办", self.save, kind="primary")
        self.save_button.pack(side="right", padx=(0, 8))
        self.bind("<Control-s>", lambda _: self.save())
        self.bind("<Escape>", lambda _: self.destroy())
        self.app.present_dialog(self, title_entry, "task")

    def _label(self, parent: tk.Misc, text: str, row: int, column: int, columnspan: int = 1) -> None:
        tk.Label(parent, text=text, font=(FONT, 10, "bold"), bg=SURFACE, fg=TEXT).grid(
            row=row, column=column, columnspan=columnspan, sticky="w", pady=(10 if row > 2 else 0, 5)
        )

    def _entry(self, parent: tk.Misc, variable: tk.StringVar, row: int, column: int, columnspan: int = 1, tooltip: str = "") -> tk.Entry:
        entry = tk.Entry(parent, textvariable=variable, font=(FONT, 10), bg="#FFFFFF", fg=TEXT, relief="solid", bd=1, highlightthickness=0)
        entry.grid(row=row, column=column, columnspan=columnspan, sticky="ew", pady=(0, 3))
        if tooltip:
            entry.insert(0, "")
            self.app.attach_hint(entry, tooltip)
        return entry

    def _combo(self, parent: tk.Misc, variable: tk.StringVar, values: list[str], row: int, column: int, readonly: bool = False) -> None:
        combo = ttk.Combobox(parent, textvariable=variable, values=values, font=(FONT, 10), state="readonly" if readonly else "normal")
        combo.grid(row=row, column=column, sticky="ew", pady=(0, 3))

    def _sync_step_progress(self, *_args: Any) -> None:
        try:
            total_raw = self.step_total_var.get()
            current_raw = self.step_current_var.get()
        except tk.TclError:
            return
        total = clamp_int(total_raw, 0, 99, 0)
        if not total:
            return
        current = clamp_int(current_raw, 0, total, 0)
        progress = round(current * 100 / total)
        self.progress_var.set(progress)
        self.progress_text.set(f"{progress}%")

    def save(self) -> None:
        title = self.title_var.get().strip()
        if not title:
            messagebox.showinfo("待办详情", "请填写待办名称。", parent=self)
            return

        start = self.app.validate_date(self.start_var.get().strip(), "开始日期", self)
        if start is False:
            return
        due = self.app.validate_date(self.due_var.get().strip(), "结束 / 截止日期", self)
        if due is False:
            return
        if start and due and due < start:
            messagebox.showwarning("待办详情", "结束日期不能早于开始日期。", parent=self)
            return
        reminder = self.app.validate_datetime(self.reminder_var.get().strip(), self)
        if reminder is False:
            return

        old_reminder = self.source.get("reminder_at", "") if self.source else ""
        try:
            step_total_raw = self.step_total_var.get()
            step_current_raw = self.step_current_var.get()
        except tk.TclError:
            messagebox.showinfo("待办详情", "步骤请填写 0 到 99 的整数。", parent=self)
            return
        step_total = clamp_int(step_total_raw, 0, 99, 0)
        step_current = clamp_int(step_current_raw, 0, step_total, 0) if step_total else 0
        progress = round(step_current * 100 / step_total) if step_total else self.progress_var.get()
        status = self.status_var.get()
        if step_total and step_current >= step_total:
            status = "已完成"
        elif step_current and status == "未开始":
            status = "进行中"
        task = {
            "id": self.source.get("id") if self.source else new_id(),
            "title": title,
            "project": self.project_var.get().strip(),
            "category": self.category_var.get().strip(),
            "start_date": start.isoformat() if start else "",
            "due_date": due.isoformat() if due else "",
            "reminder_at": reminder.isoformat(timespec="minutes") if reminder else "",
            "reminder_sent": bool(self.source.get("reminder_sent")) if self.source else False,
            "progress": progress,
            "step_current": step_current,
            "step_total": step_total,
            "status": status,
            "priority": self.priority_var.get(),
            "notes": self.notes_box.get("1.0", "end-1c").strip(),
            "show_on_widget": self.show_widget_var.get(),
            "created_at": self.source.get("created_at") if self.source else now_iso(),
            "updated_at": now_iso(),
        }
        if task["reminder_at"] != old_reminder:
            task["reminder_sent"] = False
        if self.app.commit_task(normalize_task(task)):
            self.save_button.configure(text="已保存 ✓", state="disabled")
            self.after(220, self.destroy)


class NoteEditor(tk.Toplevel):
    def __init__(self, app: "DeskTodoApp", note: dict[str, Any] | None, owner: tk.Misc | None = None):
        owner = owner or app.visible_owner()
        super().__init__(owner)
        self.app = app
        self.source = copy.deepcopy(note) if note else None
        self.title("醒目便签")
        self.configure(bg=BG)
        self.geometry("560x610")
        self.minsize(540, 570)
        self.resizable(True, True)
        self.transient(owner)

        draft = note or normalize_note({})
        self.title_var = tk.StringVar(value=draft.get("title", "提醒"))
        self.color_label_var = tk.StringVar(value=self._color_label(draft.get("color", "#FFF4B8")))
        self.desktop_var = tk.BooleanVar(value=draft.get("desktop_visible", True))
        self.pin_var = tk.BooleanVar(value=draft.get("pin_on_top", True))

        footer = tk.Frame(self, bg=BG)
        footer.pack(fill="x", side="bottom", padx=20, pady=(0, 20))
        self.app.button(footer, "取消", self.destroy, kind="ghost").pack(side="right")
        self.save_button = self.app.button(footer, "保存并生成便签", self.save, kind="primary")
        self.save_button.pack(side="right", padx=(0, 8))
        card = tk.Frame(self, bg=SURFACE, highlightbackground=BORDER, highlightthickness=1)
        card.pack(fill="both", expand=True, padx=20, pady=(20, 10))
        body = tk.Frame(card, bg=SURFACE)
        body.pack(fill="both", expand=True, padx=24, pady=22)
        tk.Label(body, text="新建醒目便签" if note is None else "编辑醒目便签", font=(FONT, 19, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w")
        tk.Label(body, text="放入必须一眼看见的提示；它可以单独固定在桌面上。", font=(FONT, 10), bg=SURFACE, fg=MUTED).pack(anchor="w", pady=(5, 18))
        tk.Label(body, text="标题", font=(FONT, 10, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w")
        title = tk.Entry(body, textvariable=self.title_var, font=(FONT, 10), bg="white", relief="solid", bd=1)
        title.pack(fill="x", pady=(6, 15))
        title.focus_set()
        tk.Label(body, text="醒目颜色", font=(FONT, 10, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w")
        ttk.Combobox(body, textvariable=self.color_label_var, values=list(NOTE_COLORS), state="readonly", font=(FONT, 10)).pack(fill="x", pady=(6, 15))
        tk.Label(body, text="内容", font=(FONT, 10, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w")
        self.content_box = tk.Text(body, height=7, font=(FONT, 10), bg="white", fg=TEXT, relief="solid", bd=1)
        self.content_box.pack(fill="both", expand=True, pady=(6, 12))
        self.content_box.insert("1.0", draft.get("content", ""))
        tk.Checkbutton(body, text="在桌面显示这张便签", variable=self.desktop_var, font=(FONT, 10), bg=SURFACE, fg=TEXT, activebackground=SURFACE, selectcolor=SURFACE).pack(anchor="w", pady=(0, 6))
        tk.Checkbutton(body, text="始终置顶（适合重要提醒）", variable=self.pin_var, font=(FONT, 10), bg=SURFACE, fg=TEXT, activebackground=SURFACE, selectcolor=SURFACE).pack(anchor="w")

        self.bind("<Control-s>", lambda _: self.save())
        self.bind("<Escape>", lambda _: self.destroy())
        self.app.present_dialog(self, title, "note")

    @staticmethod
    def _color_label(color: str) -> str:
        for label, value in NOTE_COLORS.items():
            if value == color:
                return label
        return next(iter(NOTE_COLORS))

    def save(self) -> None:
        note = {
            "id": self.source.get("id") if self.source else new_id(),
            "title": self.title_var.get().strip() or "提醒",
            "content": self.content_box.get("1.0", "end-1c").strip(),
            "color": NOTE_COLORS.get(self.color_label_var.get(), "#FFF4B8"),
            "desktop_visible": self.desktop_var.get(),
            "pin_on_top": self.pin_var.get(),
            "position": self.source.get("position", [360, 160]) if self.source else [360, 160],
            "created_at": self.source.get("created_at") if self.source else now_iso(),
            "updated_at": now_iso(),
        }
        if self.app.commit_note(normalize_note(note)):
            self.save_button.configure(text="已保存 ✓", state="disabled")
            self.after(220, self.destroy)


class ShortcutEditor(tk.Toplevel):
    def __init__(self, app: "DeskTodoApp", shortcut: dict[str, Any] | None, owner: tk.Misc | None = None):
        owner = owner or app.visible_owner()
        super().__init__(owner)
        self.app = app
        self.source = copy.deepcopy(shortcut) if shortcut else None
        self.title("快捷启动")
        self.configure(bg=BG)
        self.geometry("560x470")
        self.minsize(540, 440)
        self.resizable(True, True)
        self.transient(owner)

        draft = shortcut or normalize_shortcut({})
        self.name_var = tk.StringVar(value=draft.get("name", ""))
        self.icon_var = tk.StringVar(value=draft.get("icon", "↗"))
        self.target_var = tk.StringVar(value=draft.get("target", ""))
        footer = tk.Frame(self, bg=BG)
        footer.pack(fill="x", side="bottom", padx=20, pady=(0, 20))
        self.app.button(footer, "取消", self.destroy, kind="ghost").pack(side="right")
        self.save_button = self.app.button(footer, "保存并添加启动项", self.save, kind="primary")
        self.save_button.pack(side="right", padx=(0, 8))
        card = tk.Frame(self, bg=SURFACE, highlightbackground=BORDER, highlightthickness=1)
        card.pack(fill="both", expand=True, padx=20, pady=(20, 10))
        body = tk.Frame(card, bg=SURFACE)
        body.pack(fill="both", expand=True, padx=24, pady=22)
        tk.Label(body, text="添加快捷启动" if shortcut is None else "编辑快捷启动", font=(FONT, 19, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w")
        tk.Label(body, text="支持 HTTPS 网址、文件夹、应用程序和文件。右键图标可再次编辑或删除。", font=(FONT, 10), bg=SURFACE, fg=MUTED, wraplength=430, justify="left").pack(anchor="w", pady=(5, 18))
        self._label(body, "名称 *")
        name_entry = self._entry(body, self.name_var)
        name_entry.focus_set()
        self._label(body, "图标（一个 Emoji 或字符）")
        self._entry(body, self.icon_var)
        self._label(body, "网址或文件路径 *")
        target_row = tk.Frame(body, bg=SURFACE)
        target_row.pack(fill="x", pady=(5, 0))
        tk.Entry(target_row, textvariable=self.target_var, font=(FONT, 10), bg="white", relief="solid", bd=1).pack(side="left", fill="x", expand=True)
        self.app.button(target_row, "浏览…", self.browse, kind="ghost").pack(side="left", padx=(8, 0))
        self.app.attach_hint(target_row, "也可手动输入如 https://www.example.com 或 D:\\Apps\\Tool.exe")

        self.bind("<Control-s>", lambda _: self.save())
        self.bind("<Escape>", lambda _: self.destroy())
        self.app.present_dialog(self, name_entry, "shortcut")

    def _label(self, parent: tk.Misc, text: str) -> None:
        tk.Label(parent, text=text, font=(FONT, 10, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w", pady=(10, 0))

    def _entry(self, parent: tk.Misc, variable: tk.StringVar) -> tk.Entry:
        entry = tk.Entry(parent, textvariable=variable, font=(FONT, 10), bg="white", relief="solid", bd=1)
        entry.pack(fill="x", pady=(5, 0))
        return entry

    def browse(self) -> None:
        path = filedialog.askopenfilename(parent=self, title="选择应用程序或文件")
        if path:
            self.target_var.set(path)

    def save(self) -> None:
        name = self.name_var.get().strip()
        target = self.target_var.get().strip()
        if not name or not target:
            messagebox.showinfo("快捷启动", "请填写名称和网址或文件路径。", parent=self)
            return
        shortcut = {
            "id": self.source.get("id") if self.source else new_id(),
            "name": name,
            "icon": self.icon_var.get().strip() or "↗",
            "target": target,
            "created_at": self.source.get("created_at") if self.source else now_iso(),
        }
        if self.app.commit_shortcut(normalize_shortcut(shortcut)):
            self.save_button.configure(text="已保存 ✓", state="disabled")
            self.after(220, self.destroy)


class StickyNoteWindow(tk.Toplevel):
    def __init__(self, app: "DeskTodoApp", note: dict[str, Any]):
        super().__init__(app.root)
        self.app = app
        self.note_id = note["id"]
        self._drag_origin: tuple[int, int] | None = None
        self._position_job: str | None = None
        self.overrideredirect(True)
        self.attributes("-topmost", bool(note.get("pin_on_top", True)))
        self.configure(bg=note["color"])
        self.geometry(f"280x220+{note['position'][0]}+{note['position'][1]}")
        self.minsize(210, 150)
        self.protocol("WM_DELETE_WINDOW", self.hide_note)
        self.bind("<Configure>", self._on_configure)
        self.render(note)

    def render(self, note: dict[str, Any]) -> None:
        color = note["color"]
        self.attributes("-topmost", bool(note.get("pin_on_top", True)))
        self.configure(bg=color)
        for child in self.winfo_children():
            child.destroy()

        header = tk.Frame(self, bg=color)
        header.pack(fill="x", padx=1, pady=(1, 0))
        title = tk.Label(header, text=note["title"], font=(FONT, 11, "bold"), bg=color, fg=TEXT, anchor="w")
        title.pack(side="left", fill="x", expand=True, padx=(12, 0), pady=9)
        edit_button = self.app.button(header, "✎", lambda: self.app.edit_note_by_id(self.note_id), kind="transparent", small=True)
        edit_button.configure(bg=color, activebackground=color)
        edit_button.pack(side="right", padx=(0, 1), pady=4)
        hide_button = self.app.button(header, "×", self.hide_note, kind="transparent", small=True)
        hide_button.configure(bg=color, activebackground=color)
        hide_button.pack(side="right", pady=4)
        content = tk.Label(self, text=note["content"] or "（空白便签）", font=(FONT, 10), bg=color, fg=TEXT, anchor="nw", justify="left", wraplength=248)
        content.pack(fill="both", expand=True, padx=13, pady=(7, 2))
        footer = tk.Label(self, text="双击编辑 · 可拖动", font=(FONT, 8), bg=color, fg="#6C6870", anchor="w")
        footer.pack(fill="x", padx=13, pady=(0, 7))
        for widget in (header, title, content, footer):
            widget.bind("<ButtonPress-1>", self._drag_start)
            widget.bind("<B1-Motion>", self._drag_motion)
            widget.bind("<Double-Button-1>", lambda _: self.app.edit_note_by_id(self.note_id))

    def _drag_start(self, event: tk.Event[Any]) -> None:
        self._drag_origin = (event.x_root - self.winfo_x(), event.y_root - self.winfo_y())

    def _drag_motion(self, event: tk.Event[Any]) -> None:
        if self._drag_origin is None:
            return
        left = event.x_root - self._drag_origin[0]
        top = max(0, event.y_root - self._drag_origin[1])
        self.geometry(f"+{left}+{top}")

    def _on_configure(self, _event: tk.Event[Any]) -> None:
        if self._position_job:
            self.after_cancel(self._position_job)
        self._position_job = self.after(650, self._save_position)

    def _save_position(self) -> None:
        self._position_job = None
        self.app.persist_note_position(self.note_id, self.winfo_x(), self.winfo_y())

    def hide_note(self) -> None:
        self.app.hide_note_on_desktop(self.note_id)


class GlassBackdrop(tk.Toplevel):
    """A rounded tint that also proxies clicks through transparent content pixels."""

    def __init__(self, owner: "FloatingWidget"):
        super().__init__(owner.app.root)
        self.owner = owner
        self.overrideredirect(True)
        self.configure(bg=WIDGET_TRANSPARENT)
        try:
            self.attributes("-transparentcolor", WIDGET_TRANSPARENT)
        except tk.TclError:
            pass
        self.attributes("-topmost", True)
        self.canvas = tk.Canvas(self, bg=WIDGET_TRANSPARENT, bd=0, highlightthickness=0)
        self.canvas.pack(fill="both", expand=True)
        self.canvas.bind("<Button-1>", lambda event: self.owner.forward_background_pointer(event, "left"))
        self.canvas.bind("<Button-3>", lambda event: self.owner.forward_background_pointer(event, "right"))
        self.canvas.bind("<MouseWheel>", lambda event: self.owner.forward_background_pointer(event, "wheel"))
        self.canvas.bind("<B1-Motion>", lambda event: self.owner.forward_background_pointer(event, "drag"))
        self.withdraw()

    def _apply_layered_opacity(self, opacity: int) -> None:
        try:
            self.attributes("-alpha", max(0.01, min(1.0, opacity / 100)))
        except tk.TclError:
            pass

    def _apply_rounded_region(self, width: int, height: int) -> None:
        if os.name != "nt":
            return
        try:
            import ctypes
            hwnd = ctypes.windll.user32.GetParent(self.winfo_id()) or self.winfo_id()
            region = ctypes.windll.gdi32.CreateRoundRectRgn(5, 5, width - 5, height - 5, 44, 44)
            if region and not ctypes.windll.user32.SetWindowRgn(hwnd, region, True):
                ctypes.windll.gdi32.DeleteObject(region)
        except (AttributeError, OSError, tk.TclError):
            pass

    def _stack_behind_owner(self) -> None:
        if os.name != "nt":
            try:
                self.lower(self.owner)
                self.owner.lift(self)
            except tk.TclError:
                pass
            return
        try:
            import ctypes
            user32 = ctypes.windll.user32
            background_hwnd = user32.GetParent(self.winfo_id()) or self.winfo_id()
            content_hwnd = user32.GetParent(self.owner.winfo_id()) or self.owner.winfo_id()
            flags = 0x1 | 0x2 | 0x10 | 0x40  # No move, no resize, no activate, keep shown.
            user32.SetWindowPos.argtypes = (
                ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int, ctypes.c_int,
                ctypes.c_int, ctypes.c_int, ctypes.c_uint,
            )
            user32.SetWindowPos(ctypes.c_void_p(content_hwnd), ctypes.c_void_p(-1), 0, 0, 0, 0, flags)
        except (AttributeError, OSError, tk.TclError):
            self.owner.lift()

    def is_directly_behind_owner(self) -> bool:
        if os.name != "nt":
            return True
        try:
            import ctypes
            user32 = ctypes.windll.user32
            background_hwnd = user32.GetParent(self.winfo_id()) or self.winfo_id()
            content_hwnd = user32.GetParent(self.owner.winfo_id()) or self.owner.winfo_id()
            user32.GetWindow.argtypes = (ctypes.c_void_p, ctypes.c_uint)
            user32.GetWindow.restype = ctypes.c_void_p
            return user32.GetWindow(ctypes.c_void_p(content_hwnd), 2) == background_hwnd  # GW_HWNDNEXT is immediately below.
        except (AttributeError, OSError, tk.TclError):
            return False

    def sync(self, width: int, height: int, left: int, top: int, colors: dict[str, str], opacity: int) -> None:
        if opacity <= 0 or not self.owner.winfo_viewable():
            self.withdraw()
            return
        self.geometry(f"{width}x{height}+{left}+{top}")
        self.canvas.configure(width=width, height=height)
        self.canvas.delete("all")
        inset, radius = 5, 22
        right, bottom = width - inset, height - inset
        points = (
            inset + radius, inset, right - radius, inset, right, inset + radius,
            right, bottom - radius, right - radius, bottom, inset + radius, bottom,
            inset, bottom - radius, inset, inset + radius,
        )
        self.canvas.create_polygon(points, smooth=True, splinesteps=24, fill=colors["panel"], outline=colors["border"], width=1)
        self.canvas.create_line(inset + radius, inset + 1, right - radius, inset + 1, fill=colors["accent"], width=2)
        self.deiconify()
        self.update_idletasks()
        self._apply_rounded_region(width, height)
        self._apply_layered_opacity(opacity)
        self._stack_behind_owner()
        self.after_idle(self._stack_behind_owner)


class FloatingWidget(tk.Toplevel):
    """A glass desktop layer with launch icons followed only by prioritized tasks."""

    WIDTH = 420

    def __init__(self, app: "DeskTodoApp"):
        super().__init__(app.root)
        self.app = app
        self._drag_origin: tuple[int, int] | None = None
        self._position_job: str | None = None
        self._refresh_job: str | None = None
        self._toast_job: str | None = None
        self._initializing = True
        self._backdrop_geometry: tuple[int, int, int, int] | None = None
        self._background_dragging = False
        self.quick_add_open = False
        self.settings_open = False
        self.shortcuts_open = False
        self.toast_text = ""
        self.task_action_buttons: dict[str, tk.Button] = {}
        self.task_open_targets: dict[str, tk.Widget] = {}
        self.task_step_controls: dict[str, tuple[tk.Button, tk.Button]] = {}
        self.view_buttons: dict[str, tk.Button] = {}
        self.quick_title_var = tk.StringVar(master=self)
        self.quick_due_var = tk.StringVar(master=self)
        self.quick_project_var = tk.StringVar(master=self)
        self.quick_error_var = tk.StringVar(master=self)
        self.colors = app.widget_theme()
        position = app.state["settings"]["widget_position"]
        self._left, self._top = app.clamp_window_position(int(position[0]), int(position[1]), self.WIDTH, 260)

        if app.test_mode:
            self.title("Desk Todo - 界面测试")
            self.resizable(False, False)
            self.configure(bg=self.colors["panel"])
        else:
            self.overrideredirect(True)
            self.configure(bg=WIDGET_TRANSPARENT)
            try:
                self.attributes("-transparentcolor", WIDGET_TRANSPARENT)
            except tk.TclError:
                pass
        self.attributes("-topmost", True)
        self.backdrop: GlassBackdrop | None = None if app.test_mode else GlassBackdrop(self)
        self.apply_window_opacity()
        self.geometry(f"{self.WIDTH}x260+{self._left}+{self._top}")
        self.protocol("WM_DELETE_WINDOW", self.app.quit_app)
        self.bind("<Configure>", self._on_configure)
        self.after(180, self._finish_initializing)
        self.refresh()

    @staticmethod
    def _action(widget: tk.Widget, action_id: str) -> tk.Widget:
        widget.action_id = action_id  # type: ignore[attr-defined]
        return widget

    def _finish_initializing(self) -> None:
        self._initializing = False
        self.request_refresh()

    def request_refresh(self) -> None:
        if self._refresh_job:
            return
        self._refresh_job = self.after_idle(self.refresh)

    def apply_window_opacity(self) -> None:
        opacity = 100 if self.app.test_mode else self.app.state["settings"].get("widget_content_opacity", 100)
        try:
            self.attributes("-alpha", max(0.35, min(1.0, int(opacity) / 100)))
        except tk.TclError:
            pass

    def refresh(self) -> None:
        self._refresh_job = None
        self.colors = self.app.widget_theme()
        self.apply_window_opacity()
        colors = self.colors
        for child in self.winfo_children():
            child.destroy()
        self.task_action_buttons.clear()
        self.task_open_targets.clear()
        self.task_step_controls.clear()
        self.view_buttons.clear()
        tasks = self.app.widget_tasks()
        current_total = self.app.widget_view_task_count()
        extra = max(0, current_total - len(tasks))
        quick_height = 132 if self.quick_add_open else 0
        settings_height = 288 if self.settings_open else 0
        shortcut_count = min(12, len(self.app.state["shortcuts"]))
        shortcut_height = (52 + ((shortcut_count + 3) // 4) * 58) if self.shortcuts_open else 0
        toast_height = 31 if self.toast_text else 0
        task_height = max(64, sum(self._task_row_height(task) + 5 for task in tasks))
        extra_height = 20 if extra else 0
        height = 18 + 52 + shortcut_height + quick_height + settings_height + toast_height + task_height + extra_height + 14
        max_height = max(420, self.winfo_screenheight() - 50)
        height = max(150, min(max_height, height))
        self._left, self._top = self.app.clamp_window_position(self._left, self._top, self.WIDTH, height)
        self.geometry(f"{self.WIDTH}x{height}+{self._left}+{self._top}")

        surface = colors["panel"] if self.app.test_mode else WIDGET_TRANSPARENT
        outside = surface
        outer = tk.Frame(self, bg=outside)
        outer.pack(fill="both", expand=True, padx=8, pady=7)
        panel = tk.Frame(outer, bg=surface)
        panel.pack(fill="both", expand=True)
        drag_strip = tk.Frame(panel, bg=surface, height=8, cursor="fleur")
        drag_strip.pack(fill="x")
        drag_strip.bind("<ButtonPress-1>", self._drag_start)
        drag_strip.bind("<B1-Motion>", self._drag_motion)

        dock = tk.Frame(panel, bg=surface, height=44)
        dock.pack(fill="x", padx=6, pady=(0, 5))
        dock.pack_propagate(False)
        favorite_wrap = tk.Frame(dock, bg=surface)
        favorite_wrap.pack(side="left", fill="both", expand=True)
        favorites = self.app.favorite_shortcuts()
        if favorites:
            for shortcut in favorites:
                button = self._action(tk.Button(
                    favorite_wrap, text=shortcut["icon"], command=lambda item=shortcut: self.app.launch_shortcut(item),
                    font=(FONT, 16), bg=surface, fg=colors["text"], activebackground=colors["row_hover"],
                    activeforeground=colors["accent"], relief="flat", bd=0, width=2, cursor="hand2", highlightthickness=0,
                ), f"shortcut.launch.{shortcut['id']}")
                button.pack(side="left", padx=(0, 3), fill="y")
                button.bind("<Button-3>", lambda event, item=shortcut: self.show_shortcut_menu(event, item, True))
        else:
            self.empty_shortcut_button = self._widget_button(favorite_wrap, "↗", self.app.create_shortcut, colors["muted"], action_id="widget.shortcut", compact=True)
            self.empty_shortcut_button.pack(side="left")

        self.shortcuts_button = self._widget_button(dock, "▴" if self.shortcuts_open else "▾", self.toggle_shortcuts, colors["muted"], action_id="widget.shortcuts", compact=True)
        self.shortcuts_button.pack(side="right")
        self.settings_button = self._widget_button(dock, "⚙", self.toggle_settings, colors["muted"], action_id="widget.settings", compact=True)
        self.settings_button.pack(side="right")
        self.note_button = self._widget_button(dock, "▣", self.app.create_note, colors["muted"], action_id="widget.note", compact=True)
        self.note_button.pack(side="right")
        self.add_button = self._widget_button(dock, "＋", self.toggle_quick_add, colors["accent"], action_id="widget.add", compact=True)
        self.add_button.pack(side="right")
        for widget in (dock, favorite_wrap):
            widget.bind("<ButtonPress-1>", self._drag_start)
            widget.bind("<B1-Motion>", self._drag_motion)

        if self.shortcuts_open:
            self._build_shortcuts(panel)
        if self.settings_open:
            self._build_settings_panel(panel)
        if self.quick_add_open:
            self._build_quick_add(panel)

        if self.toast_text:
            toast_color = colors["danger"] if self.toast_text.startswith("错误") else colors["success"]
            tk.Label(panel, text=self.toast_text, font=(FONT, 8, "bold"), bg=surface, fg=toast_color, anchor="w").pack(fill="x", padx=12, pady=(0, 5), ipady=4)

        list_frame = tk.Frame(panel, bg=surface)
        list_frame.pack(fill="both", expand=True, padx=10, pady=(0, 5))
        if not tasks:
            empty = tk.Button(
                list_frame, text="＋  暂无事项", command=self.toggle_quick_add, font=(FONT, 9),
                bg=surface, fg=colors["muted"], activebackground=colors["row_hover"], activeforeground=colors["accent"],
                relief="flat", bd=0, cursor="hand2", highlightthickness=0,
            )
            empty.pack(anchor="center", pady=14)
        else:
            for task in tasks:
                self._task_row(list_frame, task)
        if extra:
            tk.Label(panel, text=f"＋ {extra}", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(anchor="e", padx=14, pady=(0, 3))

        self.update_idletasks()
        if self.backdrop is not None:
            self._backdrop_geometry = (self.WIDTH, height, self._left, self._top)
            self.backdrop.sync(
                self.WIDTH, height, self._left, self._top, colors,
                self.app.state["settings"].get("widget_background_opacity", 28),
            )

    def _build_filter_bar(self, parent: tk.Misc) -> None:
        colors = self.colors
        bar = tk.Frame(parent, bg=colors["panel"], height=31)
        bar.pack(fill="x", padx=10, pady=(0, 7))
        bar.pack_propagate(False)
        tk.Label(bar, text="筛选", font=(FONT, 7, "bold"), bg=colors["panel"], fg=colors["muted"]).pack(side="left", padx=(2, 5))

        item_filter = self.app.state["settings"].get("widget_item_filter", "")
        item_text = item_filter if len(item_filter) <= 7 else item_filter[:7] + "…"
        self.item_filter_button = tk.Menubutton(
            bar, text=f"事项 · {item_text or '全部'}", font=(FONT, 7), bg=colors["chip"], fg=colors["text"],
            activebackground=colors["chip_selected"], activeforeground=colors["text"], relief="flat", bd=0,
            padx=7, pady=4, cursor="hand2", direction="below",
        )
        item_menu = tk.Menu(self.item_filter_button, tearoff=False, font=(FONT, 9))
        item_menu.add_command(label="全部事项", command=lambda: self.app.set_widget_filter("widget_item_filter", ""))
        for item in self.app.projects():
            item_menu.add_command(label=item, command=lambda value=item: self.app.set_widget_filter("widget_item_filter", value))
        self.item_filter_button.configure(menu=item_menu)
        self.item_filter_button.pack(side="left", padx=(0, 4))

        category_filter = self.app.state["settings"].get("widget_category_filter", "")
        category_text = category_filter if len(category_filter) <= 7 else category_filter[:7] + "…"
        self.category_filter_button = tk.Menubutton(
            bar, text=f"类别 · {category_text or '全部'}", font=(FONT, 7), bg=colors["chip"], fg=colors["text"],
            activebackground=colors["chip_selected"], activeforeground=colors["text"], relief="flat", bd=0,
            padx=7, pady=4, cursor="hand2", direction="below",
        )
        category_menu = tk.Menu(self.category_filter_button, tearoff=False, font=(FONT, 9))
        category_menu.add_command(label="全部类别", command=lambda: self.app.set_widget_filter("widget_category_filter", ""))
        for category in self.app.categories():
            category_menu.add_command(label=category, command=lambda value=category: self.app.set_widget_filter("widget_category_filter", value))
        self.category_filter_button.configure(menu=category_menu)
        self.category_filter_button.pack(side="left", padx=(0, 4))

        if item_filter or category_filter:
            clear = tk.Button(
                bar, text="清除", command=self.app.clear_widget_filters, font=(FONT, 7), bg=colors["panel"], fg=colors["accent"],
                activebackground=colors["panel"], activeforeground=colors["accent"], relief="flat", bd=0, cursor="hand2",
            )
            clear.pack(side="right", padx=(0, 3))

    def _build_settings_panel(self, parent: tk.Misc) -> None:
        colors = self.colors
        settings = self.app.state["settings"]
        surface = colors["row"] if self.app.test_mode else WIDGET_TRANSPARENT
        panel = tk.Frame(parent, bg=surface, highlightbackground=colors["border"], highlightthickness=1 if self.app.test_mode else 0)
        panel.pack(fill="x", padx=10, pady=(0, 7))

        heading = tk.Frame(panel, bg=surface)
        heading.pack(fill="x", padx=9, pady=(7, 4))
        tk.Label(heading, text="显示控制", font=(FONT, 9, "bold"), bg=surface, fg=colors["text"]).pack(side="left")
        self.settings_lock_button = tk.Button(
            heading, text="已固定" if settings["widget_locked"] else "可移动", command=self.toggle_lock,
            font=(FONT, 7, "bold"), bg=colors["chip"], fg=colors["text"], activebackground=colors["chip_selected"],
            activeforeground=colors["text"], relief="flat", bd=0, padx=7, pady=3, cursor="hand2",
        )
        self.settings_lock_button.pack(side="right", padx=(4, 0))
        tk.Button(
            heading, text="退出", command=self.app.quit_app, font=(FONT, 7), bg=surface, fg=colors["danger"],
            activebackground=surface, activeforeground=colors["danger"], relief="flat", bd=0, cursor="hand2",
        ).pack(side="right")

        view_row = tk.Frame(panel, bg=surface)
        view_row.pack(fill="x", padx=9, pady=2)
        tk.Label(view_row, text="范围", width=6, anchor="w", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left")
        for view, label in (("today", "今日"), ("overdue", "逾期"), ("week", "7天"), ("undated", "无日期"), ("all", "全部")):
            selected = settings["widget_view"] == view
            button = tk.Button(
                view_row, text=label, command=lambda choice=view: self.app.set_widget_view(choice), font=(FONT, 7, "bold" if selected else "normal"),
                bg=colors["chip_selected"] if selected else colors["chip"], fg=colors["text"], activebackground=colors["chip_selected"],
                activeforeground=colors["text"], relief="flat", bd=0, padx=7, pady=3, cursor="hand2",
            )
            button.pack(side="left", padx=(0, 3))
            self._action(button, f"widget.view.{view}")
            self.view_buttons[view] = button

        filter_row = tk.Frame(panel, bg=surface)
        filter_row.pack(fill="x", padx=9, pady=2)
        tk.Label(filter_row, text="筛选", width=6, anchor="w", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left")
        item_filter = settings.get("widget_item_filter", "")
        self.item_filter_button = tk.Menubutton(
            filter_row, text=f"事项 · {item_filter or '全部'}", font=(FONT, 7), bg=colors["chip"], fg=colors["text"],
            activebackground=colors["chip_selected"], relief="flat", bd=0, padx=7, pady=3, cursor="hand2",
        )
        item_menu = tk.Menu(self.item_filter_button, tearoff=False, font=(FONT, 9))
        item_menu.add_command(label="全部事项", command=lambda: self.app.set_widget_filter("widget_item_filter", ""))
        for item in self.app.projects():
            item_menu.add_command(label=item, command=lambda value=item: self.app.set_widget_filter("widget_item_filter", value))
        self.item_filter_button.configure(menu=item_menu)
        self.item_filter_button.pack(side="left", padx=(0, 4))
        category_filter = settings.get("widget_category_filter", "")
        self.category_filter_button = tk.Menubutton(
            filter_row, text=f"类别 · {category_filter or '全部'}", font=(FONT, 7), bg=colors["chip"], fg=colors["text"],
            activebackground=colors["chip_selected"], relief="flat", bd=0, padx=7, pady=3, cursor="hand2",
        )
        category_menu = tk.Menu(self.category_filter_button, tearoff=False, font=(FONT, 9))
        category_menu.add_command(label="全部类别", command=lambda: self.app.set_widget_filter("widget_category_filter", ""))
        for category in self.app.categories():
            category_menu.add_command(label=category, command=lambda value=category: self.app.set_widget_filter("widget_category_filter", value))
        self.category_filter_button.configure(menu=category_menu)
        self.category_filter_button.pack(side="left")

        sort_row = tk.Frame(panel, bg=surface)
        sort_row.pack(fill="x", padx=9, pady=2)
        tk.Label(sort_row, text="排序", width=6, anchor="w", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left")
        sort_mode = settings.get("task_sort", "smart")
        sort_button = tk.Menubutton(
            sort_row, text=TASK_SORTS[sort_mode], font=(FONT, 7, "bold"), bg=colors["chip"], fg=colors["text"],
            activebackground=colors["chip_selected"], relief="flat", bd=0, padx=9, pady=3, cursor="hand2",
        )
        sort_menu = tk.Menu(sort_button, tearoff=False, font=(FONT, 9))
        for value, label in TASK_SORTS.items():
            sort_menu.add_command(label=label, command=lambda choice=value: self.app.set_task_sort(choice))
        sort_button.configure(menu=sort_menu)
        sort_button.pack(side="left")

        theme_row = tk.Frame(panel, bg=surface)
        theme_row.pack(fill="x", padx=9, pady=2)
        tk.Label(theme_row, text="色调", width=6, anchor="w", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left")
        for value, label in (("light", "浅色"), ("dark", "深色"), ("ocean", "蓝色"), ("violet", "紫色")):
            selected = settings["widget_theme"] == value
            tk.Button(
                theme_row, text=label, command=lambda choice=value: self.app.set_widget_theme(choice), font=(FONT, 7, "bold" if selected else "normal"),
                bg=colors["chip_selected"] if selected else colors["chip"], fg=colors["text"], activebackground=colors["chip_selected"],
                activeforeground=colors["text"], relief="flat", bd=0, padx=7, pady=3, cursor="hand2",
            ).pack(side="left", padx=(0, 4))

        background_row = tk.Frame(panel, bg=surface)
        background_row.pack(fill="x", padx=9, pady=2)
        tk.Label(background_row, text="背景", width=6, anchor="w", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left")
        for value in (0, 20, 40, 70, 100):
            selected = settings["widget_background_opacity"] == value
            tk.Button(
                background_row, text="透明" if value == 0 else f"{value}%", command=lambda amount=value: self.app.set_widget_background_opacity(amount), font=(FONT, 7, "bold" if selected else "normal"),
                bg=colors["chip_selected"] if selected else colors["chip"], fg=colors["text"], activebackground=colors["chip_selected"],
                activeforeground=colors["text"], relief="flat", bd=0, padx=6, pady=3, cursor="hand2",
            ).pack(side="left", padx=(0, 4))

        content_row = tk.Frame(panel, bg=surface)
        content_row.pack(fill="x", padx=9, pady=2)
        tk.Label(content_row, text="内容", width=6, anchor="w", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left")
        for value in (55, 70, 85, 100):
            selected = settings["widget_content_opacity"] == value
            tk.Button(
                content_row, text=f"{value}%", command=lambda amount=value: self.app.set_widget_content_opacity(amount), font=(FONT, 7, "bold" if selected else "normal"),
                bg=colors["chip_selected"] if selected else colors["chip"], fg=colors["text"], activebackground=colors["chip_selected"],
                activeforeground=colors["text"], relief="flat", bd=0, padx=8, pady=3, cursor="hand2",
            ).pack(side="left", padx=(0, 4))

        action_row = tk.Frame(panel, bg=surface)
        action_row.pack(fill="x", padx=9, pady=(3, 7))
        self.details_button = self._widget_button(action_row, "事项列表", self.app.show_main, colors["text"], action_id="widget.details")
        self.details_button.pack(side="left")
        tk.Button(
            action_row, text="隐藏悬浮层", command=self.hide_widget, font=(FONT, 7), bg=surface, fg=colors["muted"],
            activebackground=surface, activeforeground=colors["text"], relief="flat", bd=0, cursor="hand2",
        ).pack(side="left", padx=(7, 0))

    def _build_quick_add(self, parent: tk.Misc) -> None:
        colors = self.colors
        quick = tk.Frame(parent, bg=colors["row"], highlightbackground=colors["border"], highlightthickness=1)
        quick.pack(fill="x", padx=10, pady=(0, 7))
        heading = tk.Frame(quick, bg=colors["row"])
        heading.pack(fill="x", padx=9, pady=(7, 0))
        tk.Label(heading, text="快速记录事项", font=(FONT, 8, "bold"), bg=colors["row"], fg=colors["text"]).pack(side="left")
        tk.Label(heading, text="Enter 保存", font=(FONT, 7), bg=colors["row"], fg=colors["muted"]).pack(side="right")
        row = tk.Frame(quick, bg=colors["row"])
        row.pack(fill="x", padx=8, pady=(8, 4))
        self.quick_entry = tk.Entry(row, textvariable=self.quick_title_var, font=(FONT, 9), bg=colors["input"], fg=TEXT, insertbackground=TEXT, relief="flat", bd=0)
        self.quick_entry.pack(side="left", fill="x", expand=True, ipady=6)
        self.quick_save_button = self._action(tk.Button(row, text="保存", command=self.quick_save, font=(FONT, 9, "bold"), bg=colors["accent"], fg=colors["accent_text"], activebackground=colors["accent"], activeforeground=colors["accent_text"], relief="flat", bd=0, padx=12, pady=6, cursor="hand2"), "quick.save")
        self.quick_save_button.pack(side="left", padx=(6, 0))
        self.quick_entry.bind("<Return>", lambda _event: self.quick_save())
        self.quick_entry.bind("<Escape>", lambda _event: self.toggle_quick_add())

        extras = tk.Frame(quick, bg=colors["row"])
        extras.pack(fill="x", padx=8, pady=(0, 7))
        for label, offset in (("今天", 0), ("明天", 1), ("无日期", None)):
            chosen = self.quick_due_var.get() == ((date.today() + timedelta(days=offset)).isoformat() if offset is not None else "")
            button = tk.Button(
                extras, text=label, command=lambda days=offset: self._set_quick_due(days), font=(FONT, 7, "bold"),
                bg=colors["chip_selected"] if chosen else colors["chip"], fg=colors["text"] if chosen else colors["muted"],
                activebackground=colors["chip_selected"], activeforeground=colors["text"], relief="flat", bd=0,
                padx=6, pady=3, cursor="hand2", highlightthickness=0,
            )
            button.pack(side="left", padx=(0, 4))
        due = tk.Entry(extras, textvariable=self.quick_due_var, width=10, font=(FONT, 7), bg=colors["chip"], fg=colors["text"], insertbackground=colors["text"], relief="flat", bd=0)
        due.pack(side="left", padx=(1, 5), ipady=4)
        tk.Label(extras, text="事项", font=(FONT, 7), bg=colors["row"], fg=colors["muted"]).pack(side="left", padx=(0, 3))
        project = tk.Entry(extras, textvariable=self.quick_project_var, width=7, font=(FONT, 7), bg=colors["chip"], fg=colors["text"], insertbackground=colors["text"], relief="flat", bd=0)
        self.app.attach_hint(project, "事项")
        project.pack(side="left", padx=(0, 4), ipady=4)
        if self.quick_error_var.get():
            tk.Label(quick, text=self.quick_error_var.get(), font=(FONT, 7), bg=colors["row"], fg=colors["danger"], anchor="w").pack(fill="x", padx=8, pady=(0, 5))
        self.after_idle(self.quick_entry.focus_force)

    def _set_quick_due(self, offset: int | None) -> None:
        self.quick_due_var.set((date.today() + timedelta(days=offset)).isoformat() if offset is not None else "")
        self.quick_error_var.set("")
        self.request_refresh()

    def toggle_quick_add(self) -> None:
        self.quick_add_open = not self.quick_add_open
        if self.quick_add_open:
            self.settings_open = False
            self.shortcuts_open = False
        self.quick_error_var.set("")
        self.request_refresh()

    def toggle_settings(self) -> None:
        self.settings_open = not self.settings_open
        if self.settings_open:
            self.quick_add_open = False
            self.shortcuts_open = False
        self.request_refresh()

    def toggle_shortcuts(self) -> None:
        self.shortcuts_open = not self.shortcuts_open
        if self.shortcuts_open:
            self.quick_add_open = False
            self.settings_open = False
        self.request_refresh()

    def quick_save(self) -> None:
        title = self.quick_title_var.get().strip()
        due_raw = self.quick_due_var.get().strip()
        if not title:
            self.quick_error_var.set("请输入待办名称")
            self.request_refresh()
            return
        if due_raw and as_date(due_raw) is None:
            self.quick_error_var.set("截止日期请使用 YYYY-MM-DD")
            self.request_refresh()
            return
        task = normalize_task({
            "title": title,
            "due_date": due_raw,
            "project": self.quick_project_var.get().strip(),
            "show_on_widget": True,
        })
        if self.app.commit_task(task):
            self.quick_title_var.set("")
            self.quick_due_var.set("")
            self.quick_project_var.set("")
            self.quick_error_var.set("")
            self.quick_add_open = False
            self.show_toast("已添加 · 可在列表中直接完成")

    def show_toast(self, text: str, duration: int = 2600) -> None:
        self.toast_text = text
        if self._toast_job:
            try:
                self.after_cancel(self._toast_job)
            except tk.TclError:
                pass
        self._toast_job = self.after(duration, self._clear_toast)
        self.request_refresh()

    def _clear_toast(self) -> None:
        self._toast_job = None
        self.toast_text = ""
        self.request_refresh()

    def _task_row_height(self, task: dict[str, Any]) -> int:
        base = {"紧急": 70, "高": 62, "普通": 54, "低": 46}.get(task.get("priority"), 54)
        if task.get("step_total") or task.get("progress") or task.get("status") == "进行中":
            base += 25
        return base + (self.app.state["settings"].get("widget_title_lines", 2) - 1) * 9

    def _task_row(self, parent: tk.Misc, task: dict[str, Any]) -> None:
        colors = self.colors
        title_lines = self.app.state["settings"].get("widget_title_lines", 2)
        row_height = self._task_row_height(task)
        row_bg = colors["panel"] if self.app.test_mode else WIDGET_TRANSPARENT
        font_size = {"紧急": 14, "高": 12, "普通": 10, "低": 9}.get(task.get("priority"), 10)
        font_weight = "bold" if task.get("priority") in ("紧急", "高") else "normal"
        card = tk.Frame(parent, bg=row_bg, height=row_height, cursor="hand2")
        card.pack(fill="x")
        card.pack_propagate(False)
        complete = "✓" if is_completed(task) else "○"
        priority_color = colors["danger"] if task.get("priority") == "紧急" or is_overdue(task) else colors["warning"] if task.get("priority") == "高" or is_due_today(task) else colors["accent"]
        tk.Frame(card, bg=priority_color, width=2).pack(side="left", fill="y", pady=6)
        color = colors["success"] if is_completed(task) else priority_color
        complete_button = self._action(tk.Button(
            card, text=complete, command=lambda item=task: self.app.toggle_task_completed(item["id"]),
            font=(FONT, max(12, font_size), "bold"), fg=color, bg=row_bg, activebackground=colors["row_hover"],
            activeforeground=color, relief="flat", bd=0, width=2, cursor="hand2", highlightthickness=0,
        ), f"task.complete.{task['id']}")
        complete_button.pack(side="left", padx=(5, 2), fill="y")
        content = tk.Frame(card, bg=row_bg, cursor="hand2")
        content.pack(side="left", fill="both", expand=True, pady=(4, 3))
        title = tk.Label(
            content, text=task["title"], font=(FONT, font_size, font_weight), bg=row_bg, fg=colors["text"],
            anchor="w", justify="left", cursor="hand2", wraplength=328, height=title_lines,
        )
        title.pack(fill="x")
        due_color = colors["danger"] if is_overdue(task) else colors["warning"] if is_due_today(task) else colors["muted"]
        project = task["project"] or task["category"] or "收件箱"
        meta_text = f"{project}  ·  {relative_date_text(task['due_date'])}"
        meta = tk.Label(content, text=meta_text, font=(FONT, 7), bg=row_bg, fg=due_color, anchor="w", cursor="hand2")
        meta.pack(fill="x", pady=(0, 1))

        has_progress = bool(task.get("step_total") or task.get("progress") or task.get("status") == "进行中")
        if has_progress:
            progress_row = tk.Frame(content, bg=row_bg, height=19)
            progress_row.pack(fill="x", pady=(2, 0))
            progress = clamp_int(task.get("progress"), 0, 100, 0)
            bar = tk.Canvas(progress_row, width=205, height=7, bg=row_bg, bd=0, highlightthickness=0)
            bar.pack(side="left", pady=(4, 0))
            bar.create_line(3, 3, 202, 3, fill=colors["border"], width=3, capstyle="round")
            if progress:
                bar.create_line(3, 3, 3 + round(199 * progress / 100), 3, fill=priority_color, width=4, capstyle="round")
            tk.Label(progress_row, text=f"{progress}%", font=(FONT, 7, "bold"), bg=row_bg, fg=priority_color, width=4).pack(side="left", padx=(5, 2))
            total = clamp_int(task.get("step_total"), 0, 99, 0)
            if total:
                previous = self._action(tk.Button(
                    progress_row, text="‹", command=lambda task_id=task["id"]: self.app.adjust_task_step(task_id, -1),
                    font=(FONT, 11, "bold"), bg=row_bg, fg=colors["muted"], activebackground=colors["row_hover"],
                    activeforeground=colors["text"], relief="flat", bd=0, padx=3, pady=0, cursor="hand2", highlightthickness=0,
                ), f"task.step.previous.{task['id']}")
                previous.pack(side="left")
                step_label = tk.Label(
                    progress_row, text=f"{task['step_current']} / {total}", font=(FONT, 7, "bold"),
                    bg=row_bg, fg=colors["text"], cursor="sb_v_double_arrow",
                )
                step_label.pack(side="left", padx=2)
                following = self._action(tk.Button(
                    progress_row, text="›", command=lambda task_id=task["id"]: self.app.adjust_task_step(task_id, 1),
                    font=(FONT, 11, "bold"), bg=row_bg, fg=colors["muted"], activebackground=colors["row_hover"],
                    activeforeground=colors["text"], relief="flat", bd=0, padx=3, pady=0, cursor="hand2", highlightthickness=0,
                ), f"task.step.next.{task['id']}")
                following.pack(side="left")
                for widget in (previous, step_label, following):
                    widget.bind("<MouseWheel>", lambda event, task_id=task["id"]: self._step_wheel(event, task_id))
                step_label.bind("<Button-1>", lambda _event, task_id=task["id"]: self.app.adjust_task_step(task_id, 1))
                step_label.bind("<Button-3>", lambda _event, task_id=task["id"]: self.app.adjust_task_step(task_id, -1))
                self.task_step_controls[task["id"]] = (previous, following)

        hover_widgets = (card, content, title, meta, complete_button)
        for widget in (card, content, title, meta):
            widget.bind("<Button-1>", lambda _event, task_id=task["id"]: self.app.show_task_in_center(task_id))
        for widget in hover_widgets:
            widget.bind("<Enter>", lambda _event, widgets=hover_widgets, color=colors["row_hover"]: self._set_row_background(widgets, color))
            widget.bind("<Leave>", lambda _event, widgets=hover_widgets, color=colors["row"]: self._set_row_background(widgets, color))
            widget.bind("<Button-3>", lambda event, item=task: self.show_task_menu(event, item))
        self.task_action_buttons[task["id"]] = complete_button
        self.task_open_targets[task["id"]] = content
        tk.Frame(parent, bg=colors["border"], height=1).pack(fill="x", padx=(20, 8), pady=(0, 4))

    def _step_wheel(self, event: tk.Event[Any], task_id: str) -> str:
        self.app.adjust_task_step(task_id, 1 if event.delta > 0 else -1)
        return "break"

    @staticmethod
    def _set_row_background(widgets: tuple[tk.Widget, ...], color: str) -> None:
        for widget in widgets:
            try:
                widget.configure(bg=color)
            except tk.TclError:
                pass

    def show_task_menu(self, event: tk.Event[Any], task: dict[str, Any]) -> None:
        menu = tk.Menu(self, tearoff=False, font=(FONT, 9))
        menu.add_command(label="标记完成", command=lambda: self.app.toggle_task_completed(task["id"]))
        menu.add_command(label="编辑详情", command=lambda: self.app.edit_task(task["id"]))
        menu.add_command(label="从悬浮窗隐藏", command=lambda: self.app.hide_task_from_widget(task["id"]))
        menu.add_separator()
        menu.add_command(label="删除待办", command=lambda: self.app.delete_task_by_id(task["id"], owner=self))
        menu.tk_popup(event.x_root, event.y_root)

    def _build_shortcuts(self, parent: tk.Misc) -> None:
        colors = self.colors
        surface = colors["row"] if self.app.test_mode else WIDGET_TRANSPARENT
        shell = tk.Frame(parent, bg=surface, highlightbackground=colors["border"], highlightthickness=1 if self.app.test_mode else 0)
        shell.pack(fill="x", padx=10, pady=(0, 7))
        heading = tk.Frame(shell, bg=surface)
        heading.pack(fill="x", padx=8, pady=(6, 3))
        tk.Label(heading, text="备用快捷项", font=(FONT, 8, "bold"), bg=surface, fg=colors["text"]).pack(side="left")
        tk.Label(heading, text="右键设为常用", font=(FONT, 7), bg=surface, fg=colors["muted"]).pack(side="left", padx=(7, 0))
        self.shortcut_button = self._widget_button(heading, "＋ 添加", self.app.create_shortcut, colors["accent"], action_id="widget.shortcut")
        self.shortcut_button.pack(side="right")
        shortcuts = sorted(self.app.state["shortcuts"], key=lambda item: item["name"].casefold())[:12]
        if not shortcuts:
            tk.Label(shell, text="添加网站、文件或应用，图标会出现在顶部。", font=(FONT, 8), bg=surface, fg=colors["muted"]).pack(anchor="w", padx=9, pady=(4, 10))
            return
        grid = tk.Frame(shell, bg=surface)
        grid.pack(fill="x", padx=7, pady=(1, 7))
        favorite_ids = {item["id"] for item in self.app.favorite_shortcuts()}
        for index, shortcut in enumerate(shortcuts):
            marker = " · 常用" if shortcut["id"] in favorite_ids else ""
            button = self._action(tk.Button(
                grid, text=f"{shortcut['icon']}\n{shortcut['name'][:6]}{marker}", command=lambda item=shortcut: self.app.launch_shortcut(item),
                font=(FONT, 7), bg=colors["chip_selected"] if shortcut["id"] in favorite_ids else colors["shortcut"],
                fg=colors["text"], activebackground=colors["shortcut_hover"], activeforeground=colors["text"],
                relief="flat", bd=0, width=10, height=2, cursor="hand2", justify="center",
            ), f"shortcut.launch.{shortcut['id']}")
            button.grid(row=index // 4, column=index % 4, sticky="ew", padx=2, pady=2)
            button.bind("<Button-3>", lambda event, item=shortcut: self.show_shortcut_menu(event, item, item["id"] in favorite_ids))
        for column in range(4):
            grid.grid_columnconfigure(column, weight=1)

    def show_shortcut_menu(self, event: tk.Event[Any], shortcut: dict[str, Any], favorite: bool) -> None:
        menu = tk.Menu(self, tearoff=False, font=(FONT, 9))
        if favorite:
            menu.add_command(label="移出常用", command=lambda: self.app.unpin_shortcut(shortcut["id"]))
        else:
            menu.add_command(label="设为常用（自动替换一项）", command=lambda: self.app.pin_shortcut(shortcut["id"]))
        menu.add_separator()
        menu.add_command(label="编辑", command=lambda: self.app.edit_shortcut(shortcut["id"]))
        menu.add_command(label="删除", command=lambda: self.app.delete_shortcut(shortcut["id"]))
        menu.tk_popup(event.x_root, event.y_root)

    def _widget_button(
        self,
        parent: tk.Misc,
        text: str,
        command: Callable[[], None],
        foreground: str,
        wide: bool = False,
        action_id: str = "",
        compact: bool = False,
    ) -> tk.Button:
        colors = self.colors
        normal_bg = (colors["bar"] if wide else colors["panel"]) if self.app.test_mode else WIDGET_TRANSPARENT
        button = tk.Button(
            parent, text=text, command=command, font=(FONT, 9, "bold" if wide or compact else "normal"),
            bg=normal_bg, fg=foreground, activebackground=colors["row_hover"], activeforeground=foreground,
            relief="flat", bd=0, padx=8 if not wide else 10, pady=5 if not wide else 6,
            cursor="hand2", highlightthickness=1, highlightbackground=normal_bg, highlightcolor=colors["accent"],
        )
        self._action(button, action_id)
        button.bind("<Enter>", lambda _event: button.configure(bg=colors["row_hover"]))
        button.bind("<Leave>", lambda _event: button.configure(bg=normal_bg))
        return button

    def _pointer_target(self, x_root: int, y_root: int, sequence: str) -> tk.Widget | None:
        candidates: list[tuple[int, int, tk.Widget]] = []
        direct_types = (tk.Button, tk.Menubutton, tk.Entry, tk.Text, tk.Spinbox, tk.Scale)

        def visit(parent: tk.Misc, depth: int) -> None:
            for child in parent.winfo_children():
                try:
                    if not child.winfo_viewable():
                        continue
                    left, top = child.winfo_rootx(), child.winfo_rooty()
                    width, height = child.winfo_width(), child.winfo_height()
                except tk.TclError:
                    continue
                if left <= x_root < left + width and top <= y_root < top + height:
                    if isinstance(child, direct_types) or bool(child.bind(sequence)):
                        candidates.append((depth, width * height, child))
                    visit(child, depth + 1)

        visit(self, 1)
        if not candidates:
            return None
        candidates.sort(key=lambda item: (-item[0], item[1]))
        return candidates[0][2]

    def forward_background_pointer(self, event: tk.Event[Any], mode: str) -> str:
        sequence = "<Button-3>" if mode == "right" else "<MouseWheel>" if mode == "wheel" else "<Button-1>"
        target = self._pointer_target(event.x_root, event.y_root, sequence)
        if mode == "drag":
            if self._background_dragging:
                self._drag_motion(event)
            return "break"
        self._background_dragging = False
        if target is None:
            if mode == "left":
                self._background_dragging = True
                self._drag_start(event)
            return "break"
        if mode == "left" and isinstance(target, tk.Button):
            target.invoke()
            return "break"
        try:
            local_x = event.x_root - target.winfo_rootx()
            local_y = event.y_root - target.winfo_rooty()
            if isinstance(target, (tk.Entry, tk.Text, tk.Spinbox)):
                target.focus_force()
            if mode == "wheel":
                target.event_generate(sequence, x=local_x, y=local_y, delta=event.delta)
            else:
                target.event_generate(sequence, x=local_x, y=local_y)
                if mode == "left" and target.bind("<B1-Motion>"):
                    self._background_dragging = True
        except tk.TclError:
            pass
        return "break"

    def _drag_start(self, event: tk.Event[Any]) -> None:
        if self.app.state["settings"]["widget_locked"]:
            return
        self._drag_origin = (event.x_root - self.winfo_x(), event.y_root - self.winfo_y())

    def _drag_motion(self, event: tk.Event[Any]) -> None:
        if self._drag_origin is None or self.app.state["settings"]["widget_locked"]:
            return
        left = event.x_root - self._drag_origin[0]
        top = event.y_root - self._drag_origin[1]
        left, top = self.app.clamp_window_position(left, top, self.winfo_width(), self.winfo_height())
        self.geometry(f"+{left}+{top}")

    def _on_configure(self, _event: tk.Event[Any]) -> None:
        if self._initializing:
            return
        self._left = self.winfo_x()
        self._top = self.winfo_y()
        geometry = (self.winfo_width(), self.winfo_height(), self._left, self._top)
        if self.backdrop is not None and geometry != self._backdrop_geometry:
            self._backdrop_geometry = geometry
            self.backdrop.sync(
                geometry[0], geometry[1], geometry[2], geometry[3], self.colors,
                self.app.state["settings"].get("widget_background_opacity", 28),
            )
        if self._position_job:
            self.after_cancel(self._position_job)
        self._position_job = self.after(650, self._save_position)

    def _save_position(self) -> None:
        self._position_job = None
        self.app.persist_widget_position(self._left, self._top)

    def toggle_lock(self) -> None:
        locked = not self.app.state["settings"]["widget_locked"]
        self.app.state["settings"]["widget_locked"] = locked
        self.app.save_state(refresh=False)
        self.show_toast("已锁定位置 · 按钮仍可使用" if locked else "已解锁 · 可拖动标题区域")

    def hide_widget(self) -> None:
        self.app.state["settings"]["widget_visible"] = False
        self.app.save_state(refresh=False)
        self.withdraw()
        if self.backdrop is not None:
            self.backdrop.withdraw()

    def show_widget(self) -> None:
        self.app.state["settings"]["widget_visible"] = True
        self.app.save_state(refresh=False)
        self.deiconify()
        self.lift()
        self.request_refresh()

    def destroy(self) -> None:
        if self.backdrop is not None:
            try:
                self.backdrop.destroy()
            except tk.TclError:
                pass
            self.backdrop = None
        super().destroy()


class DeskTodoApp:
    def __init__(self, root: tk.Tk, store: JsonStore, test_mode: bool = False):
        self.root = root
        self.store = store
        self.test_mode = test_mode
        self.state = store.load()
        # Without a tray icon, a persisted hidden widget would strand the process with no UI.
        self.state["settings"]["widget_visible"] = True
        self.current_view = "today"
        self._suppress_filter = False
        self.note_windows: dict[str, StickyNoteWindow] = {}
        self.widget: FloatingWidget | None = None
        self.active_dialogs: dict[str, tk.Toplevel] = {}
        self.callback_errors: list[str] = []
        self.shortcut_buttons: list[tk.Widget] = []
        self.note_list_ids: list[str] = []

        self.root.title(f"{APP_NAME} · 事项列表")
        self.root.geometry("980x720")
        self.root.minsize(900, 650)
        self.root.configure(bg=BG)
        self.root.withdraw()
        self.root.protocol("WM_DELETE_WINDOW", self.hide_main)
        self.root.report_callback_exception = self.report_callback_exception
        self.configure_styles()
        self.build_ui()
        self.root.bind("<Control-n>", lambda _: self.create_task())
        self.root.bind("<Control-Shift-space>", lambda _: self.toggle_widget())
        self.refresh_all()
        self.root.after(120, self.start_floating_windows)
        self.root.after(1000, self.check_reminders)
        if self.test_mode:
            self.root.after(220, self.show_main)
        if self.store.warning:
            self.root.after(600, lambda: self.notify_user(self.store.warning, error=True))

    def visible_owner(self) -> tk.Misc:
        try:
            if self.root.state() != "withdrawn" and self.root.winfo_viewable():
                return self.root
        except tk.TclError:
            pass
        if self.widget is not None:
            try:
                if self.widget.state() != "withdrawn" and self.widget.winfo_viewable():
                    return self.widget
            except tk.TclError:
                pass
        self.show_widget()
        return self.widget if self.widget is not None else self.root

    def present_dialog(self, window: tk.Toplevel, focus_widget: tk.Widget | None, key: str) -> None:
        """Map a modal first, then grab input. Never attach a grab to an invisible window."""
        self.active_dialogs[key] = window

        def cleanup(event: tk.Event[Any]) -> None:
            if event.widget is window and self.active_dialogs.get(key) is window:
                self.active_dialogs.pop(key, None)

        window.bind("<Destroy>", cleanup, add="+")
        window.update_idletasks()
        owner = window.master
        try:
            owner_x = owner.winfo_rootx()
            owner_y = owner.winfo_rooty()
            owner_w = owner.winfo_width()
            owner_h = owner.winfo_height()
        except (AttributeError, tk.TclError):
            owner_x, owner_y, owner_w, owner_h = 80, 80, 360, 300
        width = max(window.winfo_reqwidth(), int(window.geometry().split("x", 1)[0]))
        height_text = window.geometry().split("x", 1)[1].split("+", 1)[0]
        height = max(window.winfo_reqheight(), int(height_text))
        left = owner_x + max(0, (owner_w - width) // 2)
        top = owner_y + max(0, (owner_h - height) // 2)
        left, top = self.clamp_window_position(left, top, width, height)
        window.geometry(f"+{left}+{top}")
        window.deiconify()
        window.lift()
        try:
            window.attributes("-topmost", True)
            window.wait_visibility()
        except tk.TclError:
            pass
        if not window.winfo_viewable():
            raise RuntimeError("编辑窗口未能显示，已取消输入锁定。")
        window.grab_set()
        (focus_widget or window).focus_force()

    def clamp_window_position(self, left: int, top: int, width: int, height: int) -> tuple[int, int]:
        screen_width = max(640, self.root.winfo_screenwidth())
        screen_height = max(480, self.root.winfo_screenheight())
        safe_left = max(0, min(int(left), max(0, screen_width - max(100, width))))
        safe_top = max(0, min(int(top), max(0, screen_height - max(80, height) - 40)))
        return safe_left, safe_top

    def report_callback_exception(self, exc_type: type[BaseException], exc: BaseException, tb: Any) -> None:
        detail = "".join(traceback.format_exception(exc_type, exc, tb))
        self.callback_errors.append(detail)
        log_path = self.store.path.with_name("desk-todo-errors.log")
        try:
            log_path.parent.mkdir(parents=True, exist_ok=True)
            with log_path.open("a", encoding="utf-8") as handle:
                handle.write(f"\n[{now_iso()}] {detail}")
        except OSError:
            pass
        self.notify_user(f"错误：操作失败（{exc}）", error=True)

    def notify_user(self, text: str, error: bool = False) -> None:
        if self.widget is not None and self.widget.winfo_exists():
            self.widget.show_toast(("错误 · " if error and not text.startswith("错误") else "") + text, 4200 if error else 2600)
            return
        if self.root.winfo_viewable():
            messagebox.showwarning(APP_NAME, text, parent=self.root)

    def configure_styles(self) -> None:
        style = ttk.Style(self.root)
        try:
            style.theme_use("clam")
        except tk.TclError:
            pass
        style.configure("Treeview", font=(FONT, 9), rowheight=39, background=SURFACE, foreground=TEXT, fieldbackground=SURFACE, bordercolor=BORDER, relief="flat")
        style.configure("Treeview.Heading", font=(FONT, 8, "bold"), background="#F0EFEA", foreground=MUTED, relief="flat", padding=(7, 8))
        style.map("Treeview", background=[("selected", ACCENT_SOFT)], foreground=[("selected", TEXT)])
        style.configure("TCombobox", font=(FONT, 9), padding=5)
        style.configure("Horizontal.TProgressbar", troughcolor=ACCENT_SOFT, background=ACCENT, bordercolor=ACCENT_SOFT, lightcolor=ACCENT, darkcolor=ACCENT)
        style.configure("Widget.Horizontal.TProgressbar", troughcolor="#DCE2EA", background="#2563EB", bordercolor="#DCE2EA", lightcolor="#2563EB", darkcolor="#2563EB")
        style.configure("TNotebook", background=BG, borderwidth=0)
        style.configure("TNotebook.Tab", font=(FONT, 9, "bold"), padding=(12, 6), background="#EEF0F5", foreground=MUTED)
        style.map("TNotebook.Tab", background=[("selected", SURFACE)], foreground=[("selected", TEXT)])

    def button(self, parent: tk.Misc, text: str, command: Callable[[], None], kind: str = "primary", small: bool = False) -> tk.Button:
        palette = {
            "primary": (ACCENT, "white", ACCENT),
            "ghost": (SURFACE, TEXT, "#EAE9E3"),
            "danger": (DANGER, "white", "#CE3F3F"),
            "transparent": ("#000000", TEXT, "#FFFFFF"),
            "widget": (ACCENT, "white", "#4756D9"),
        }
        bg, fg, active = palette[kind]
        return tk.Button(
            parent, text=text, command=command, font=(FONT, 8 if small else 9, "bold" if kind == "primary" else "normal"),
            bg=bg, fg=fg, activebackground=active, activeforeground=fg, relief="flat", bd=0,
            padx=7 if small else 12, pady=3 if small else 7, cursor="hand2", highlightthickness=0,
        )

    def attach_hint(self, widget: tk.Misc, text: str) -> None:
        # Keep the hint light: it appears in the window title bar on focus, without a dependency.
        def on_focus(_event: tk.Event[Any]) -> None:
            self.root.title(f"{APP_NAME} · {text}")
        def on_leave(_event: tk.Event[Any]) -> None:
            self.root.title(f"{APP_NAME} · 事项列表")
        widget.bind("<FocusIn>", on_focus)
        widget.bind("<FocusOut>", on_leave)

    def build_ui(self) -> None:
        header = tk.Frame(self.root, bg=SURFACE, height=70, highlightbackground=BORDER, highlightthickness=1)
        header.pack(fill="x")
        header.pack_propagate(False)
        brand = tk.Frame(header, bg=SURFACE)
        brand.pack(side="left", padx=22, pady=11)
        tk.Label(brand, text="DT", font=(FONT, 11, "bold"), bg=ACCENT, fg="white", width=3, height=2).pack(side="left", padx=(0, 11))
        label_box = tk.Frame(brand, bg=SURFACE)
        label_box.pack(side="left")
        tk.Label(label_box, text="事项列表", font=(FONT, 15, "bold"), bg=SURFACE, fg=TEXT).pack(anchor="w")
        self.today_summary = tk.Label(label_box, text="", font=(FONT, 8), bg=SURFACE, fg=MUTED)
        self.today_summary.pack(anchor="w")
        self.button(header, "收回桌面", self.hide_main, kind="ghost").pack(side="right", padx=(7, 22), pady=17)
        self.button(header, "＋ 快速添加", self.focus_main_quick_add).pack(side="right", pady=17)

        tab_bar = tk.Frame(self.root, bg=BG)
        tab_bar.pack(fill="x", padx=18, pady=(12, 0))
        tab_host = tk.Frame(self.root, bg=SURFACE)
        tab_host.pack(fill="both", expand=True, padx=18, pady=(7, 18))
        tab_host.grid_rowconfigure(0, weight=1)
        tab_host.grid_columnconfigure(0, weight=1)
        tasks_tab = tk.Frame(tab_host, bg=SURFACE)
        history_tab = tk.Frame(tab_host, bg=SURFACE)
        tools_tab = tk.Frame(tab_host, bg=SURFACE)
        tabs = (("事项列表", tasks_tab), ("时间线", history_tab), ("便签与快捷启动", tools_tab))
        self.tab_frames = [frame for _, frame in tabs]
        self.tab_buttons: list[tk.Button] = []
        for index, (label, frame) in enumerate(tabs):
            tab_host.grid_rowconfigure(index, weight=0)
            tab_host.grid_columnconfigure(index, weight=1)
            button = tk.Button(
                tab_bar, text=label, command=lambda choice=index: self.select_tab(choice),
                font=(FONT, 9, "bold"), bg="#E5E3DD", fg=MUTED, activebackground=SURFACE,
                activeforeground=TEXT, relief="flat", bd=0, padx=10, pady=7,
                cursor="hand2", highlightthickness=1, highlightbackground=BORDER,
            )
            button.grid(row=0, column=index, sticky="ew", padx=(0 if index == 0 else 4, 0))
            tab_bar.grid_columnconfigure(index, weight=1)
            frame.grid(row=0, column=0, sticky="nsew")
            self.tab_buttons.append(button)
        self.build_task_panel(tasks_tab)
        self.build_history_panel(history_tab)
        self.build_tools_panel(tools_tab)
        self.select_tab(0)

    def select_tab(self, index: int) -> None:
        if not hasattr(self, "tab_buttons"):
            return
        # Keep the frames explicitly when switching so tab size never depends on label width.
        if hasattr(self, "tab_frames"):
            for frame in self.tab_frames:
                frame.grid_remove()
            self.tab_frames[index].grid()
        for position, button in enumerate(self.tab_buttons):
            selected = position == index
            button.configure(
                bg=SURFACE if selected else "#E5E3DD",
                fg=ACCENT if selected else MUTED,
                highlightbackground=ACCENT if selected else BORDER,
            )
        self.active_tab = index

    def build_task_panel(self, parent: tk.Frame) -> None:
        parent.grid_rowconfigure(5, weight=1)
        parent.grid_columnconfigure(0, weight=1)
        heading = tk.Frame(parent, bg=SURFACE)
        heading.grid(row=0, column=0, sticky="ew", padx=16, pady=(15, 0))
        heading.grid_columnconfigure(0, weight=1)
        text_box = tk.Frame(heading, bg=SURFACE)
        text_box.grid(row=0, column=0, sticky="w")
        self.view_title = tk.Label(text_box, text="今天", font=(FONT, 14, "bold"), bg=SURFACE, fg=TEXT)
        self.view_title.pack(side="left")
        self.view_subtitle = tk.Label(text_box, text="", font=(FONT, 8), bg=SURFACE, fg=MUTED)
        self.view_subtitle.pack(side="left", padx=(9, 0), pady=(4, 0))
        action = tk.Frame(heading, bg=SURFACE)
        action.grid(row=0, column=1, sticky="e")
        self.task_view_buttons: dict[str, tk.Button] = {}
        for view, label in (("today", "今天"), ("upcoming", "即将到期"), ("all", "进行中"), ("completed", "已完成")):
            button = self.button(action, label, lambda choice=view: self.set_view(choice), kind="ghost", small=True)
            button.pack(side="left", padx=(4, 0))
            self.task_view_buttons[view] = button

        overview = tk.Frame(parent, bg=SURFACE)
        overview.grid(row=1, column=0, sticky="ew", padx=16, pady=(13, 0))
        self.metric_values: dict[str, tk.Label] = {}
        for column, (key, label, color) in enumerate((("open", "进行中", ACCENT), ("today", "今天", "#B77930"), ("overdue", "已逾期", DANGER), ("done", "今日完成率", SUCCESS))):
            card = tk.Frame(overview, bg="#F2F0EA", highlightbackground=BORDER, highlightthickness=1)
            card.grid(row=0, column=column, sticky="ew", padx=(0 if column == 0 else 7, 0))
            overview.grid_columnconfigure(column, weight=1)
            value = tk.Label(card, text="0", font=(FONT, 15, "bold"), bg="#F2F0EA", fg=color, anchor="w")
            value.pack(fill="x", padx=11, pady=(8, 0))
            tk.Label(card, text=label, font=(FONT, 8), bg="#F2F0EA", fg=MUTED, anchor="w").pack(fill="x", padx=11, pady=(0, 8))
            self.metric_values[key] = value

        quick = tk.Frame(parent, bg="#EEF4F2", highlightbackground="#B9D1C9", highlightthickness=1)
        quick.grid(row=2, column=0, sticky="ew", padx=16, pady=(12, 0))
        quick.grid_columnconfigure(1, weight=3)
        self.main_quick_title_var = tk.StringVar()
        self.main_quick_project_var = tk.StringVar()
        self.main_quick_due_var = tk.StringVar()
        self.main_quick_priority_var = tk.StringVar(value="普通")
        tk.Label(quick, text="新事项", font=(FONT, 9, "bold"), bg="#EEF4F2", fg=ACCENT).grid(row=0, column=0, padx=(11, 7), pady=(9, 2), sticky="w")
        self.main_quick_entry = tk.Entry(quick, textvariable=self.main_quick_title_var, font=(FONT, 9), bg="white", fg=TEXT, relief="flat", bd=0)
        self.main_quick_entry.grid(row=0, column=1, sticky="ew", pady=(8, 2), ipady=5)
        tk.Label(quick, text="事项", font=(FONT, 8), bg="#EEF4F2", fg=MUTED).grid(row=0, column=2, padx=(10, 4), pady=(9, 2))
        item_entry = tk.Entry(quick, textvariable=self.main_quick_project_var, width=10, font=(FONT, 8), bg="white", fg=TEXT, relief="flat", bd=0)
        item_entry.grid(row=0, column=3, pady=(8, 2), ipady=5)
        tk.Label(quick, text="截止", font=(FONT, 8), bg="#EEF4F2", fg=MUTED).grid(row=0, column=4, padx=(10, 4), pady=(9, 2))
        due_entry = tk.Entry(quick, textvariable=self.main_quick_due_var, width=10, font=(FONT, 8), bg="white", fg=TEXT, relief="flat", bd=0)
        due_entry.grid(row=0, column=5, pady=(8, 2), ipady=5)
        self.button(quick, "今天", lambda: self.set_main_quick_due(0), kind="ghost", small=True).grid(row=0, column=6, padx=(5, 0), pady=(8, 2))
        self.button(quick, "明天", lambda: self.set_main_quick_due(1), kind="ghost", small=True).grid(row=0, column=7, padx=(3, 0), pady=(8, 2))
        ttk.Combobox(quick, textvariable=self.main_quick_priority_var, values=list(PRIORITIES), state="readonly", width=6).grid(row=0, column=8, padx=(7, 0), pady=(8, 2))
        self.main_quick_save_button = self.button(quick, "添加到列表", self.main_quick_save)
        self.main_quick_save_button.grid(row=0, column=9, padx=(7, 10), pady=(8, 2))
        self.main_quick_feedback = tk.Label(quick, text="输入名称后按 Enter 即可添加", font=(FONT, 7), bg="#EEF4F2", fg=MUTED, anchor="w")
        self.main_quick_feedback.grid(row=1, column=1, columnspan=8, sticky="w", pady=(0, 7))
        for entry in (self.main_quick_entry, item_entry, due_entry):
            entry.bind("<Return>", lambda _event: self.main_quick_save())

        filter_row = tk.Frame(parent, bg=SURFACE)
        filter_row.grid(row=3, column=0, sticky="ew", padx=16, pady=12)
        filter_row.grid_columnconfigure(0, weight=2)
        self.search_var = tk.StringVar()
        self.category_filter = tk.StringVar(value="全部类别")
        self.project_filter = tk.StringVar(value="全部事项")
        self.task_sort_var = tk.StringVar(value=TASK_SORTS[self.state["settings"].get("task_sort", "smart")])
        self.search_var.trace_add("write", lambda *_: self.refresh_task_tree())
        search_shell = tk.Frame(filter_row, bg="#F6F5F1", highlightbackground=BORDER, highlightthickness=1)
        search_shell.grid(row=0, column=0, sticky="ew")
        tk.Label(search_shell, text="⌕", font=(FONT, 11), bg="#F6F5F1", fg=MUTED).pack(side="left", padx=(8, 2))
        search = tk.Entry(search_shell, textvariable=self.search_var, font=(FONT, 9), bg="#F6F5F1", fg=TEXT, relief="flat", bd=0)
        search.pack(side="left", fill="x", expand=True, padx=(0, 7), ipady=5)
        self.attach_hint(search, "搜索标题、事项、类别或备注")
        self.category_combo = ttk.Combobox(filter_row, textvariable=self.category_filter, state="readonly", width=15)
        self.category_combo.grid(row=0, column=1, padx=(10, 0))
        self.category_combo.bind("<<ComboboxSelected>>", lambda _: self.refresh_task_tree())
        self.project_combo = ttk.Combobox(filter_row, textvariable=self.project_filter, state="readonly", width=15)
        self.project_combo.grid(row=0, column=2, padx=(10, 0))
        self.project_combo.bind("<<ComboboxSelected>>", lambda _: self.refresh_task_tree())
        self.task_sort_combo = ttk.Combobox(filter_row, textvariable=self.task_sort_var, values=list(TASK_SORTS.values()), state="readonly", width=12)
        self.task_sort_combo.grid(row=0, column=3, padx=(10, 0))
        self.task_sort_combo.bind("<<ComboboxSelected>>", lambda _: self.change_task_sort())

        tk.Frame(parent, bg=BORDER, height=1).grid(row=4, column=0, sticky="ew", padx=16)
        table_frame = tk.Frame(parent, bg=SURFACE)
        table_frame.grid(row=5, column=0, sticky="nsew", padx=16, pady=(8, 0))
        table_frame.grid_rowconfigure(0, weight=1)
        table_frame.grid_columnconfigure(0, weight=1)
        columns = ("title", "project", "priority", "dates", "progress", "status")
        self.task_tree = ttk.Treeview(table_frame, columns=columns, show="headings", selectmode="browse", height=5)
        headings = {"title": "事项名称", "project": "事项 / 类别", "priority": "优先级", "dates": "截止 / 提醒", "progress": "进度", "status": "状态"}
        widths = {"title": 225, "project": 110, "priority": 65, "dates": 140, "progress": 90, "status": 65}
        for column in columns:
            self.task_tree.heading(column, text=headings[column])
            self.task_tree.column(column, width=widths[column], anchor="w", minwidth=60)
        self.task_tree.grid(row=0, column=0, sticky="nsew")
        scrollbar = ttk.Scrollbar(table_frame, orient="vertical", command=self.task_tree.yview)
        scrollbar.grid(row=0, column=1, sticky="ns")
        self.task_tree.configure(yscrollcommand=scrollbar.set)
        self.task_tree.tag_configure("overdue", foreground=DANGER)
        self.task_tree.tag_configure("urgent", foreground="#B33B30")
        self.task_tree.tag_configure("completed", foreground=MUTED)
        self.task_tree.bind("<Double-1>", lambda _: self.edit_selected_task())
        self.task_tree.bind("<Return>", lambda _: self.edit_selected_task())
        self.task_tree.bind("<Delete>", lambda _: self.delete_selected_task())

        bottom = tk.Frame(parent, bg="#F2F0EA")
        bottom.grid(row=6, column=0, sticky="ew", padx=16, pady=(9, 14))
        self.task_count = tk.Label(bottom, text="", font=(FONT, 8), bg="#F2F0EA", fg=MUTED, anchor="w")
        self.task_count.pack(side="left", padx=10, pady=8)
        self.button(bottom, "删除", self.delete_selected_task, kind="danger", small=True).pack(side="right", padx=(4, 7), pady=4)
        self.button(bottom, "完成 / 恢复", self.toggle_selected_task, kind="ghost", small=True).pack(side="right", padx=4, pady=4)
        self.button(bottom, "编辑", self.edit_selected_task, kind="ghost", small=True).pack(side="right", padx=4, pady=4)

    def build_history_panel(self, parent: tk.Frame) -> None:
        parent.grid_rowconfigure(1, weight=1)
        parent.grid_columnconfigure(0, weight=1)
        heading = tk.Frame(parent, bg=SURFACE)
        heading.grid(row=0, column=0, sticky="ew", padx=15, pady=13)
        tk.Label(heading, text="操作历史", font=(FONT, 14, "bold"), bg=SURFACE, fg=TEXT).pack(side="left")
        tk.Label(heading, text="创建、编辑、完成、恢复和删除都会留在这里", font=(FONT, 8), bg=SURFACE, fg=MUTED).pack(side="left", padx=(10, 0), pady=(4, 0))
        frame = tk.Frame(parent, bg=SURFACE)
        frame.grid(row=1, column=0, sticky="nsew", padx=15, pady=(0, 14))
        frame.grid_rowconfigure(0, weight=1)
        frame.grid_columnconfigure(0, weight=1)
        columns = ("time", "action", "title", "detail")
        self.history_tree = ttk.Treeview(frame, columns=columns, show="headings", selectmode="browse")
        for column, label, width in (("time", "时间", 128), ("action", "动作", 72), ("title", "事项", 210), ("detail", "说明", 285)):
            self.history_tree.heading(column, text=label)
            self.history_tree.column(column, width=width, anchor="w", minwidth=60)
        self.history_tree.grid(row=0, column=0, sticky="nsew")
        history_scrollbar = ttk.Scrollbar(frame, orient="vertical", command=self.history_tree.yview)
        history_scrollbar.grid(row=0, column=1, sticky="ns")
        self.history_tree.configure(yscrollcommand=history_scrollbar.set)

    def build_tools_panel(self, parent: tk.Frame) -> None:
        parent.grid_columnconfigure(0, weight=1)
        parent.grid_columnconfigure(1, weight=1)
        parent.grid_rowconfigure(0, weight=1)
        notes = tk.Frame(parent, bg=SURFACE, highlightbackground=BORDER, highlightthickness=1)
        notes.grid(row=0, column=0, sticky="nsew", padx=(14, 7), pady=14)
        shortcuts = tk.Frame(parent, bg=SURFACE, highlightbackground=BORDER, highlightthickness=1)
        shortcuts.grid(row=0, column=1, sticky="nsew", padx=(7, 14), pady=14)
        section = tk.Frame(notes, bg=SURFACE)
        section.pack(fill="x", padx=13, pady=(13, 0))
        tk.Label(section, text="醒目便签", font=(FONT, 13, "bold"), bg=SURFACE, fg=TEXT).pack(side="left")
        self.button(section, "＋ 添加", self.create_note, kind="ghost", small=True).pack(side="right")
        self.note_list = tk.Listbox(notes, height=12, font=(FONT, 9), bg="#FAFBFD", fg=TEXT, relief="flat", highlightthickness=1, highlightbackground=BORDER, activestyle="none")
        self.note_list.pack(fill="both", expand=True, padx=13, pady=(10, 7))
        self.note_list.bind("<Double-1>", lambda _: self.edit_selected_note())
        note_actions = tk.Frame(notes, bg=SURFACE)
        note_actions.pack(fill="x", padx=13, pady=(0, 12))
        self.button(note_actions, "编辑", self.edit_selected_note, kind="ghost", small=True).pack(side="left")
        self.button(note_actions, "删除", self.delete_selected_note, kind="ghost", small=True).pack(side="left", padx=(5, 0))
        section = tk.Frame(shortcuts, bg=SURFACE)
        section.pack(fill="x", padx=13, pady=(13, 0))
        tk.Label(section, text="快捷启动", font=(FONT, 13, "bold"), bg=SURFACE, fg=TEXT).pack(side="left")
        self.button(section, "＋ 添加", self.create_shortcut, kind="ghost", small=True).pack(side="right")
        self.shortcut_frame = tk.Frame(shortcuts, bg=SURFACE)
        self.shortcut_frame.pack(fill="both", expand=True, padx=13, pady=(10, 13))

    def start_floating_windows(self) -> None:
        self.sync_note_windows()
        self.show_widget()

    def show_widget(self) -> None:
        if self.widget is None or not self.widget.winfo_exists():
            self.widget = FloatingWidget(self)
        else:
            self.widget.show_widget()

    def toggle_widget(self) -> None:
        if self.widget is not None and self.widget.winfo_exists() and self.widget.state() != "withdrawn":
            self.widget.hide_widget()
        else:
            self.show_widget()

    def show_main(self) -> None:
        self.refresh_all()
        self.root.deiconify()
        self.root.lift()
        try:
            self.root.attributes("-topmost", True)
            self.root.after(250, lambda: self.root.attributes("-topmost", False) if self.root.winfo_exists() else None)
        except tk.TclError:
            pass
        self.root.focus_force()

    def show_main_with_draft(self, draft: dict[str, Any]) -> None:
        self.show_main()
        self.root.after_idle(lambda: self.focus_main_quick_add(draft))

    def focus_main_quick_add(self, draft: dict[str, Any] | None = None) -> None:
        self.select_tab(0)
        if draft:
            self.main_quick_title_var.set(draft.get("title", ""))
            self.main_quick_project_var.set(draft.get("project", ""))
            self.main_quick_due_var.set(draft.get("due_date", ""))
            self.main_quick_priority_var.set(draft.get("priority", "普通"))
        self.main_quick_feedback.configure(text="输入名称后按 Enter 即可添加", fg=MUTED)
        self.main_quick_entry.focus_force()
        self.main_quick_entry.selection_range(0, "end")

    def set_main_quick_due(self, offset: int) -> None:
        self.main_quick_due_var.set((date.today() + timedelta(days=offset)).isoformat())
        self.main_quick_entry.focus_set()

    def main_quick_save(self) -> None:
        title = self.main_quick_title_var.get().strip()
        due_raw = self.main_quick_due_var.get().strip()
        if not title:
            self.main_quick_feedback.configure(text="请先填写事项名称", fg=DANGER)
            self.main_quick_entry.focus_set()
            return
        if due_raw and as_date(due_raw) is None:
            self.main_quick_feedback.configure(text="截止日期格式应为 YYYY-MM-DD", fg=DANGER)
            return
        task = normalize_task({
            "title": title,
            "project": self.main_quick_project_var.get().strip(),
            "due_date": due_raw,
            "priority": self.main_quick_priority_var.get(),
            "show_on_widget": True,
        })
        if not self.commit_task(task):
            return
        self.main_quick_title_var.set("")
        self.main_quick_project_var.set("")
        self.main_quick_due_var.set("")
        self.main_quick_priority_var.set("普通")
        self.set_view("all")
        self.main_quick_feedback.configure(text=f"已添加：{task['title']}", fg=SUCCESS)
        self.main_quick_entry.focus_set()

    def change_task_sort(self) -> None:
        selected_label = self.task_sort_var.get()
        selected = next((key for key, label in TASK_SORTS.items() if label == selected_label), "smart")
        self.set_task_sort(selected)

    def set_task_sort(self, selected: str) -> None:
        if selected not in TASK_SORTS:
            return
        self.state["settings"]["task_sort"] = selected
        self.save_state(refresh=False)
        if hasattr(self, "task_sort_var"):
            self.task_sort_var.set(TASK_SORTS[selected])
        self.refresh_task_tree()
        if self.widget is not None:
            self.widget.request_refresh()

    def show_task_in_center(self, task_id: str) -> None:
        self.show_main()
        self.select_tab(0)
        self.set_view("all")
        if self.task_tree.exists(task_id):
            self.task_tree.selection_set(task_id)
            self.task_tree.focus(task_id)
            self.task_tree.see(task_id)
            self.task_tree.focus_set()

    def hide_main(self) -> None:
        """Return to the compact widget instead of terminating the resident app."""
        self.show_widget()
        self.root.withdraw()

    def set_view(self, view: str) -> None:
        self.current_view = view
        for name, button in getattr(self, "task_view_buttons", {}).items():
            selected = name == view
            button.configure(bg=ACCENT_SOFT if selected else SURFACE, fg=ACCENT if selected else TEXT)
        self.refresh_task_tree()

    def tasks_for_view(self) -> list[dict[str, Any]]:
        today = date.today()
        search = self.search_var.get().strip().casefold()
        category = self.category_filter.get()
        project = self.project_filter.get()
        tasks = self.state["tasks"]
        if self.current_view == "today":
            tasks = [task for task in tasks if not is_completed(task) and (is_overdue(task, today) or is_due_today(task, today) or as_date(task.get("start_date")) == today or (as_datetime(task.get("reminder_at")) or datetime.min).date() == today)]
        elif self.current_view == "upcoming":
            tasks = [task for task in tasks if not is_completed(task) and as_date(task.get("due_date")) is not None and (as_date(task.get("due_date")) or date.max) > today]
        elif self.current_view == "completed":
            tasks = [task for task in tasks if is_completed(task)]
        else:
            tasks = [task for task in tasks if not is_completed(task)]
        if category != "全部类别":
            tasks = [task for task in tasks if task.get("category", "").casefold() == category.casefold()]
        if project != "全部事项":
            tasks = [task for task in tasks if task.get("project", "").casefold() == project.casefold()]
        if search:
            tasks = [task for task in tasks if search in " ".join(str(task.get(key, "")) for key in ("title", "project", "category", "notes")).casefold()]
        sort_mode = self.state["settings"].get("task_sort", "smart")
        if sort_mode == "priority":
            return sorted(tasks, key=lambda task: (priority_rank(task), as_date(task.get("due_date")) or date.max, task.get("title", "").casefold()))
        if sort_mode == "due":
            return sorted(tasks, key=lambda task: (as_date(task.get("due_date")) or date.max, priority_rank(task), task.get("title", "").casefold()))
        if sort_mode == "progress":
            return sorted(tasks, key=lambda task: (-clamp_int(task.get("progress"), 0, 100, 0), priority_rank(task), as_date(task.get("due_date")) or date.max))
        if sort_mode == "updated":
            return sorted(tasks, key=lambda task: task.get("updated_at", ""), reverse=True)
        if sort_mode == "title":
            return sorted(tasks, key=lambda task: task.get("title", "").casefold())
        return sorted(tasks, key=lambda task: (0 if is_overdue(task, today) else 1 if is_due_today(task, today) else 2, priority_rank(task), as_date(task.get("due_date")) or date.max, task.get("title", "").casefold()))

    def widget_theme(self) -> dict[str, str]:
        return WIDGET_THEMES.get(self.state["settings"].get("widget_theme", "light"), WIDGET_THEMES["light"])

    def _widget_candidates(self, view: str) -> list[dict[str, Any]]:
        today = date.today()
        settings = self.state["settings"]
        item_filter = settings.get("widget_item_filter", "").casefold()
        category_filter = settings.get("widget_category_filter", "").casefold()
        tasks = [task for task in self.state["tasks"] if not is_completed(task) and task.get("show_on_widget", True)]
        if item_filter:
            tasks = [task for task in tasks if task.get("project", "").casefold() == item_filter]
        if category_filter:
            tasks = [task for task in tasks if task.get("category", "").casefold() == category_filter]
        if view == "today":
            tasks = [task for task in tasks if is_overdue(task, today) or is_due_today(task, today) or as_date(task.get("start_date")) == today or (as_datetime(task.get("reminder_at")) or datetime.min).date() == today]
        elif view == "overdue":
            tasks = [task for task in tasks if is_overdue(task, today)]
        elif view == "week":
            tasks = [task for task in tasks if (due := as_date(task.get("due_date"))) is not None and today <= due <= today + timedelta(days=7)]
        elif view == "undated":
            tasks = [task for task in tasks if as_date(task.get("due_date")) is None]
        return tasks

    def widget_tasks(self) -> list[dict[str, Any]]:
        today = date.today()
        tasks = self._widget_candidates(self.state["settings"].get("widget_view", "today"))
        sort_mode = self.state["settings"].get("task_sort", "smart")
        if sort_mode == "priority":
            ordered = sorted(tasks, key=lambda task: (priority_rank(task), as_date(task.get("due_date")) or date.max, task.get("title", "").casefold()))
        elif sort_mode == "due":
            ordered = sorted(tasks, key=lambda task: (as_date(task.get("due_date")) or date.max, priority_rank(task), task.get("title", "").casefold()))
        elif sort_mode == "progress":
            ordered = sorted(tasks, key=lambda task: (-clamp_int(task.get("progress"), 0, 100, 0), priority_rank(task), as_date(task.get("due_date")) or date.max))
        elif sort_mode == "updated":
            ordered = sorted(tasks, key=lambda task: task.get("updated_at", ""), reverse=True)
        elif sort_mode == "title":
            ordered = sorted(tasks, key=lambda task: task.get("title", "").casefold())
        else:
            ordered = sorted(tasks, key=lambda task: (0 if is_overdue(task, today) else 1 if is_due_today(task, today) else 2 if as_date(task.get("start_date")) == today else 3, priority_rank(task), as_date(task.get("due_date")) or date.max))
        return ordered[:6]

    def widget_task_count(self) -> int:
        return len(self._widget_candidates("all"))

    def widget_view_task_count(self, view: str | None = None) -> int:
        selected = view or self.state["settings"].get("widget_view", "today")
        return len(self._widget_candidates(selected))

    def set_widget_view(self, view: str) -> None:
        if view not in WIDGET_VIEWS or self.state["settings"].get("widget_view") == view:
            return
        self.state["settings"]["widget_view"] = view
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.request_refresh()

    def set_widget_filter(self, key: str, value: str) -> None:
        if key not in ("widget_item_filter", "widget_category_filter") or self.state["settings"].get(key) == value:
            return
        self.state["settings"][key] = value
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.request_refresh()

    def clear_widget_filters(self) -> None:
        self.state["settings"]["widget_item_filter"] = ""
        self.state["settings"]["widget_category_filter"] = ""
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.request_refresh()

    def set_widget_theme(self, theme: str) -> None:
        if theme not in WIDGET_THEMES or self.state["settings"].get("widget_theme") == theme:
            return
        self.state["settings"]["widget_theme"] = theme
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.request_refresh()

    def set_widget_background_opacity(self, opacity: int) -> None:
        opacity = clamp_int(opacity, 0, 100, 28)
        if self.state["settings"].get("widget_background_opacity") == opacity:
            return
        self.state["settings"]["widget_background_opacity"] = opacity
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.request_refresh()

    def set_widget_content_opacity(self, opacity: int) -> None:
        opacity = clamp_int(opacity, 35, 100, 100)
        if self.state["settings"].get("widget_content_opacity") == opacity:
            return
        self.state["settings"]["widget_content_opacity"] = opacity
        self.state["settings"]["widget_opacity"] = opacity
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.apply_window_opacity()
            self.widget.request_refresh()

    def set_widget_opacity(self, opacity: int) -> None:
        self.set_widget_content_opacity(opacity)

    def set_widget_title_lines(self, lines: int) -> None:
        lines = clamp_int(lines, 1, 3, 2)
        if self.state["settings"].get("widget_title_lines") == lines:
            return
        self.state["settings"]["widget_title_lines"] = lines
        self.save_state(refresh=False)
        if self.widget is not None:
            self.widget.request_refresh()

    def important_note(self) -> dict[str, Any] | None:
        notes = [note for note in self.state["notes"] if note.get("content")]
        if not notes:
            return None
        visible = [note for note in notes if note.get("desktop_visible", False)]
        return max(visible or notes, key=lambda note: note.get("updated_at", ""))

    def projects(self) -> list[str]:
        return sorted({task["project"] for task in self.state["tasks"] if task.get("project")}, key=str.casefold)

    def categories(self) -> list[str]:
        return sorted({task["category"] for task in self.state["tasks"] if task.get("category")}, key=str.casefold)

    def refresh_all(self) -> None:
        self.refresh_filter_choices()
        self.refresh_task_tree()
        self.refresh_dashboard()
        self.refresh_notes()
        self.refresh_shortcuts()
        self.refresh_history()
        if self.widget is not None and self.widget.winfo_exists():
            self.widget.request_refresh()

    def refresh_filter_choices(self) -> None:
        current_category = self.category_filter.get() or "全部类别"
        current_project = self.project_filter.get() or "全部事项"
        categories = ["全部类别", *self.categories()]
        projects = ["全部事项", *self.projects()]
        self.category_combo["values"] = categories
        self.project_combo["values"] = projects
        self.category_filter.set(current_category if current_category in categories else "全部类别")
        self.project_filter.set(current_project if current_project in projects else "全部事项")

    def refresh_task_tree(self) -> None:
        if not hasattr(self, "task_tree"):
            return
        for name, button in getattr(self, "task_view_buttons", {}).items():
            selected_view = name == self.current_view
            button.configure(bg=ACCENT_SOFT if selected_view else SURFACE, fg=ACCENT if selected_view else TEXT)
        selected = self.selected_task_id()
        tasks = self.tasks_for_view()
        for item in self.task_tree.get_children():
            self.task_tree.delete(item)
        for task in tasks:
            due_text = relative_date_text(task.get("due_date"))
            dates = f"{due_text} · {format_datetime(task.get('reminder_at'))}"
            title = task["title"]
            tags: tuple[str, ...] = ("completed",) if is_completed(task) else ("overdue",) if is_overdue(task) else ("urgent",) if task.get("priority") == "紧急" else ()
            project = task["project"] or task["category"] or "—"
            progress_text = f"{task['step_current']}/{task['step_total']} · {task['progress']}%" if task.get("step_total") else f"{task['progress']}%"
            self.task_tree.insert("", "end", iid=task["id"], values=(title, project, task["priority"], dates, progress_text, task["status"]), tags=tags)
        if selected and self.task_tree.exists(selected):
            self.task_tree.selection_set(selected)
            self.task_tree.focus(selected)
        titles = {
            "today": ("今天", "到期、逾期、今日开始或今日提醒的事项"),
            "upcoming": ("即将到期", "提前安排未来的截止事项"),
            "all": ("全部进行中", "按紧急程度和截止日期排序"),
            "completed": ("已完成", "回顾已经完成的工作"),
        }
        title, subtitle = titles[self.current_view]
        self.view_title.configure(text=title)
        self.view_subtitle.configure(text=subtitle)
        self.task_count.configure(text="当前没有匹配的待办。" if not tasks else f"显示 {len(tasks)} 项待办 · 双击可编辑 · 底部按钮可完成或恢复")

    def refresh_dashboard(self) -> None:
        today = date.today()
        dated = [task for task in self.state["tasks"] if as_date(task.get("due_date")) or as_date(task.get("start_date")) or as_datetime(task.get("reminder_at"))]
        today_tasks = [task for task in dated if is_overdue(task, today) or is_due_today(task, today) or as_date(task.get("start_date")) == today or (as_datetime(task.get("reminder_at")) or datetime.min).date() == today]
        completed = sum(1 for task in today_tasks if is_completed(task))
        overdue = sum(1 for task in self.state["tasks"] if is_overdue(task, today))
        open_count = sum(1 for task in self.state["tasks"] if not is_completed(task))
        today_open = sum(1 for task in today_tasks if not is_completed(task))
        percentage = round(completed * 100 / len(today_tasks)) if today_tasks else 0
        text = "今天没有日期任务" if not today_tasks else f"今天 {len(today_tasks)} 项 · 完成 {completed} 项" + (f" · 逾期 {overdue} 项" if overdue else "")
        self.today_summary.configure(text=text)
        metrics = getattr(self, "metric_values", {})
        if metrics:
            metrics["open"].configure(text=str(open_count))
            metrics["today"].configure(text=str(today_open))
            metrics["overdue"].configure(text=str(overdue))
            metrics["done"].configure(text=f"{percentage}%")

    def refresh_history(self) -> None:
        if not hasattr(self, "history_tree"):
            return
        for item in self.history_tree.get_children():
            self.history_tree.delete(item)
        ordered = sorted(self.state.get("history", []), key=lambda item: item.get("timestamp", ""), reverse=True)
        for item in ordered:
            timestamp = as_datetime(item.get("timestamp"))
            time_text = timestamp.strftime("%Y-%m-%d %H:%M") if timestamp else item.get("timestamp", "")
            self.history_tree.insert("", "end", iid=item["id"], values=(time_text, item["action"], item["title"], item["detail"] or "—"))

    def refresh_notes(self) -> None:
        self.note_list.delete(0, "end")
        ordered = sorted(self.state["notes"], key=lambda note: note.get("updated_at", ""), reverse=True)
        ordered = sorted(ordered, key=lambda note: not note.get("desktop_visible", False))
        self.note_list_ids = []
        for note in ordered:
            prefix = "📌" if note.get("desktop_visible") else "▢"
            preview = note["content"].replace("\n", " ")[:24] or "空白便签"
            self.note_list.insert("end", f"{prefix} {note['title']} · {preview}")
            self.note_list_ids.append(note["id"])

    def refresh_shortcuts(self) -> None:
        for child in self.shortcut_frame.winfo_children():
            child.destroy()
        shortcuts = sorted(self.state["shortcuts"], key=lambda item: item["name"].casefold())
        if not shortcuts:
            tk.Label(self.shortcut_frame, text="添加网站、文件夹或应用程序，便于一键启动。", font=(FONT, 8), bg=SURFACE, fg=MUTED, justify="left", wraplength=240).grid(row=0, column=0, sticky="w")
            return
        for index, shortcut in enumerate(shortcuts):
            cell = tk.Frame(self.shortcut_frame, bg=ACCENT_SOFT)
            cell.grid(row=index // 3, column=index % 3, padx=(0, 6), pady=(0, 6), sticky="nsew")
            button = tk.Button(cell, text=f"{shortcut['icon']}\n{shortcut['name']}", command=lambda item=shortcut: self.launch_shortcut(item), font=(FONT, 8), bg=ACCENT_SOFT, fg=TEXT, activebackground="#DDE0FF", relief="flat", bd=0, width=7, height=3, cursor="hand2", justify="center")
            button.pack(fill="both", expand=True)
            menu = tk.Menu(button, tearoff=False)
            menu.add_command(label="编辑", command=lambda item=shortcut: self.edit_shortcut(item["id"]))
            menu.add_command(label="删除", command=lambda item=shortcut: self.delete_shortcut(item["id"]))
            button.bind("<Button-3>", lambda event, popup=menu: popup.tk_popup(event.x_root, event.y_root))
        for column in range(3):
            self.shortcut_frame.grid_columnconfigure(column, weight=1)

    def selected_task_id(self) -> str | None:
        selection = self.task_tree.selection() if hasattr(self, "task_tree") else ()
        return selection[0] if selection else None

    def task_by_id(self, task_id: str | None) -> dict[str, Any] | None:
        return next((task for task in self.state["tasks"] if task["id"] == task_id), None)

    def note_by_id(self, note_id: str | None) -> dict[str, Any] | None:
        return next((note for note in self.state["notes"] if note["id"] == note_id), None)

    def shortcut_by_id(self, shortcut_id: str | None) -> dict[str, Any] | None:
        return next((item for item in self.state["shortcuts"] if item["id"] == shortcut_id), None)

    def create_task(self) -> None:
        existing = self.active_dialogs.get("task")
        if existing is not None and existing.winfo_exists():
            existing.lift()
            existing.focus_force()
            return
        TaskEditor(self, None)

    def edit_task(self, task_id: str | None) -> None:
        task = self.task_by_id(task_id)
        if task:
            existing = self.active_dialogs.get("task")
            if existing is not None and existing.winfo_exists():
                existing.lift()
                existing.focus_force()
                return
            TaskEditor(self, task)

    def edit_selected_task(self) -> None:
        if not self.selected_task_id():
            messagebox.showinfo(APP_NAME, "请先选中一项待办。", parent=self.root)
            return
        self.edit_task(self.selected_task_id())

    @staticmethod
    def _append_history(
        state: dict[str, Any],
        action: str,
        title: str,
        detail: str = "",
        entity_type: str = "task",
        entity_id: str = "",
    ) -> None:
        state.setdefault("history", []).append(normalize_history_item({
            "action": action,
            "title": title,
            "detail": detail,
            "entity_type": entity_type,
            "entity_id": entity_id,
        }))
        state["history"] = state["history"][-MAX_HISTORY:]

    def _commit_candidate(self, candidate: dict[str, Any], refresh: bool = True) -> bool:
        normalized = normalize_state(candidate)
        try:
            self.store.save(normalized)
        except OSError as exc:
            self.notify_user(f"保存失败：{exc}", error=True)
            return False
        self.state = normalized
        if refresh:
            self.refresh_all()
            self.sync_note_windows()
        return True

    def commit_task(self, task: dict[str, Any]) -> bool:
        candidate = copy.deepcopy(self.state)
        existing = next((item for item in candidate["tasks"] if item["id"] == task["id"]), None)
        if existing:
            index = candidate["tasks"].index(existing)
            candidate["tasks"][index] = task
            detail = f"{task['status']} · {task['progress']}%"
            self._append_history(candidate, "编辑", task["title"], detail, entity_id=task["id"])
        else:
            candidate["tasks"].append(task)
            detail = f"截止 {format_date(task.get('due_date'))}"
            self._append_history(candidate, "创建", task["title"], detail, entity_id=task["id"])
        return self._commit_candidate(candidate)

    def toggle_task_completed(self, task_id: str | None) -> None:
        candidate = copy.deepcopy(self.state)
        task = next((item for item in candidate["tasks"] if item["id"] == task_id), None)
        if not task:
            return
        if is_completed(task):
            task["status"] = "进行中"
            if task.get("step_total") and task.get("step_current", 0) >= task["step_total"]:
                task["step_current"] = max(0, task["step_total"] - 1)
                task["progress"] = round(task["step_current"] * 100 / task["step_total"])
            elif task["progress"] == 100:
                task["progress"] = 0
            action = "恢复"
        else:
            task["status"] = "已完成"
            task["progress"] = 100
            if task.get("step_total"):
                task["step_current"] = task["step_total"]
            action = "完成"
        task["updated_at"] = now_iso()
        self._append_history(candidate, action, task["title"], f"进度 {task['progress']}%", entity_id=task["id"])
        if self._commit_candidate(candidate) and self.widget is not None:
            self.widget.show_toast("已完成 · 可在历史中查看" if action == "完成" else "已恢复到进行中")

    def adjust_task_step(self, task_id: str, offset: int) -> None:
        candidate = copy.deepcopy(self.state)
        task = next((item for item in candidate["tasks"] if item["id"] == task_id), None)
        if not task or not task.get("step_total") or offset == 0:
            return
        total = clamp_int(task.get("step_total"), 1, 99, 1)
        previous = clamp_int(task.get("step_current"), 0, total, 0)
        current = max(0, min(total, previous + (1 if offset > 0 else -1)))
        if current == previous:
            return
        task["step_current"] = current
        task["progress"] = round(current * 100 / total)
        task["status"] = "已完成" if current == total else "进行中" if current else "未开始"
        task["updated_at"] = now_iso()
        self._append_history(candidate, "推进步骤", task["title"], f"{current}/{total} · {task['progress']}%", entity_id=task["id"])
        self._commit_candidate(candidate)

    def toggle_selected_task(self) -> None:
        if not self.selected_task_id():
            messagebox.showinfo(APP_NAME, "请先选中一项待办。", parent=self.root)
            return
        self.toggle_task_completed(self.selected_task_id())

    def hide_task_from_widget(self, task_id: str) -> None:
        candidate = copy.deepcopy(self.state)
        task = next((item for item in candidate["tasks"] if item["id"] == task_id), None)
        if not task:
            return
        task["show_on_widget"] = False
        task["updated_at"] = now_iso()
        self._append_history(candidate, "移出悬浮窗", task["title"], "仍保留在任务中心", entity_id=task["id"])
        if self._commit_candidate(candidate) and self.widget is not None:
            self.widget.show_toast("已移出悬浮窗 · 任务仍保留")

    def delete_task_by_id(self, task_id: str, owner: tk.Misc | None = None) -> None:
        task = self.task_by_id(task_id)
        if not task:
            return
        if not messagebox.askyesno("删除待办", f"确定删除待办“{task['title']}”吗？\n删除后无法恢复。", parent=owner or self.visible_owner()):
            return
        candidate = copy.deepcopy(self.state)
        target = next((item for item in candidate["tasks"] if item["id"] == task_id), None)
        if target:
            candidate["tasks"].remove(target)
            self._append_history(candidate, "删除", task["title"], "待办已删除", entity_id=task["id"])
            self._commit_candidate(candidate)

    def delete_selected_task(self) -> None:
        task = self.task_by_id(self.selected_task_id())
        if not task:
            messagebox.showinfo(APP_NAME, "请先选中一项待办。", parent=self.root)
            return
        self.delete_task_by_id(task["id"], owner=self.root)

    def create_note(self) -> None:
        existing = self.active_dialogs.get("note")
        if existing is not None and existing.winfo_exists():
            existing.lift()
            existing.focus_force()
            return
        NoteEditor(self, None)

    def selected_note_id(self) -> str | None:
        selection = self.note_list.curselection()
        return self.note_list_ids[selection[0]] if selection else None

    def edit_note_by_id(self, note_id: str | None) -> None:
        note = self.note_by_id(note_id)
        if note:
            existing = self.active_dialogs.get("note")
            if existing is not None and existing.winfo_exists():
                existing.lift()
                existing.focus_force()
                return
            NoteEditor(self, note)

    def edit_selected_note(self) -> None:
        note_id = self.selected_note_id()
        if not note_id:
            messagebox.showinfo(APP_NAME, "请先选中一张便签。", parent=self.root)
            return
        self.edit_note_by_id(note_id)

    def commit_note(self, note: dict[str, Any]) -> bool:
        candidate = copy.deepcopy(self.state)
        existing = next((item for item in candidate["notes"] if item["id"] == note["id"]), None)
        if existing:
            candidate["notes"][candidate["notes"].index(existing)] = note
            action = "编辑便签"
        else:
            candidate["notes"].append(note)
            action = "创建便签"
        self._append_history(candidate, action, note["title"], note["content"][:60], "note", note["id"])
        return self._commit_candidate(candidate)

    def delete_selected_note(self) -> None:
        note = self.note_by_id(self.selected_note_id())
        if not note:
            messagebox.showinfo(APP_NAME, "请先选中一张便签。", parent=self.root)
            return
        if messagebox.askyesno("删除便签", f"确定删除便签“{note['title']}”吗？", parent=self.root):
            candidate = copy.deepcopy(self.state)
            target = next((item for item in candidate["notes"] if item["id"] == note["id"]), None)
            if target:
                candidate["notes"].remove(target)
                self._append_history(candidate, "删除便签", note["title"], entity_type="note", entity_id=note["id"])
                self._commit_candidate(candidate)

    def hide_note_on_desktop(self, note_id: str) -> None:
        candidate = copy.deepcopy(self.state)
        note = next((item for item in candidate["notes"] if item["id"] == note_id), None)
        if not note:
            return
        note["desktop_visible"] = False
        note["updated_at"] = now_iso()
        self._append_history(candidate, "隐藏便签", note["title"], entity_type="note", entity_id=note_id)
        self._commit_candidate(candidate)

    def persist_note_position(self, note_id: str, left: int, top: int) -> None:
        note = self.note_by_id(note_id)
        if not note:
            return
        note["position"] = [max(-300, left), max(0, top)]
        try:
            self.store.save(self.state)
        except OSError as exc:
            self.notify_user(f"便签位置保存失败：{exc}", error=True)

    def sync_note_windows(self) -> None:
        desired = {note["id"]: note for note in self.state["notes"] if note.get("desktop_visible")}
        for note_id, window in list(self.note_windows.items()):
            if note_id not in desired or not window.winfo_exists():
                try:
                    window.destroy()
                except tk.TclError:
                    pass
                self.note_windows.pop(note_id, None)
        for note_id, note in desired.items():
            existing = self.note_windows.get(note_id)
            if existing and existing.winfo_exists():
                existing.render(note)
            else:
                self.note_windows[note_id] = StickyNoteWindow(self, note)

    def create_shortcut(self) -> None:
        existing = self.active_dialogs.get("shortcut")
        if existing is not None and existing.winfo_exists():
            existing.lift()
            existing.focus_force()
            return
        ShortcutEditor(self, None)

    def favorite_shortcuts(self) -> list[dict[str, Any]]:
        shortcuts = {item["id"]: item for item in self.state["shortcuts"]}
        selected_ids = self.state["settings"].get("widget_shortcut_ids", [])
        selected = [shortcuts[item_id] for item_id in selected_ids if item_id in shortcuts]
        if selected or self.state["settings"].get("widget_shortcuts_initialized", False):
            return selected[:4]
        return sorted(shortcuts.values(), key=lambda item: item["name"].casefold())[:4]

    def pin_shortcut(self, shortcut_id: str) -> None:
        if not self.shortcut_by_id(shortcut_id):
            return
        selected_ids = list(self.state["settings"].get("widget_shortcut_ids", []))
        if not selected_ids:
            selected_ids = [item["id"] for item in self.favorite_shortcuts()]
        selected_ids = [item_id for item_id in selected_ids if item_id != shortcut_id]
        self.state["settings"]["widget_shortcut_ids"] = [shortcut_id, *selected_ids][:4]
        self.state["settings"]["widget_shortcuts_initialized"] = True
        self.save_state()

    def unpin_shortcut(self, shortcut_id: str) -> None:
        selected_ids = list(self.state["settings"].get("widget_shortcut_ids", []))
        if not selected_ids:
            selected_ids = [item["id"] for item in self.favorite_shortcuts()]
        self.state["settings"]["widget_shortcut_ids"] = [item_id for item_id in selected_ids if item_id != shortcut_id]
        self.state["settings"]["widget_shortcuts_initialized"] = True
        self.save_state()

    def edit_shortcut(self, shortcut_id: str) -> None:
        shortcut = self.shortcut_by_id(shortcut_id)
        if shortcut:
            existing = self.active_dialogs.get("shortcut")
            if existing is not None and existing.winfo_exists():
                existing.lift()
                existing.focus_force()
                return
            ShortcutEditor(self, shortcut)

    def commit_shortcut(self, shortcut: dict[str, Any]) -> bool:
        candidate = copy.deepcopy(self.state)
        existing = next((item for item in candidate["shortcuts"] if item["id"] == shortcut["id"]), None)
        if existing:
            candidate["shortcuts"][candidate["shortcuts"].index(existing)] = shortcut
            action = "编辑快捷方式"
        else:
            candidate["shortcuts"].append(shortcut)
            action = "创建快捷方式"
        self._append_history(candidate, action, shortcut["name"], shortcut["target"], "shortcut", shortcut["id"])
        return self._commit_candidate(candidate)

    def delete_shortcut(self, shortcut_id: str) -> None:
        shortcut = self.shortcut_by_id(shortcut_id)
        if shortcut and messagebox.askyesno("删除快捷方式", f"确定删除快捷方式“{shortcut['name']}”吗？", parent=self.visible_owner()):
            candidate = copy.deepcopy(self.state)
            target = next((item for item in candidate["shortcuts"] if item["id"] == shortcut["id"]), None)
            if target:
                candidate["shortcuts"].remove(target)
                candidate["settings"]["widget_shortcut_ids"] = [item_id for item_id in candidate["settings"].get("widget_shortcut_ids", []) if item_id != shortcut_id]
                self._append_history(candidate, "删除快捷方式", shortcut["name"], entity_type="shortcut", entity_id=shortcut["id"])
                self._commit_candidate(candidate)

    def launch_shortcut(self, shortcut: dict[str, Any]) -> None:
        target = shortcut["target"].strip()
        if target.startswith(("https://", "http://")):
            try:
                opened = webbrowser.open(target, new=2)
            except (OSError, webbrowser.Error) as exc:
                self.notify_user(f"无法打开网址：{exc}", error=True)
                return
            if not opened:
                self.notify_user("系统没有可用的浏览器，网址未打开。", error=True)
            return
        if os.path.exists(target):
            try:
                os.startfile(target)  # type: ignore[attr-defined]  # Windows-only by design.
            except OSError as exc:
                self.notify_user(f"无法启动“{shortcut['name']}”：{exc}", error=True)
            return
        self.notify_user("快捷方式目标不存在，或不是 HTTP/HTTPS 网址。请在详情中编辑。", error=True)

    def validate_date(self, raw: str, label: str, parent: tk.Misc) -> date | None | bool:
        if not raw:
            return None
        try:
            return date.fromisoformat(raw)
        except ValueError:
            messagebox.showwarning("待办详情", f"{label}格式应为 YYYY-MM-DD，例如 2026-08-27。", parent=parent)
            return False

    def validate_datetime(self, raw: str, parent: tk.Misc) -> datetime | None | bool:
        if not raw:
            return None
        try:
            return datetime.strptime(raw, "%Y-%m-%d %H:%M")
        except ValueError:
            messagebox.showwarning("待办详情", "提醒时间格式应为 YYYY-MM-DD HH:MM，例如 2026-08-27 09:30。", parent=parent)
            return False

    def persist_widget_position(self, left: int, top: int) -> None:
        left, top = self.clamp_window_position(left, top, FloatingWidget.WIDTH, self.widget.winfo_height() if self.widget else 260)
        self.state["settings"]["widget_position"] = [left, top]
        try:
            self.store.save(self.state)
        except OSError as exc:
            self.notify_user(f"悬浮窗位置保存失败：{exc}", error=True)

    def save_state(self, refresh: bool = True) -> None:
        self._commit_candidate(copy.deepcopy(self.state), refresh=refresh)

    def check_reminders(self) -> None:
        now = datetime.now()
        triggered: list[dict[str, Any]] = []
        changed = False
        for task in self.state["tasks"]:
            reminder = as_datetime(task.get("reminder_at"))
            if not is_completed(task) and reminder and reminder <= now and not task.get("reminder_sent"):
                task["reminder_sent"] = True
                task["updated_at"] = now_iso()
                triggered.append(task)
                changed = True
        if changed:
            self.save_state()
        for index, task in enumerate(triggered):
            self.root.after(index * 240, lambda item=task: self.show_reminder(item))
        self.root.after(45_000, self.check_reminders)

    def show_reminder(self, task: dict[str, Any]) -> None:
        popup = tk.Toplevel(self.root)
        popup.title("待办提醒")
        popup.configure(bg="#FFF3DF")
        popup.attributes("-topmost", True)
        popup.resizable(False, False)
        left = max(20, popup.winfo_screenwidth() - 405)
        popup.geometry(f"365x188+{left}+80")
        tk.Label(popup, text="⏰ 待办提醒", font=(FONT, 14, "bold"), bg="#FFF3DF", fg="#7B4B16").pack(anchor="w", padx=20, pady=(17, 5))
        tk.Label(popup, text=task["title"], font=(FONT, 12, "bold"), bg="#FFF3DF", fg=TEXT, anchor="w", justify="left", wraplength=320).pack(fill="x", padx=20)
        tk.Label(popup, text=f"事项：{task['project'] or '未分类'}   截止：{format_date(task['due_date'])}", font=(FONT, 9), bg="#FFF3DF", fg=MUTED).pack(anchor="w", padx=20, pady=(6, 12))
        footer = tk.Frame(popup, bg="#FFF3DF")
        footer.pack(fill="x", padx=20)
        self.button(footer, "查看", lambda: (self.show_main(), self.edit_task(task["id"]), popup.destroy()), kind="ghost", small=True).pack(side="right")
        self.button(footer, "完成", lambda: (self.toggle_task_completed(task["id"]), popup.destroy()), kind="primary", small=True).pack(side="right", padx=(0, 7))
        popup.after(18_000, lambda: popup.destroy() if popup.winfo_exists() else None)

    def quit_app(self) -> None:
        owner = self.visible_owner()
        if not messagebox.askyesno(APP_NAME, "确定退出吗？悬浮窗和便签将一并关闭。", parent=owner):
            return
        self.save_state(refresh=False)
        for window in list(self.note_windows.values()):
            try:
                window.destroy()
            except tk.TclError:
                pass
        if self.widget is not None:
            try:
                self.widget.destroy()
            except tk.TclError:
                pass
        self.root.destroy()


def run_self_test(path: Path) -> int:
    """Exercise schema normalization and atomic persistence without opening a GUI."""
    store = JsonStore(path)
    state = blank_state()
    state["tasks"] = [
        normalize_task({"title": "验证任务", "due_date": "2026-08-30", "progress": 25, "status": "进行中"}),
        normalize_task({"title": "步骤任务", "step_current": 2, "step_total": 5, "status": "进行中"}),
    ]
    state["notes"] = [normalize_note({"title": "验证便签", "content": "请检查提醒", "desktop_visible": True})]
    state["shortcuts"] = [normalize_shortcut({"name": "验证网址", "target": "https://example.com"})]
    state["settings"]["widget_background_opacity"] = 0
    state["settings"]["widget_content_opacity"] = 70
    store.save(state)
    loaded = store.load()
    assert len(loaded["tasks"]) == 2
    assert loaded["tasks"][0]["progress"] == 25
    assert loaded["tasks"][1]["progress"] == 40
    assert loaded["tasks"][1]["step_current"] == 2 and loaded["tasks"][1]["step_total"] == 5
    assert loaded["settings"]["widget_background_opacity"] == 0
    assert loaded["settings"]["widget_content_opacity"] == 70
    assert loaded["notes"][0]["desktop_visible"] is True
    assert loaded["shortcuts"][0]["target"] == "https://example.com"
    path.unlink(missing_ok=True)
    print("SELFTEST OK: persistence, glass settings, step progress, task/note/shortcut/history fields")
    return 0


def run_ui_self_test(path: Path, report_path: Path | None = None) -> int:
    """Invoke real Tk buttons and assert that every modal grab belongs to a visible window."""
    global FONT
    checks: list[str] = []
    root: tk.Tk | None = None

    def require(condition: bool, label: str) -> None:
        if not condition:
            raise AssertionError(label)
        checks.append(label)

    try:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.unlink(missing_ok=True)
        root = tk.Tk()
        FONT = select_chinese_font(root)
        app = DeskTodoApp(root, JsonStore(path), test_mode=True)
        app.start_floating_windows()

        def pump(milliseconds: int = 80) -> None:
            deadline = time.perf_counter() + milliseconds / 1000
            while time.perf_counter() < deadline:
                root.update()
                time.sleep(0.005)

        def require_grab_visible(label: str) -> None:
            current = root.grab_current()
            require(current is None or bool(current.winfo_viewable()), label)

        pump(120)
        widget = app.widget
        require(widget is not None and bool(widget.winfo_viewable()), "floating widget is visible")
        require(FONT in FONT_CANDIDATES[:-1], "Source Han compatible Chinese font is selected")
        widget.add_button.invoke()
        pump()
        require(widget.quick_add_open and bool(widget.quick_entry.winfo_viewable()), "add button opens visible quick form")
        widget.quick_title_var.set("UI 回归任务")
        widget._set_quick_due(0)
        pump()
        require(widget.quick_due_var.get() == date.today().isoformat(), "quick date preset selects today")
        widget.quick_project_var.set("测试")
        widget.quick_save_button.invoke()
        pump(140)
        require(len(app.state["tasks"]) == 1, "quick save creates task")
        task_id = app.state["tasks"][0]["id"]
        require(JsonStore(path).load()["tasks"][0]["title"] == "UI 回归任务", "quick save persists JSON")

        require(not hasattr(widget, "menu_button") and task_id in widget.task_open_targets, "widget has no overflow menu and task content stays actionable")
        require(not widget.settings_open and not widget.shortcuts_open, "default desktop layer shows only dock icons and tasks")

        root.withdraw()
        widget.note_button.invoke()
        pump(120)
        note_editor = app.active_dialogs.get("note")
        require(note_editor is not None and bool(note_editor.save_button.winfo_viewable()), "note icon opens an editor with a visible save action")  # type: ignore[attr-defined]
        note_editor.title_var.set("UI 便签")  # type: ignore[attr-defined]
        note_editor.content_box.insert("1.0", "醒目提醒")  # type: ignore[attr-defined]
        note_editor.save_button.invoke()  # type: ignore[attr-defined]
        pump(360)
        require(len(app.state["notes"]) == 1 and app.state["notes"][0]["title"] == "UI 便签", "note icon save creates a desktop note")
        require_grab_visible("no hidden modal grab after note icon save")

        widget.shortcuts_button.invoke()
        pump()
        require(widget.shortcuts_open and bool(widget.shortcut_button.winfo_viewable()), "shortcut expander reveals backup launch items and add action")
        widget.shortcut_button.invoke()
        pump(120)
        shortcut_editor = app.active_dialogs.get("shortcut")
        require(shortcut_editor is not None and bool(shortcut_editor.save_button.winfo_viewable()), "shortcut icon opens an editor with a visible save action")  # type: ignore[attr-defined]
        shortcut_editor.name_var.set("示例")  # type: ignore[attr-defined]
        shortcut_editor.target_var.set("https://example.com")  # type: ignore[attr-defined]
        shortcut_editor.save_button.invoke()  # type: ignore[attr-defined]
        pump(360)
        require(len(app.state["shortcuts"]) == 1 and app.state["shortcuts"][0]["name"] == "示例", "shortcut icon save creates a launch item")
        require_grab_visible("no hidden modal grab after shortcut icon save")
        require(app.favorite_shortcuts()[0]["name"] == "示例", "first shortcut is promoted to the visible dock")
        backup_shortcut = normalize_shortcut({"name": "备用", "target": "https://example.org", "icon": "B"})
        app.commit_shortcut(backup_shortcut)
        app.pin_shortcut(backup_shortcut["id"])
        pump()
        require(app.favorite_shortcuts()[0]["id"] == backup_shortcut["id"], "backup shortcut can replace a visible common slot")

        if widget.shortcuts_open:
            widget.shortcuts_button.invoke()
            pump()
        widget.settings_button.invoke()
        pump()
        require(widget.settings_open and bool(widget.settings_lock_button.winfo_viewable()), "settings icon opens inline glass controls")
        require(set(widget.view_buttons) == set(WIDGET_VIEWS), "settings exposes five condition views without cluttering the task layer")
        widget.view_buttons["overdue"].invoke()
        pump()
        require(app.state["settings"]["widget_view"] == "overdue" and app.widget_view_task_count() == 0, "overdue condition filters widget tasks")
        widget.view_buttons["today"].invoke()
        pump()
        app.set_widget_theme("ocean")
        pump()
        require(app.state["settings"]["widget_theme"] == "ocean" and widget.colors["panel"] == WIDGET_THEMES["ocean"]["panel"], "theme selection applies immediately")
        app.set_widget_background_opacity(0)
        require(app.state["settings"]["widget_background_opacity"] == 0, "glass background supports fully transparent mode")
        app.set_widget_content_opacity(70)
        require(app.state["settings"]["widget_content_opacity"] == 70, "content opacity persists independently")
        app.set_widget_title_lines(3)
        pump()
        require(app.state["settings"]["widget_title_lines"] == 3 and task_id in widget.task_action_buttons, "multi-line task titles remain actionable")
        previous_lock = app.state["settings"]["widget_locked"]
        widget.settings_lock_button.invoke()
        pump(100)
        require(app.state["settings"]["widget_locked"] is not previous_lock, "inline lock setting works")
        app.set_widget_filter("widget_item_filter", "测试")
        pump()
        require(app.widget_view_task_count() == 1, "item condition filters widget tasks")
        app.set_widget_filter("widget_item_filter", "")
        pump()

        widget.task_open_targets[task_id].event_generate("<Button-1>")
        pump(120)
        require(bool(root.winfo_viewable()) and app.selected_task_id() == task_id, "widget task opens and selects the item list")
        require(app.active_dialogs.get("task") is None, "item list navigation does not open a modal dialog")

        app.main_quick_title_var.set("列表快速事项")
        app.main_quick_project_var.set("列表")
        app.set_main_quick_due(1)
        app.main_quick_priority_var.set("紧急")
        app.main_quick_save_button.invoke()
        pump(160)
        require(len(app.state["tasks"]) == 2 and not app.main_quick_title_var.get(), "inline item entry saves and clears without a dialog")
        inline_task = next(item for item in app.state["tasks"] if item["title"] == "列表快速事项")
        require(inline_task["priority"] == "紧急" and inline_task["project"] == "列表", "inline item entry preserves priority and item fields")
        app.task_sort_var.set(TASK_SORTS["priority"])
        app.change_task_sort()
        pump()
        require(app.task_tree.get_children()[0] == inline_task["id"], "priority sorting puts urgent items first")

        app.edit_task(task_id)
        pump(120)
        editor = app.active_dialogs.get("task")
        require(editor is not None and bool(editor.winfo_viewable()), "explicit edit opens the visible task editor")
        require(root.grab_current() is editor, "visible task editor owns modal grab")
        editor.title_var.set("UI 回归任务（已编辑）")  # type: ignore[attr-defined]
        editor.step_total_var.set(5)  # type: ignore[attr-defined]
        editor.step_current_var.set(2)  # type: ignore[attr-defined]
        editor.save_button.invoke()  # type: ignore[attr-defined]
        pump(360)
        require(app.task_by_id(task_id)["title"] == "UI 回归任务（已编辑）", "task editor save updates task")  # type: ignore[index]
        require(app.task_by_id(task_id)["progress"] == 40 and task_id in widget.task_step_controls, "step total renders a 2/5 progress control")  # type: ignore[index]
        require_grab_visible("no hidden modal grab after task save")

        widget.task_step_controls[task_id][1].invoke()
        pump(140)
        require(app.task_by_id(task_id)["step_current"] == 3 and app.task_by_id(task_id)["progress"] == 60, "step arrow advances count and percentage together")  # type: ignore[index]
        widget.task_step_controls[task_id][1].event_generate("<MouseWheel>", delta=120)
        pump(140)
        require(app.task_by_id(task_id)["step_current"] == 4 and app.task_by_id(task_id)["progress"] == 80, "mouse wheel rotates through task steps")  # type: ignore[index]

        widget.task_action_buttons[task_id].invoke()
        pump(140)
        require(is_completed(app.task_by_id(task_id) or {}), "complete button changes task state")
        require(any(item["action"] == "完成" for item in app.state["history"]), "completion is recorded in history")

        if not widget.settings_open:
            widget.settings_button.invoke()
            pump()
        widget.details_button.invoke()
        pump(120)
        require(bool(root.winfo_viewable()), "task center button opens management panel")
        require(root.winfo_width() <= 1020 and root.winfo_height() <= 760, "item list remains desktop friendly")
        require(len(app.history_tree.get_children()) >= 3, "history panel renders real events")

        widget.hide_widget()
        pump(60)
        app.hide_main()
        pump(100)
        require(bool(widget.winfo_viewable()), "closing details always restores widget")
        require(not app.callback_errors, "Tk callbacks completed without exceptions")

        production_widget: FloatingWidget | None = None
        original_test_mode = app.test_mode
        original_position = list(app.state["settings"]["widget_position"])
        original_background_opacity = app.state["settings"]["widget_background_opacity"]
        original_content_opacity = app.state["settings"]["widget_content_opacity"]
        try:
            app.test_mode = False
            app.state["settings"]["widget_position"] = [520, 80]
            app.state["settings"]["widget_background_opacity"] = 40
            app.state["settings"]["widget_content_opacity"] = 65
            production_widget = FloatingWidget(app)
            pump(220)
            require(
                production_widget.backdrop is not None and production_widget.backdrop.is_directly_behind_owner(),
                "production glass background stays directly behind interactive content",
            )
            add_x = production_widget.add_button.winfo_rootx() + production_widget.add_button.winfo_width() // 2
            add_y = production_widget.add_button.winfo_rooty() + production_widget.add_button.winfo_height() // 2
            require(production_widget._pointer_target(add_x, add_y, "<Button-1>") is production_widget.add_button, "transparent hit proxy resolves the production add button")
            assert production_widget.backdrop is not None
            production_widget.backdrop.canvas.event_generate(
                "<Button-1>",
                x=add_x - production_widget.backdrop.canvas.winfo_rootx(),
                y=add_y - production_widget.backdrop.canvas.winfo_rooty(),
            )
            pump(180)
            require(production_widget.quick_add_open and bool(production_widget.quick_entry.winfo_viewable()), "background proxy click visibly expands the quick form")
            require(
                production_widget.backdrop is not None and production_widget.backdrop.is_directly_behind_owner(),
                "resizing keeps the rounded background below all controls",
            )
        finally:
            if production_widget is not None:
                production_widget.destroy()
            app.test_mode = original_test_mode
            app.state["settings"]["widget_position"] = original_position
            app.state["settings"]["widget_background_opacity"] = original_background_opacity
            app.state["settings"]["widget_content_opacity"] = original_content_opacity

        report = {"ok": True, "checks": checks, "check_count": len(checks), "version": APP_VERSION}
        if report_path:
            report_path.parent.mkdir(parents=True, exist_ok=True)
            report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"UI SELFTEST OK: {len(checks)} checks")
        return 0
    except Exception as exc:
        report = {"ok": False, "checks": checks, "error": str(exc), "traceback": traceback.format_exc(), "version": APP_VERSION}
        if report_path:
            report_path.parent.mkdir(parents=True, exist_ok=True)
            report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"UI SELFTEST FAILED: {exc}", file=sys.stderr)
        return 1
    finally:
        if root is not None:
            try:
                root.destroy()
            except tk.TclError:
                pass
        path.unlink(missing_ok=True)


_SINGLE_INSTANCE_HANDLE: Any = None


def enable_windows_dpi_awareness() -> None:
    if os.name != "nt":
        return
    try:
        import ctypes
        ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
    except (AttributeError, OSError):
        try:
            import ctypes
            ctypes.windll.shcore.SetProcessDpiAwareness(2)
        except (AttributeError, OSError):
            pass


def acquire_single_instance() -> bool:
    global _SINGLE_INSTANCE_HANDLE
    if os.name != "nt":
        return True
    try:
        import ctypes
        kernel32 = ctypes.windll.kernel32
        kernel32.CreateMutexW.argtypes = (ctypes.c_void_p, ctypes.c_bool, ctypes.c_wchar_p)
        kernel32.CreateMutexW.restype = ctypes.c_void_p
        kernel32.CloseHandle.argtypes = (ctypes.c_void_p,)
        kernel32.CloseHandle.restype = ctypes.c_bool
        handle = kernel32.CreateMutexW(None, False, "Local\\DeskTodoWidget.Portable.V2")
        if handle and kernel32.GetLastError() == 183:
            kernel32.CloseHandle(handle)
            ctypes.windll.user32.MessageBoxW(None, "Desk Todo已经在运行。", APP_NAME, 0x40)
            return False
        _SINGLE_INSTANCE_HANDLE = handle
    except (AttributeError, OSError):
        return True
    return True


def main() -> int:
    global FONT
    parser = argparse.ArgumentParser(description=APP_NAME)
    parser.add_argument("--self-test", metavar="PATH", help="Run a non-GUI persistence self-test at PATH.")
    parser.add_argument("--ui-self-test", metavar="PATH", help="Run isolated Tk button/window regression checks at PATH.")
    parser.add_argument("--test-report", metavar="PATH", help="Write the UI self-test JSON report to PATH.")
    parser.add_argument("--data-path", metavar="PATH", help="Override the local data path (primarily for isolated testing).")
    parser.add_argument("--visual-test", action="store_true", help="Show a decorated widget for Windows UI automation.")
    arguments = parser.parse_args()
    if arguments.self_test:
        return run_self_test(Path(arguments.self_test))
    enable_windows_dpi_awareness()
    if arguments.ui_self_test:
        return run_ui_self_test(Path(arguments.ui_self_test), Path(arguments.test_report) if arguments.test_report else None)
    if not arguments.visual_test and not acquire_single_instance():
        return 0
    root = tk.Tk()
    FONT = select_chinese_font(root)
    data_path = Path(arguments.data_path) if arguments.data_path else default_data_path()
    DeskTodoApp(root, JsonStore(data_path), test_mode=arguments.visual_test)
    root.mainloop()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
