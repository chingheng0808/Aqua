"""驗證音訊播放權、靜音與連線釋放；使用離線引擎，不向揚聲器播放。"""
import importlib.util
import json
import shutil
import socket
import subprocess
import tempfile
import time
import uuid
from pathlib import Path


def main():
    package = Path(__file__).resolve().parents[1]
    spec = importlib.util.spec_from_file_location("ipc_test", package / "scripts/verify-ipc.py")
    ipc = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(ipc)
    with tempfile.TemporaryDirectory(prefix="myaqua-audio-", dir="/private/tmp") as folder:
        root = Path(folder)
        identifier = str(uuid.uuid4())
        shutil.copytree(package / "dist/Scene", root / "Snapshots" / identifier)
        process = subprocess.Popen([str(package / "dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper"),
                                    "--state-directory", folder, "--audio-offline-validation", "--exit-after", "5"],
                                   stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            for _ in range(100):
                if (root / "control.sock").exists():
                    break
                assert process.poll() is None
                time.sleep(.02)
            message = {"version": 1, "type": "state", "session": str(uuid.uuid4()), "revision": 0,
                       # 此測試只檢查播放權；避免目前前景視窗／遮擋改變測試前提。
                       "snapshot": identifier, "settings": {"enabled": True, "volume": .1,
                       "pauseOccluded": False, "pauseFullscreen": False}, "mainActive": False}
            with socket.socket(socket.AF_UNIX) as connection:
                connection.settimeout(5)
                connection.connect(str(root / "control.sock"))

                def check(running):
                    message["revision"] += 1
                    ack = ipc.send(connection, message)
                    assert ack["type"] == "ack", ack
                    assert ack["audio"] == {"running": running, "decodeCount": 2, "players": 2}, ack

                check(True)
                message["mainActive"] = True
                check(False)
                message["mainActive"] = False
                check(True)
                message["settings"]["muted"] = True
                check(False)
                message["settings"]["muted"] = False
                check(True)
                message["settings"]["volume"] = 0
                check(False)
                message["settings"]["volume"] = .1
                message["mainActive"] = True
                check(False)
            # 未傳 mainActive=false：只靠連線 EOF 收回播放權。
            stdout, stderr = process.communicate(timeout=10)
            assert process.returncode == 0 and not stderr, (stdout, stderr)
            assert json.loads(stdout)[0]["audio"] == {"running": True, "decodeCount": 2, "players": 2}, stdout
            print("播放權交接、靜音、零音量、反覆恢復、EOF 收回、固定解碼／播放器數：PASS（離線、無揚聲器播放）")
        finally:
            if process.poll() is None:
                process.kill()
                process.wait(timeout=5)


if __name__ == "__main__":
    main()
