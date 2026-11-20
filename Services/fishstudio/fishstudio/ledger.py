"""持久化費用帳本：每次付費呼叫前預留最壞估計，回應後以實際用量結算。

- 帳本是 append-only JSONL（dataDir/ledger.jsonl），每筆寫入後 fsync；服務重啟後重播。
- 重啟時仍未結算的預留視為已花費（呼叫可能已送出），寧可高估也不超支。
- 每隻魚的上限（costCapTwd，以 budget key 計，同一資料夾的所有工作共用）與全服務每日上限（dailyBudgetTwd，以 Asia/Taipei 日期計）同時檢查。
"""
from __future__ import annotations

import json
import os
import threading
import uuid
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from zoneinfo import ZoneInfo

TAIPEI = ZoneInfo("Asia/Taipei")


class OverBudget(Exception):
    def __init__(self, message: str, *, scope: str):
        super().__init__(message)
        self.scope = scope  # "job" 或 "daily"


@dataclass
class Entry:
    id: str
    job: str
    step: str
    model: str
    day: str
    reserved: float
    actual: float | None = None
    released: bool = False

    @property
    def charged(self) -> float:
        if self.released:
            return 0.0
        return self.actual if self.actual is not None else self.reserved


class Ledger:
    def __init__(self, path: Path, job_cap_usd: float, daily_cap_usd: float, clock=None):
        self.path = Path(path)
        self.job_cap_usd = job_cap_usd
        self.daily_cap_usd = daily_cap_usd
        self._clock = clock or (lambda: datetime.now(TAIPEI))
        self._lock = threading.Lock()
        self._entries: dict[str, Entry] = {}
        self.path.parent.mkdir(parents=True, exist_ok=True)
        if self.path.exists():
            self._replay()

    def _replay(self) -> None:
        lines = self.path.read_text(encoding="utf-8").splitlines()
        for number, line in enumerate(lines, 1):
            if not line.strip():
                continue
            try:
                record = json.loads(line)
            except json.JSONDecodeError:
                # 最後一行可能因斷電寫一半；其他行損壞代表帳本不可信，直接停止。
                if number == len(lines):
                    continue
                raise RuntimeError(f"費用帳本第 {number} 行損壞，請檢查 {self.path}") from None
            kind = record["type"]
            if kind == "reserve":
                self._entries[record["id"]] = Entry(record["id"], record["job"], record["step"], record["model"], record["day"], record["usd"])
            elif kind == "settle" and record["id"] in self._entries:
                self._entries[record["id"]].actual = record["usd"]
            elif kind == "release" and record["id"] in self._entries:
                self._entries[record["id"]].released = True

    def _append(self, record: dict) -> None:
        record["at"] = self._clock().isoformat()
        with self.path.open("a", encoding="utf-8") as handle:
            handle.write(json.dumps(record, ensure_ascii=False) + "\n")
            handle.flush()
            os.fsync(handle.fileno())

    def job_spent(self, job: str) -> float:
        with self._lock:
            return sum(e.charged for e in self._entries.values() if e.job == job)

    def day_spent(self, day: str | None = None) -> float:
        day = day or self._clock().date().isoformat()
        with self._lock:
            return sum(e.charged for e in self._entries.values() if e.day == day)

    def job_entries(self, job: str) -> list[Entry]:
        with self._lock:
            return [e for e in self._entries.values() if e.job == job]

    def reserve(self, job: str, step: str, model: str, worst_usd: float) -> str:
        if worst_usd < 0:
            raise ValueError("預留金額不可為負")
        with self._lock:
            day = self._clock().date().isoformat()
            job_spent = sum(e.charged for e in self._entries.values() if e.job == job)
            day_spent = sum(e.charged for e in self._entries.values() if e.day == day)
            if job_spent + worst_usd > self.job_cap_usd + 1e-12:
                raise OverBudget(f"本隻魚已用 US${job_spent:.4f}，下一步最多 US${worst_usd:.4f}，會超過上限 US${self.job_cap_usd:.4f}", scope="job")
            if day_spent + worst_usd > self.daily_cap_usd + 1e-12:
                raise OverBudget(f"今日已用 US${day_spent:.4f}，會超過每日上限 US${self.daily_cap_usd:.4f}", scope="daily")
            entry_id = uuid.uuid4().hex
            self._append(dict(type="reserve", id=entry_id, job=job, step=step, model=model, day=day, usd=worst_usd))
            self._entries[entry_id] = Entry(entry_id, job, step, model, day, worst_usd)
            return entry_id

    def settle(self, entry_id: str, actual_usd: float) -> None:
        """以實際用量結算。實際高於預留時照實記錄（並在 manifest 標示），不隱藏。"""
        with self._lock:
            entry = self._entries[entry_id]
            self._append(dict(type="settle", id=entry_id, usd=actual_usd))
            entry.actual = actual_usd

    def release(self, entry_id: str) -> None:
        """呼叫確定沒有送出（例如連線前就失敗）時才釋放；送出後失敗仍須 settle。"""
        with self._lock:
            self._append(dict(type="release", id=entry_id))
            self._entries[entry_id].released = True
