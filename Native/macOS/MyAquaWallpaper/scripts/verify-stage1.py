"""在目前登入的 macOS 圖形工作階段驗證原生平台層，不要求 AX 權限。"""

import json
import signal
import subprocess
import tempfile
import time
from pathlib import Path


def verify():
    package = Path(__file__).resolve().parents[1]
    app = package / "dist/MyAquaWallpaper.app"
    executable = app / "Contents/MacOS/MyAquaWallpaper"
    subprocess.run(["codesign", "--verify", "--strict", str(app)], check=True)
    with tempfile.TemporaryDirectory(prefix="myaqua-stage1-") as directory:
        command = [str(executable), "--state-directory", directory]

        def self_test():
            result = subprocess.run(command + ["--self-test", "--screens", "all"],
                                    capture_output=True, text=True, timeout=15, check=True)
            payload = json.loads(result.stdout)
            assert payload["passed"] and not payload["clickDiagnosticEnabled"], payload
            assert payload["windows"] == len(payload["screens"]), payload
            print(json.dumps(payload, ensure_ascii=False))

        process = None
        try:
            self_test()
            for ending in (signal.SIGTERM, signal.SIGKILL):
                process = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
                time.sleep(2)
                assert process.poll() is None, "第一個程序意外退出"
                duplicate = subprocess.run(command + ["--self-test"], capture_output=True,
                                           text=True, timeout=15, check=True)
                assert "已在執行" in duplicate.stdout, duplicate.stdout
                process.send_signal(ending)
                return_code = process.wait(timeout=5)
                assert return_code == (0 if ending == signal.SIGTERM else -signal.SIGKILL), return_code
                self_test()
                print(f"重複啟動、{ending.name}、重啟：PASS")
        finally:
            if process is not None and process.poll() is None:
                process.kill()
                process.wait(timeout=5)


if __name__ == "__main__":
    verify()
