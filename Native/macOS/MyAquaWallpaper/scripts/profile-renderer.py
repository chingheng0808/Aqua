"""量測獨立 helper 的 CPU／footprint；GPU command 時間不能冒充 GPU 利用率。"""
import argparse
import ctypes
import json
import platform
import subprocess
import tempfile
import time
from pathlib import Path


class Usage(ctypes.Structure):
    _fields_ = [("uuid", ctypes.c_ubyte * 16)] + [(name, ctypes.c_uint64) for name in (
        "user", "system", "idleWakeups", "interruptWakeups", "pageins", "wired", "resident", "footprint",
        "start", "exit", "childUser", "childSystem", "childWakeups", "childInterrupts", "childPageins",
        "childElapsed", "diskRead", "diskWrite")]


libproc = ctypes.CDLL("/usr/lib/libproc.dylib", use_errno=True)
libproc.proc_pid_rusage.argtypes = [ctypes.c_int, ctypes.c_int, ctypes.c_void_p]


class Timebase(ctypes.Structure):
    _fields_ = [("numer", ctypes.c_uint32), ("denom", ctypes.c_uint32)]


timebase = Timebase()
ctypes.CDLL("/usr/lib/libSystem.B.dylib").mach_timebase_info(ctypes.byref(timebase))


def usage(pid):
    value = Usage()
    if libproc.proc_pid_rusage(pid, 2, ctypes.byref(value)) != 0:
        raise OSError(ctypes.get_errno(), "proc_pid_rusage")
    return value


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--seconds", type=int, default=600)
    parser.add_argument("--warmup", type=int, default=120)
    parser.add_argument("--output", default="dist/performance.json")
    parser.add_argument("--qualities", nargs="+", default=["low", "medium", "high", "auto"])
    parser.add_argument("--display-link-experiment", action="store_true")
    parser.add_argument("--frame-batch-experiment", action="store_true")
    parser.add_argument("--single-frame-submission", action="store_true")
    parser.add_argument("--cpu-target", type=float, default=3.5)
    args = parser.parse_args()
    assert args.seconds > 0 and args.warmup >= 1
    package = Path(__file__).resolve().parents[1]
    executable = package / "dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper"
    results = {"platform": platform.platform(), "fps": 30, "outputResolution": [1920, 1080],
               "mode": "Fixed scene preview; auto policy is disabled, so auto here is a medium-tier comparison only.",
               "warmupSeconds": args.warmup, "sampleSeconds": args.seconds, "qualities": {},
               "gpuUtilizationPercent": None,
               "limitations": "GPU command duration is not device utilization; other desktop apps remain running. Not an 8-hour leak test."}
    for quality in args.qualities:
        assert quality in ("low", "medium", "high", "auto")
        with tempfile.TemporaryDirectory(prefix="myaqua-profile-") as state:
            command = [str(executable), "--scene", str(package / "dist/Scene"),
                                        "--benchmark-1080p", "--quality", quality, "--state-directory", state,
                                        "--exit-after", str(args.warmup + args.seconds + 2)]
            if args.display_link_experiment:
                command.append("--display-link-experiment")
            if args.frame_batch_experiment:
                command.append("--frame-batch-experiment")
            if args.single_frame_submission:
                command.append("--single-frame-submission")
            process = subprocess.Popen(command,
                                       stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
            try:
                time.sleep(args.warmup)
                start = usage(process.pid)
                start_time = time.monotonic()
                samples = []
                destination = package / args.output
                destination.parent.mkdir(parents=True, exist_ok=True)
                trace = destination.with_name(destination.stem + "-" + quality + ".jsonl")
                previous, previous_time = start, start_time
                with trace.open("w") as stream:
                    for index in range(args.seconds):
                        time.sleep(1)
                        current = usage(process.pid)
                        samples.append(current)
                        now = time.monotonic()
                        if (index + 1) % 60 == 0 or index + 1 == args.seconds:
                            cpu_delta = (current.user + current.system - previous.user - previous.system) * timebase.numer / timebase.denom / 1e9
                            stream.write(json.dumps({"elapsedSeconds": now - start_time,
                                "cpuPercentOneCore": cpu_delta / (now - previous_time) * 100,
                                "residentMB": current.resident / 1e6, "footprintMB": current.footprint / 1e6,
                                "acceptance": "raw sample; animation and pause validity checked only in final report"}) + "\n")
                            stream.flush()
                            previous, previous_time = current, now
                elapsed = time.monotonic() - start_time
                end = samples[-1]
                stdout, stderr = process.communicate(timeout=10)
                if process.returncode != 0 or stderr or not stdout.strip():
                    raise RuntimeError((process.returncode, stdout, stderr))
                # ri_user_time／ri_system_time 是 Mach ticks；Apple Silicon 不能假設 1 tick = 1 ns。
                cpu = ((end.user + end.system) - (start.user + start.system)) * timebase.numer / timebase.denom / 1e9 / elapsed * 100
                renderers = json.loads(stdout)
                actual_fps = sum(v["frames"] for v in renderers) / (args.warmup + args.seconds + 2)
                scale = .5 if quality == "low" else 1 if quality == "high" else .75
                expected_size = [int(1920 * scale), int(1080 * scale)]
                valid = len(renderers) == 1 and actual_fps >= results["fps"] * .9 and all(
                    v["frames"] > 0 and not v.get("systemPauseReasons") and v.get("pauseTransitions", 0) == 0 and
                    [v.get("drawableWidth"), v.get("drawableHeight")] == expected_size and v["failedFrames"] == 0
                    for v in renderers)
                if any(v.get("framesPerSubmission", 1) == 2 for v in renderers):
                    valid = valid and all(v.get("presentedFrames", 0) >= v["frames"] * .9 and
                                          results["fps"] * .9 <= v.get("presentedFPS", 0) <= results["fps"] * 1.05 and
                                          v.get("recentPresentationIntervals", 0) >= 30 and
                                          v.get("irregularPresentationIntervals", 999) <= v.get("recentPresentationIntervals", 0) * .05
                                          for v in renderers)
                row = {"cpuPercentOneCore": cpu, "validMeasurement": valid, "actualFPSApproximate": actual_fps,
                       "cpuTargetPercent": args.cpu_target, "cpuTargetPassed": cpu <= args.cpu_target if valid else None,
                       "minuteTrace": str(trace),
                       "expectedDrawableSize": expected_size,
                       "peakFootprintMB": max(v.footprint for v in samples) / 1e6,
                       "footprintGrowthMB": (end.footprint - start.footprint) / 1e6,
                       "renderer": renderers}
                if not valid:
                    row["invalidReason"] = "Wrong display/drawable size, paused during run, failed frames, or actual FPS below 90% of baseline; cannot count as acceptance."
                results["qualities"][quality] = row
                print(quality, json.dumps(row), flush=True)
                destination.write_text(json.dumps(results, indent=2) + "\n")
            finally:
                if process.poll() is None:
                    process.kill()
                    process.wait(timeout=5)


if __name__ == "__main__":
    main()
