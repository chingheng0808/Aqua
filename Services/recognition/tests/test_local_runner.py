"""本機金鑰設定不能執行 shell，也不能在錯誤中洩漏內容。"""
import importlib.util
from pathlib import Path

import pytest

spec = importlib.util.spec_from_file_location("local_runner", Path(__file__).parents[1] / "run-local.py")
runner = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runner)


def test_external_env_reads_allowed_values_without_overwriting_environment(tmp_path, monkeypatch):
    monkeypatch.delenv("GEMINI_API_KEY", raising=False)
    monkeypatch.setenv("AQ_GEMINI_MODEL_ID", "selected-model")
    monkeypatch.delenv("UNRELATED_TEST_VARIABLE", raising=False)
    path = tmp_path / "credentials.env"
    path.write_text('export GEMINI_API_KEY="test-key#literal" # comment\nAQ_GEMINI_MODEL_ID=file-model\nUNRELATED_TEST_VARIABLE=ignored\n')
    runner.load_credentials(path)
    import os

    assert os.environ["GEMINI_API_KEY"] == "test-key#literal"
    assert os.environ["AQ_GEMINI_MODEL_ID"] == "selected-model"
    assert "UNRELATED_TEST_VARIABLE" not in os.environ


def test_env_values_are_not_executed(tmp_path, monkeypatch):
    monkeypatch.delenv("GEMINI_API_KEY", raising=False)
    marker = tmp_path / "must-not-exist"
    path = tmp_path / "credentials.env"
    path.write_text(f'GEMINI_API_KEY="$(touch {marker})"\n')
    runner.load_credentials(path)
    assert not marker.exists()


def test_malformed_credentials_do_not_leak_in_errors(tmp_path):
    path = tmp_path / "credentials.env"
    path.write_text('GEMINI_API_KEY="secret-test-value\n')
    with pytest.raises(SystemExit) as error:
        runner.load_credentials(path)
    assert "secret-test-value" not in str(error.value)


def test_api_key_is_checked_before_service_starts():
    calls = []

    class Models:
        def generate_content(self, *, model, contents):
            calls.append((model, contents))

    class Client:
        models = Models()

        def close(self):
            calls.append("closed")

    runner.validate_api_key("secret", "gemini-test", lambda **kwargs: Client())
    assert calls == [("gemini-test", "Reply with OK."), "closed"]


def test_api_key_validation_reports_actionable_error_without_secret():
    class InvalidKey(Exception):
        code, status, message = 400, "INVALID_ARGUMENT", "API key not valid: secret-value"

    class Models:
        def generate_content(self, **kwargs):
            raise InvalidKey()

    class Client:
        models = Models()

        def close(self):
            pass

    with pytest.raises(SystemExit) as error:
        runner.validate_api_key("secret-value", "gemini-test", lambda **kwargs: Client())
    assert "金鑰無效" in str(error.value) and "secret-value" not in str(error.value)
