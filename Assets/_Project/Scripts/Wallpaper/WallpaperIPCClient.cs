using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Aquarium.Wallpaper
{
    /// <summary>事件驅動、有界 latest-state 合併；只有斷線／socket 建立事件才重試，沒有存檔輪詢。</summary>
    public sealed class WallpaperIPCClient : IDisposable
    {
        private readonly object gate = new object();
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private readonly Thread worker;
        private readonly string path;
        private readonly Action<WallpaperEnvelope, string> result;
        private readonly Action<bool> availability;
        private readonly FileSystemWatcher watcher;
        private string latest;
        private bool pending, stopping;
        private Socket current;
        private System.Diagnostics.Process helper;

        public WallpaperIPCClient(string directory, Action<WallpaperEnvelope, string> result, Action<bool> availability = null)
        {
            path = Path.Combine(directory, "control.sock");
            this.result = result;
            this.availability = availability;
            watcher = new FileSystemWatcher(directory, "control.sock") { NotifyFilter = NotifyFilters.FileName };
            watcher.Created += (_, __) => { availability?.Invoke(true); RetryLatest(); };
            watcher.Deleted += (_, __) => HelperExited(null);
            watcher.EnableRaisingEvents = true;
            worker = new Thread(Run) { IsBackground = true, Name = "MyAqua Wallpaper IPC" };
            worker.Start();
        }

        private void WatchHelper(int pid)
        {
            if (pid <= 0) return;
            lock (gate)
            {
                if (stopping || helper?.Id == pid) return;
                helper?.Dispose();
                helper = null;
                try
                {
                    var process = System.Diagnostics.Process.GetProcessById(pid);
                    helper = process;
                    process.Exited += (_, __) => HelperExited(process);
                    process.EnableRaisingEvents = true;
                }
                catch (Exception) { helper?.Dispose(); helper = null; }
            }
        }

        private void HelperExited(System.Diagnostics.Process expected)
        {
            lock (gate)
            {
                if (stopping || (expected != null && helper != expected)) return;
                current?.Dispose(); current = null;
                helper?.Dispose(); helper = null;
            }
            availability?.Invoke(false);
        }

        public void Publish(string json)
        {
            if (Encoding.UTF8.GetByteCount(json) > 65536) throw new ArgumentException("IPC 訊息過大");
            lock (gate)
            {
                if (stopping) return;
                latest = json;
                pending = true;
                changed.Set();
            }
        }

        private void RetryLatest()
        {
            lock (gate)
            {
                if (stopping || latest == null) return;
                pending = true;
                changed.Set();
            }
        }

        private void Run()
        {
            try
            {
                while (true)
                {
                    changed.WaitOne();
                    lock (gate) if (stopping) return;
                    string message;
                    lock (gate) { if (!pending) continue; message = latest; pending = false; }
                    for (var attempt = 0; attempt < 6; attempt++)
                    {
                        lock (gate)
                        {
                            if (stopping) return;
                            if (pending) { message = latest; pending = false; }
                        }
                        try
                        {
                            Socket socket;
                            lock (gate)
                            {
                                if (stopping) return;
                                if (current == null) current = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) {
                                    SendTimeout = 2000, ReceiveTimeout = 2000
                                };
                                socket = current;
                            }
                            if (!socket.Connected) socket.Connect(new UnixDomainSocketEndPoint(path));
                            {
                                var payload = Encoding.UTF8.GetBytes(message);
                                var frame = new byte[payload.Length + 4];
                                frame[0] = (byte)(payload.Length >> 24); frame[1] = (byte)(payload.Length >> 16);
                                frame[2] = (byte)(payload.Length >> 8); frame[3] = (byte)payload.Length;
                                Buffer.BlockCopy(payload, 0, frame, 4, payload.Length);
                                for (var offset = 0; offset < frame.Length;)
                                {
                                    var count = socket.Send(frame, offset, frame.Length - offset, SocketFlags.None);
                                    if (count <= 0) throw new IOException("IPC 寫入中斷");
                                    offset += count;
                                }
                                var header = ReadExactly(socket, 4);
                                var size = ((uint)header[0] << 24) | ((uint)header[1] << 16) | ((uint)header[2] << 8) | header[3];
                                if (size == 0 || size > 65536) throw new IOException("IPC 回覆長度錯誤");
                                var ack = JsonUtility.FromJson<WallpaperEnvelope>(Encoding.UTF8.GetString(ReadExactly(socket, (int)size)));
                                var sent = JsonUtility.FromJson<WallpaperEnvelope>(message);
                                if (ack == null || ack.version != 1 || ack.session != sent.session || ack.revision != sent.revision ||
                                    (ack.type != "ack" && ack.type != "error")) throw new IOException("IPC 回覆版本或序號錯誤");
                                WatchHelper(ack.helperPID);
                                result(ack, ack.type == "ack" ? null : ack.error ?? "背景拒絕設定");
                                break;
                            }
                        }
                        catch (Exception exception)
                        {
                            lock (gate)
                            {
                                current?.Dispose();
                                current = null;
                                if (stopping) return;
                            }
                            if (attempt == 5) result(null, "背景連線失敗：" + exception.Message);
                            else changed.WaitOne(Math.Min(2000, 150 * (1 << attempt)));
                        }
                    }
                    // 重試期間合併的最後一個狀態也要處理，不會每幀輪詢。
                    lock (gate) if (pending) changed.Set();
                }
            }
            finally { lock (gate) { current?.Dispose(); current = null; } changed.Dispose(); }
        }

        private static byte[] ReadExactly(Socket socket, int length)
        {
            var bytes = new byte[length];
            for (var offset = 0; offset < length;)
            {
                var count = socket.Receive(bytes, offset, length - offset, SocketFlags.None);
                if (count <= 0) throw new IOException("IPC 讀取中斷");
                offset += count;
            }
            return bytes;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (stopping) return;
                stopping = true;
                current?.Dispose();
                helper?.Dispose(); helper = null;
                changed.Set();
            }
            watcher.Dispose();
        }
    }
}
