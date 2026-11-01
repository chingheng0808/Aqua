using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>AQ-152：驗證前開啟配置堆疊，重現後由 assembly reload 顯示未釋放的來源。</summary>
    public static class TraceValidationAllocations
    {
        [MenuItem("Aquarium/Validation/Trace Native Allocations")]
        public static void Run()
        {
            NativeLeakDetection.Mode = NativeLeakDetectionMode.EnabledWithStackTrace;
            Debug.Log("[AQ-152] 已開啟原生配置堆疊；請執行驗證後重新載入 scripts，以檢查未釋放配置。");
        }

        [MenuItem("Aquarium/Validation/Finish Native Allocation Trace")]
        public static void Finish()
        {
            NativeLeakDetection.Mode = NativeLeakDetectionMode.Enabled;
            Debug.Log("[AQ-152] 配置堆疊追蹤已關閉，保留一般洩漏偵測。");
        }
    }
}
