"""權杖驗證：開發期比對設定檔的權杖清單；正式版改為平台帳號（例如 Steam 工作階段票證），實作同一個介面。"""
from __future__ import annotations

import hashlib
from typing import Protocol


class Authenticator(Protocol):
    def player_for(self, token: str) -> str | None:
        """有效時回傳玩家識別碼（不可逆的雜湊），無效時回傳 None。"""


class DevTokenAuthenticator:
    def __init__(self, tokens: list[str]):
        self._tokens = set(tokens)

    def player_for(self, token: str) -> str | None:
        if token not in self._tokens:
            return None
        return "dev-" + hashlib.sha256(token.encode()).hexdigest()[:12]
