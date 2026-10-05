using Aquarium.Recognition;
using UnityEditor;

namespace Aquarium.Editor.Recognition
{
    /// <summary>規格表把辨識資料（AQ-154）寫進 Profile 的 recognition 欄位。</summary>
    internal static class RecognitionAuthoring
    {
        public static void Write(SerializedObject serialized, string catalogId, string taxonGroup, string description, RecognitionLayer layer)
        {
            var recognition = serialized.FindProperty("recognition");
            recognition.FindPropertyRelative("catalogId").stringValue = catalogId ?? string.Empty;
            recognition.FindPropertyRelative("taxonGroup").stringValue = taxonGroup ?? string.Empty;
            recognition.FindPropertyRelative("description").stringValue = description ?? string.Empty;
            recognition.FindPropertyRelative("layer").enumValueIndex = (int)layer;
        }
    }
}
