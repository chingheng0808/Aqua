from __future__ import annotations

from datetime import datetime

import pytest

from fishstudio.ledger import TAIPEI, Ledger, OverBudget


def clock_at(day: int):
    return lambda: datetime(2026, 11, day, 12, tzinfo=TAIPEI)


def test_job_cap_blocks_before_overspending(tmp_path):
    ledger = Ledger(tmp_path / "l.jsonl", job_cap_usd=0.09, daily_cap_usd=1)
    first = ledger.reserve("a", "ref", "img", 0.04)
    ledger.settle(first, 0.0336)
    second = ledger.reserve("a", "nofins", "img", 0.04)
    ledger.settle(second, 0.0336)
    with pytest.raises(OverBudget) as info:
        ledger.reserve("a", "qa", "txt", 0.03)
    assert info.value.scope == "job"
    assert ledger.reserve("b", "ref", "img", 0.04)  # 其他魚不受影響


def test_daily_cap_uses_taipei_date(tmp_path):
    ledger = Ledger(tmp_path / "l.jsonl", job_cap_usd=1, daily_cap_usd=0.05, clock=clock_at(20))
    ledger.settle(ledger.reserve("a", "s", "m", 0.04), 0.04)
    with pytest.raises(OverBudget) as info:
        ledger.reserve("b", "s", "m", 0.02)
    assert info.value.scope == "daily"
    tomorrow = Ledger(tmp_path / "l.jsonl", job_cap_usd=1, daily_cap_usd=0.05, clock=clock_at(21))
    assert tomorrow.reserve("b", "s", "m", 0.02)


def test_restart_counts_unsettled_reservations_as_spent(tmp_path):
    path = tmp_path / "l.jsonl"
    ledger = Ledger(path, job_cap_usd=0.05, daily_cap_usd=1)
    ledger.reserve("a", "ref", "img", 0.04)  # 呼叫送出後服務當掉，沒有結算
    released = ledger.reserve("b", "ref", "img", 0.04)
    ledger.release(released)
    again = Ledger(path, job_cap_usd=0.05, daily_cap_usd=1)
    assert again.job_spent("a") == pytest.approx(0.04)
    assert again.job_spent("b") == 0
    with pytest.raises(OverBudget):
        again.reserve("a", "nofins", "img", 0.02)


def test_truncated_last_line_is_ignored_but_corruption_is_not(tmp_path):
    path = tmp_path / "l.jsonl"
    ledger = Ledger(path, job_cap_usd=1, daily_cap_usd=1)
    ledger.settle(ledger.reserve("a", "s", "m", 0.01), 0.01)
    with path.open("a") as handle:
        handle.write('{"type": "reser')
    assert Ledger(path, 1, 1).job_spent("a") == pytest.approx(0.01)
    path.write_text('garbage\n' + path.read_text())
    with pytest.raises(RuntimeError, match="損壞"):
        Ledger(path, 1, 1)


def test_actual_above_reservation_is_recorded_honestly(tmp_path):
    ledger = Ledger(tmp_path / "l.jsonl", job_cap_usd=1, daily_cap_usd=1)
    ledger.settle(ledger.reserve("a", "s", "m", 0.01), 0.02)
    assert ledger.job_spent("a") == pytest.approx(0.02)
