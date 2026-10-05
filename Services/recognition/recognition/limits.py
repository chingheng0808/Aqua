"""次數與預算上限：每位玩家每日次數、全域每日預算。計數器在記憶體中（重啟歸零），可替換成 Redis。"""
from __future__ import annotations

import threading
from datetime import datetime, timezone


class Limits:
    def __init__(self, daily_limit: int, daily_budget_usd: float, clock=None):
        self.daily_limit = daily_limit
        self.daily_budget_usd = daily_budget_usd
        self._clock = clock or (lambda: datetime.now(timezone.utc))
        self._lock = threading.Lock()
        self._day = None
        self._counts: dict[str, int] = {}
        self._spent = 0.0

    def _roll(self) -> None:
        day = self._clock().date()
        if day != self._day:
            self._day = day
            self._counts.clear()
            self._spent = 0.0

    def try_acquire(self, player: str, cost_usd: float) -> str | None:
        """可以處理時記一次並回傳 None；超過上限時回傳原因。"""
        with self._lock:
            self._roll()
            if self._counts.get(player, 0) >= self.daily_limit:
                return f"今天已使用 {self.daily_limit} 次，明天（UTC）重置"
            if self._spent + cost_usd > self.daily_budget_usd:
                return "服務今天的預算已用完，明天（UTC）重置"
            self._counts[player] = self._counts.get(player, 0) + 1
            self._spent += cost_usd
            return None

    def refund(self, player: str, cost_usd: float) -> None:
        """模型沒有被呼叫（輸入錯誤）時退回這次的額度。"""
        with self._lock:
            if self._counts.get(player, 0) > 0:
                self._counts[player] -= 1
            self._spent = max(0.0, self._spent - cost_usd)

    def record_cost(self, actual_minus_estimate: float) -> None:
        with self._lock:
            self._spent = max(0.0, self._spent + actual_minus_estimate)
