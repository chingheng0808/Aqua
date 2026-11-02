"""實際 AppKit／Metal／Unix socket 整合驗證；使用獨立暫存設定與場景。"""
import json
import shutil
import signal
import socket
import struct
import subprocess
import tempfile
import time
import uuid
from pathlib import Path


def read_exact(connection, size):
    output = b""
    while len(output) < size:
        chunk = connection.recv(size - len(output))
        if not chunk:
            raise EOFError("IPC 斷線")
        output += chunk
    return output


def send(connection, message, fragmented=False):
    payload = json.dumps(message).encode()
    header = struct.pack(">I", len(payload))
    if fragmented:
        connection.sendall(header[:2])
        connection.sendall(header[2:] + payload[:3])
        connection.sendall(payload[3:])
    else:
        connection.sendall(header + payload)
    size, = struct.unpack(">I", read_exact(connection, 4))
    assert 0 < size <= 65536
    return json.loads(read_exact(connection, size))


def main():
    package = Path(__file__).resolve().parents[1]
    executable = package / "dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper"
    with tempfile.TemporaryDirectory(prefix="myaqua-ipc-", dir="/private/tmp") as directory:
        root = Path(directory)
        identifier = str(uuid.uuid4())
        scene = root / "Snapshots" / identifier
        shutil.copytree(package / "dist/Scene", scene)
        command = [str(executable), "--state-directory", directory]
        process = None

        def launch(*arguments):
            instance = subprocess.Popen(command + list(arguments), stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
            for _ in range(100):
                if (root / "control.sock").exists():
                    return instance
                assert instance.poll() is None, instance.communicate()
                time.sleep(.05)
            instance.kill()
            raise TimeoutError("socket 未建立")

        def connect():
            connection = socket.socket(socket.AF_UNIX)
            connection.settimeout(5)
            connection.connect(str(root / "control.sock"))
            return connection

        try:
            process = launch()
            assert (root / "control.sock").stat().st_mode & 0o777 == 0o600
            session = str(uuid.uuid4())
            message = {"version": 1, "type": "state", "session": session, "revision": 1,
                       "settings": {"enabled": True, "fps": 30, "quality": "medium", "muted": True}, "snapshot": identifier}
            with connect() as connection:
                response = send(connection, message, fragmented=True)
                assert response["type"] == "ack" and response["displays"]
                stored = json.loads((root / "helper-state.json").read_text())
                assert stored["settings"]["enabled"] and stored["snapshot"] == identifier
                message["revision"] = 2
                message["settings"]["fps"] = 24
                assert send(connection, message)["type"] == "ack"
                message["revision"] = 3
                message["snapshot"] = "../escape"
                try:
                    send(connection, message)
                    raise AssertionError("越界訊息應被拒絕")
                except (EOFError, ConnectionResetError):
                    pass
            time.sleep(.1)
            with connect() as connection:
                message["snapshot"] = identifier
                assert send(connection, message)["type"] == "ack"
                message["revision"] = 2
                try:
                    send(connection, message)
                    raise AssertionError("過期 revision 應被拒絕")
                except (EOFError, ConnectionResetError):
                    pass
            # client 關閉後 renderer 仍在執行；正常退出清除 socket，重開從 persisted state 還原。
            process.send_signal(signal.SIGTERM)
            assert process.wait(timeout=5) == 0
            assert not (root / "control.sock").exists()
            process = launch("--exit-after", "2")
            stdout, stderr = process.communicate(timeout=10)
            assert process.returncode == 0 and not stderr, (stdout, stderr)
            metrics = json.loads(stdout)
            assert metrics[0]["frames"] > 10 and metrics[0]["fpsLimit"] == 24 and metrics[0]["failedFrames"] == 0, metrics
            print("分段訊息、螢幕 ACK、場景／設定同步、路徑／revision 拒絕、client 關閉後常駐、退出清理、重啟還原：PASS")
            print(json.dumps(metrics))
        finally:
            if process is not None and process.poll() is None:
                process.kill()
                process.wait(timeout=5)


if __name__ == "__main__":
    main()
