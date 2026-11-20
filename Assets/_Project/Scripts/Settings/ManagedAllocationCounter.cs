using System;

namespace Aquarium.Settings
{
    /// <summary>先以保留配置做正控制；不支援的Runtime回傳-1，避免把失效的0當作零GC。</summary>
    internal static class ManagedAllocationCounter
    {
        internal static readonly bool Supported = Detect();
        private static bool Detect()
        {
            try
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var payload = new byte[32];
                var delta = GC.GetAllocatedBytesForCurrentThread() - before;
                GC.KeepAlive(payload);
                return delta >= payload.Length;
            }
            catch (NotSupportedException) { return false; }
            catch (NotImplementedException) { return false; }
        }
        internal static long Read() => Supported ? GC.GetAllocatedBytesForCurrentThread() : -1;
        internal static long Delta(long before) => before >= 0 ? Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - before) : -1;
    }
}
