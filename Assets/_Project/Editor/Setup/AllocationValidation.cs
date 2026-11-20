using System;
using Unity.Profiling;

namespace Aquarium.Editor.Setup
{
    /// <summary>只計目前執行緒的配置事件；不把GC.Alloc的時間單位誤當成bytes。</summary>
    internal static class AllocationValidation
    {
        internal static int Count(Action action, int repetitions)
        {
            var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 4096,
                ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            try
            {
                if (!recorder.Valid) throw new InvalidOperationException("GC.Alloc recorder不可用，無法驗證配置。");
                for (var i = 0; i < repetitions; i++) action();
                recorder.Stop();
                if (recorder.WrappedAround) throw new InvalidOperationException("配置事件超過驗證容量。");
                return recorder.Count;
            }
            finally { recorder.Dispose(); }
        }
        internal static void VerifyControls()
        {
            Action empty = () => { };
            Action allocate = () => GC.KeepAlive(new byte[32]);
            empty(); allocate();
            if (Count(empty, 8) != 0 || Count(allocate, 8) < 8)
                throw new InvalidOperationException("GC.Alloc正/負控制失敗，不能判定零配置。");
        }
    }
}
