import Foundation
import Darwin

/// 鎖檔保留，避免 unlink 與第二個程序競爭；程序退出／當機由 OS 釋放 flock。
public final class SingleInstanceLock {
    public enum Failure: Error { case alreadyRunning; case system(Int32) }
    private var descriptor: Int32 = -1

    public init(directory: URL) throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true,
                                              attributes: [.posixPermissions: 0o700])
        var info = stat()
        guard lstat(directory.path, &info) == 0, (info.st_mode & S_IFMT) == S_IFDIR,
              info.st_uid == getuid(), chmod(directory.path, 0o700) == 0 else { throw Failure.system(EACCES) }
        let path = directory.appendingPathComponent("instance.lock").path
        let fd = Darwin.open(path, O_CREAT | O_RDWR | O_CLOEXEC | O_NOFOLLOW, S_IRUSR | S_IWUSR)
        guard fd >= 0 else { throw Failure.system(errno) }
        if flock(fd, LOCK_EX | LOCK_NB) != 0 {
            let code = errno
            Darwin.close(fd)
            if code == EWOULDBLOCK { throw Failure.alreadyRunning }
            throw Failure.system(code)
        }
        descriptor = fd
    }

    public func release() {
        guard descriptor >= 0 else { return }
        Darwin.close(descriptor)
        descriptor = -1
    }

    deinit { release() }
}
