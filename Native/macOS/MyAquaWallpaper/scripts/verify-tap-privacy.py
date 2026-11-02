"""隔離且強制手動暫停的隱私／設定整合驗證，不註冊 hook、不提示或授予 AX、不播放聲音。"""
import json
import shutil
import signal
import socket
import subprocess
import tempfile
import time
import uuid
import sys
from pathlib import Path

import importlib.util

sys.dont_write_bytecode = True

module_spec = importlib.util.spec_from_file_location("verify_ipc", Path(__file__).with_name("verify-ipc.py"))
ipc = importlib.util.module_from_spec(module_spec)
module_spec.loader.exec_module(ipc)


def main():
    package = Path(__file__).resolve().parents[1]
    executable = package / "dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper"
    with tempfile.TemporaryDirectory(prefix="myaqua-tap-privacy-", dir="/private/tmp") as directory:
        root = Path(directory)
        identifier = str(uuid.uuid4())
        shutil.copytree(package / "dist/Scene", root / "Snapshots" / identifier)
        state = root / "helper-state.json"
        state.write_text(json.dumps({"settings": {"enabled": True, "muted": True, "tapEnabled": True,
            "tapConsentVersion": 2}, "snapshot": identifier, "manuallyPaused": True}))
        process = subprocess.Popen([str(executable), "--state-directory", directory, "--wait-for-state", "--exit-after", "3"],
                                   stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)

        def connect():
            for _ in range(100):
                connection = socket.socket(socket.AF_UNIX)
                connection.settimeout(3)
                try:
                    connection.connect(str(root / "control.sock"))
                    return connection
                except (FileNotFoundError, ConnectionRefusedError):
                    connection.close()
                    assert process.poll() is None
                    time.sleep(.02)
            raise TimeoutError("helper socket")

        try:
            message = {"version": 1, "type": "state", "session": str(uuid.uuid4()), "revision": 1,
                       "snapshot": identifier, "settings": {"enabled": True, "muted": True,
                       "tapEnabled": True, "tapConsentVersion": 1}}
            with connect() as connection:
                try:
                    ipc.send(connection, message)
                    raise AssertionError("舊版同意不可啟用新增的拖曳觀察")
                except (EOFError, ConnectionResetError):
                    pass
            time.sleep(.05)
            message["settings"]["tapConsentVersion"] = 2
            with connect() as connection:
                ack = ipc.send(connection, message)
                assert ack["type"] == "ack" and ack["settings"]["tapEnabled"], ack
                assert ack["tapStatus"] in ("paused", "permissionRequired"), ack
                saved = json.loads(state.read_text())
                assert saved["manuallyPaused"] and not saved.get("lastTapPermissionRequest"), saved
                assert ipc.send(connection, message)["type"] == "ack"  # 相同訊息重送不要求權限。
                message["revision"] = 2
                message["settings"]["tapEnabled"] = False
                ack = ipc.send(connection, message)
                assert ack["type"] == "ack" and ack["tapStatus"] == "off", ack
            stdout, stderr = process.communicate(timeout=10)
            assert process.returncode == 0 and not stderr, (stdout, stderr)
            rows = json.loads(stdout)
            assert rows and all(row["frames"] == 0 and not row["clickMonitoring"] and
                                not row["tapAudio"]["running"] for row in rows), rows
            assert not json.loads(state.read_text())["settings"]["tapEnabled"]
            print("舊同意拒絕、新同意往返、無隱式權限要求、重送、立即停用、暫停無hook／音訊：PASS")
            before = state.read_bytes()
            began = time.monotonic()
            process = subprocess.Popen([str(executable), "--state-directory", directory, "--wait-for-state"],
                                       stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
            stdout, stderr = process.communicate(timeout=15)
            assert process.returncode == 0 and not stderr and time.monotonic() - began >= 9, (stdout, stderr)
            assert not (root / "control.sock").exists() and state.read_bytes() == before
            print("等待首次設定逾時安全退出、無設定改寫／socket殘留：PASS")
        finally:
            if process.poll() is None:
                process.send_signal(signal.SIGTERM)
                process.wait(timeout=5)


if __name__ == "__main__":
    main()
