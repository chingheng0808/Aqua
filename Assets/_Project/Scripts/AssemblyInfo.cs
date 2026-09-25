using System.Runtime.CompilerServices;

// Editor 的固定步長驗證直接呼叫純運算，避免反射配置干擾 GC 與耗時量測。
[assembly: InternalsVisibleTo("Aquarium.Editor")]
