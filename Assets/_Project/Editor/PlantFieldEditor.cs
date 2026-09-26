using Aquarium.Plants;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>PlantField 的 Inspector：在預設欄位之上顯示各物種數量與批次（draw call）數（AQ-59）。</summary>
    [CustomEditor(typeof(PlantField))]
    public sealed class PlantFieldEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var field = (PlantField)target;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("統計", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("水草總數", field.Count.ToString());
                for (var i = 0; i < field.Species.Count; i++)
                {
                    var profile = field.Species[i];
                    var name = profile != null ? $"{profile.DisplayName}（{profile.name}）" : "（遺失的物種）";
                    EditorGUILayout.LabelField("　" + name, field.CountOf(i).ToString());
                }
                EditorGUILayout.LabelField("批次（每台攝影機的 draw call）", field.BatchCount.ToString());
                EditorGUILayout.LabelField("最近一次實際繪製的批次", field.LastSubmittedBatches.ToString());
            }

            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            if (EditorGUI.EndChangeCheck()) field.MarkDirty();
        }

        public override bool RequiresConstantRepaint() => false;
    }
}
