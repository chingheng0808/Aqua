"""隔離 app 副本驗證內嵌資源、缺檔安全降級及音訊恢復；不輸出到揚聲器。"""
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
    with tempfile.TemporaryDirectory(prefix="myaqua-bundle-", dir="/private/tmp") as folder:
        root = Path(folder)
        app = root / "MyAquaWallpaper.app"
        shutil.copytree(package / "dist/MyAquaWallpaper.app", app)
        executable = app / "Contents/MacOS/MyAquaWallpaper"
        resources = app / "Contents/Resources/MyAquaWallpaper_WallpaperHost.bundle"
        scene = package / "dist/Scene"

        def preview():
            return subprocess.run([str(executable), "--scene", str(scene), "--render-preview",
                                   str(root / "preview.png"), "--preview-time", "5"],
                                  capture_output=True, text=True, timeout=25)

        assert preview().returncode == 0, "搬移後的 app 無法渲染"
        shader = resources / "Shaders/Aquarium.metal"
        shader_fixture = shader.with_suffix(".fixture")
        shader.rename(shader_fixture)
        missing_shader = preview()
        assert missing_shader.returncode != 0 and "shader 資源遺失" in missing_shader.stderr, missing_shader
        assert "Fatal error" not in missing_shader.stderr, missing_shader.stderr
        shader_fixture.rename(shader)
        assert preview().returncode == 0, "還原 shader 後無法渲染"

        wav = resources / "Audio/WaterFlow.wav"
        wav_fixture = wav.with_suffix(".fixture")
        wav.rename(wav_fixture)
        # 保留路徑但損壞內容，避免 Bundle 的資源目錄快取影響同程序恢復測試。
        wav.write_bytes(b"invalid audio fixture")
        state = root / "state"
        state.mkdir()
        identifier = str(uuid.uuid4())
        shutil.copytree(scene, state / "Snapshots" / identifier)
        error_path = root / "stderr.txt"
        with error_path.open("w") as errors:
            process = subprocess.Popen([str(executable), "--state-directory", str(state),
                                        "--audio-offline-validation", "--exit-after", "12"],
                                       stdout=subprocess.PIPE, stderr=errors, text=True)
            try:
                for _ in range(150):
                    if (state / "control.sock").exists():
                        break
                    assert process.poll() is None
                    time.sleep(.02)
                message = {"version": 1, "type": "state", "session": str(uuid.uuid4()), "revision": 0,
                           "snapshot": identifier, "mainActive": False,
                           "settings": {"enabled": True, "volume": .1, "quality": "low",
                                        "pauseOccluded": False, "pauseFullscreen": False}}
                with socket.socket(socket.AF_UNIX) as connection:
                    connection.settimeout(5)
                    connection.connect(str(state / "control.sock"))

                    def send():
                        message["revision"] += 1
                        ack = ipc.send(connection, message)
                        assert ack["type"] == "ack", ack
                        return ack

                    assert send()["audio"]["running"] is False
                    time.sleep(3.2)
                    # 同設定的新場景版本不能解除失敗鎖存；1Hz 評估亦不得反覆重試。
                    assert send()["audio"]["running"] is False
                    assert error_path.read_text().count("環境音無法啟動") == 1, error_path.read_text()
                    wav_fixture.replace(wav)
                    message["settings"]["muted"] = True
                    assert send()["audio"]["running"] is False
                    message["settings"]["muted"] = False
                    restored = send()
                    assert restored["audio"] == {"running": True, "decodeCount": 2, "players": 2}, restored
                output, _ = process.communicate(timeout=15)
                assert process.returncode == 0, output
                assert error_path.read_text().count("環境音無法啟動") == 1, error_path.read_text()
                metrics = json.loads(output)
                assert metrics and all(row["frames"] > 0 and row["failedFrames"] == 0 for row in metrics), metrics
                assert all(not row["clickMonitoring"] for row in metrics), metrics
            finally:
                if process.poll() is None:
                    process.kill()
                    process.wait(timeout=5)
        print("PASS：搬移 app、內嵌 shader 缺檔安全失敗／恢復、損壞音檔僅失敗一次、靜音後恢復、無 hook（離線音訊）")


if __name__ == "__main__":
    main()
