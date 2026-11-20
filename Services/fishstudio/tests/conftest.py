from __future__ import annotations

import json
from pathlib import Path

import pytest

from fishstudio.config import SERVICE_ROOT, Settings

TOKEN = "test-token"


@pytest.fixture
def settings(tmp_path: Path) -> Settings:
    data = json.loads((SERVICE_ROOT / "config/service.json").read_text(encoding="utf-8"))
    data.update(dataDir=str(tmp_path / "data"), myFishRoot=str(tmp_path / "myFish"), tokenFile=str(tmp_path / "token.txt"),
                devTokens=[TOKEN])
    (tmp_path / "myFish").mkdir()
    return Settings.model_validate(data)
