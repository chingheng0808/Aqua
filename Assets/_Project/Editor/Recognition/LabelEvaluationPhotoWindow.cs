using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aquarium.Reconstruction;
using Aquarium.Recognition;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Recognition
{
    /// <summary>
    /// 評估照片的標註視窗（AQ-155）：左邊在原照片上拖曳前玻璃四角與水位線，右邊是透視校正後的預覽，
    /// 在預覽上拖曳拉出邊界框；下方編輯項目（catalogId、數量、圖層、附生）、缸體尺寸、使用許可、情境標籤、底床與燈光水色。
    /// 存成照片旁的 &lt;名稱&gt;.label.json，重新開啟時讀回。
    /// </summary>
    public sealed class LabelEvaluationPhotoWindow : EditorWindow
    {
        internal static string PhotosFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Services", "recognition", "eval", "photos"));
        private const float HandleRadius = 7f;

        private string photoPath;
        private Texture2D photo;
        private Texture2D rectified;
        private EvaluationLabel label;
        private RecognitionCatalog catalog;
        private int dragCorner = -1;
        private bool dragWater;
        private int selected = -1;
        private Vector2? boxStart;
        private Rect boxDraft;
        private Vector2 scroll;
        private string status = string.Empty;

        [MenuItem("Aquarium/Recognition/Label Evaluation Photo")]
        private static void Open() => GetWindow<LabelEvaluationPhotoWindow>("評估照片標註").minSize = new Vector2(1000, 640);

        private void OnEnable() => catalog = AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(BuildRecognitionCatalog.CatalogPath);

        private void OnDisable() => ReleaseTextures();

        private void ReleaseTextures()
        {
            if (photo != null) DestroyImmediate(photo);
            if (rectified != null) DestroyImmediate(rectified);
            photo = rectified = null;
        }

        /// <summary>開啟照片；旁邊有標註時讀回。</summary>
        internal void Load(string path)
        {
            ReleaseTextures();
            photoPath = path;
            photo = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
            photo.LoadImage(File.ReadAllBytes(path));
            var labelPath = EvaluationLabel.LabelPathFor(path);
            if (File.Exists(labelPath))
            {
                label = EvaluationLabel.FromJson(File.ReadAllText(labelPath));
                status = "已讀回標註：" + Path.GetFileName(labelPath);
            }
            else
            {
                label = new EvaluationLabel();
                label.DefaultCorners(photo.width, photo.height);
                status = "新的標註";
            }
            label.photo = Path.GetFileName(path);
            selected = -1;
            UpdateRectified();
        }

        private void Save()
        {
            if (label == null) return;
            var labelPath = EvaluationLabel.LabelPathFor(photoPath);
            File.WriteAllText(labelPath, label.ToJson());
            status = "已儲存 " + Path.GetFileName(labelPath);
        }

        private void UpdateRectified()
        {
            if (photo == null || !Homography.IsConvexQuad(label.cornersPx)) return;
            if (rectified != null) DestroyImmediate(rectified);
            const int width = 512;
            var height = Mathf.Clamp(Mathf.RoundToInt(width * label.innerSizeM.y / Mathf.Max(0.01f, label.innerSizeM.x)), 64, 1024);
            rectified = Homography.Rectify(photo, label.cornersPx, width, height);
            rectified.hideFlags = HideFlags.HideAndDontSave;
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("開啟照片…", EditorStyles.toolbarButton, GUILayout.Width(90)))
                {
                    Directory.CreateDirectory(PhotosFolder);
                    var path = EditorUtility.OpenFilePanel("評估照片", PhotosFolder, "jpg,jpeg");
                    if (!string.IsNullOrEmpty(path)) Load(path);
                }
                using (new EditorGUI.DisabledScope(label == null))
                    if (GUILayout.Button("儲存標註", EditorStyles.toolbarButton, GUILayout.Width(80))) Save();
                GUILayout.Label(photoPath != null ? Path.GetFileName(photoPath) : "尚未開啟照片", EditorStyles.toolbarButton);
                GUILayout.FlexibleSpace();
                GUILayout.Label(status, EditorStyles.miniLabel);
            }
            if (label == null || photo == null)
            {
                EditorGUILayout.HelpBox("開啟 Services/recognition/eval/photos/ 中的照片（照片不進 git）。標註格式見 eval/README.md。", MessageType.Info);
                return;
            }

            var area = new Rect(0, 22, position.width, position.height * 0.55f);
            var photoRect = Fit(new Rect(area.x + 8, area.y + 8, area.width * 0.5f - 16, area.height - 16), photo.width, photo.height);
            var previewRect = rectified != null
                ? Fit(new Rect(area.x + area.width * 0.5f + 8, area.y + 8, area.width * 0.5f - 16, area.height - 16), rectified.width, rectified.height)
                : Rect.zero;
            GUI.DrawTexture(photoRect, photo);
            if (rectified != null) GUI.DrawTexture(previewRect, rectified);
            HandlePhoto(photoRect);
            if (rectified != null) HandlePreview(previewRect);

            GUILayout.BeginArea(new Rect(8, area.yMax + 4, position.width - 16, position.height - area.yMax - 8));
            scroll = EditorGUILayout.BeginScrollView(scroll);
            DrawFields();
            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private static Rect Fit(Rect bounds, float width, float height)
        {
            var scale = Mathf.Min(bounds.width / width, bounds.height / height);
            var size = new Vector2(width * scale, height * scale);
            return new Rect(bounds.center - size * 0.5f, size);
        }

        // 照片像素（y 向下）與視窗座標互換。
        private Vector2 ToScreen(Rect rect, Vector2 px) => new Vector2(rect.x + px.x / photo.width * rect.width, rect.y + px.y / photo.height * rect.height);
        private Vector2 ToPhoto(Rect rect, Vector2 screen) => new Vector2((screen.x - rect.x) / rect.width * photo.width, (screen.y - rect.y) / rect.height * photo.height);

        private Vector2 WaterPoint(Rect rect, bool right)
        {
            var c = label.cornersPx;
            var bottom = right ? c[2] : c[3];
            var top = right ? c[1] : c[0];
            return ToScreen(rect, Vector2.Lerp(bottom, top, label.waterLevel01));
        }

        private void HandlePhoto(Rect rect)
        {
            var screen = label.cornersPx.Select(c => (Vector3)ToScreen(rect, c)).ToArray();
            Handles.color = Homography.IsConvexQuad(label.cornersPx) ? Color.cyan : Color.red;
            Handles.DrawAAPolyLine(2f, screen[0], screen[1], screen[2], screen[3], screen[0]);
            Handles.color = new Color(0.3f, 0.7f, 1f);
            Handles.DrawAAPolyLine(2f, WaterPoint(rect, false), WaterPoint(rect, true));
            for (var i = 0; i < 4; i++) EditorGUI.DrawRect(new Rect(screen[i].x - 4, screen[i].y - 4, 8, 8), Color.yellow);
            var waterHandle = (WaterPoint(rect, false) + WaterPoint(rect, true)) * 0.5f;
            EditorGUI.DrawRect(new Rect(waterHandle.x - 4, waterHandle.y - 4, 8, 8), new Color(0.3f, 0.7f, 1f));

            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                for (var i = 0; i < 4; i++)
                    if (Vector2.Distance(screen[i], e.mousePosition) <= HandleRadius) dragCorner = i;
                if (dragCorner < 0 && Vector2.Distance(waterHandle, e.mousePosition) <= HandleRadius) dragWater = true;
                if (dragCorner >= 0 || dragWater) e.Use();
            }
            else if (e.type == EventType.MouseDrag && (dragCorner >= 0 || dragWater))
            {
                if (dragCorner >= 0)
                {
                    var p = ToPhoto(rect, e.mousePosition);
                    label.cornersPx[dragCorner] = new Vector2(Mathf.Clamp(p.x, 0, photo.width), Mathf.Clamp(p.y, 0, photo.height));
                }
                else
                {
                    var bottom = (ToScreen(rect, label.cornersPx[2]) + ToScreen(rect, label.cornersPx[3])) * 0.5f;
                    var top = (ToScreen(rect, label.cornersPx[0]) + ToScreen(rect, label.cornersPx[1])) * 0.5f;
                    label.waterLevel01 = Mathf.Clamp(Mathf.InverseLerp(bottom.y, top.y, e.mousePosition.y), 0.3f, 1f);
                }
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseUp && (dragCorner >= 0 || dragWater))
            {
                if (dragCorner >= 0) UpdateRectified();
                dragCorner = -1;
                dragWater = false;
                e.Use();
            }
        }

        // box01（y 向上）與預覽的視窗座標互換。
        private static Rect BoxToScreen(Rect preview, Rect box) =>
            Rect.MinMaxRect(preview.x + box.xMin * preview.width, preview.y + (1f - box.yMax) * preview.height,
                preview.x + box.xMax * preview.width, preview.y + (1f - box.yMin) * preview.height);

        private static Vector2 ScreenToBox(Rect preview, Vector2 p) =>
            new Vector2(Mathf.Clamp01((p.x - preview.x) / preview.width), Mathf.Clamp01(1f - (p.y - preview.y) / preview.height));

        private void HandlePreview(Rect preview)
        {
            for (var i = 0; i < label.items.Count; i++)
            {
                var item = label.items[i];
                var r = BoxToScreen(preview, item.box01);
                var color = item.kind == "fish" ? new Color(1f, 0.6f, 0.2f) : item.kind == "plant" ? new Color(0.4f, 1f, 0.4f) : new Color(0.8f, 0.8f, 1f);
                Handles.DrawSolidRectangleWithOutline(r, new Color(color.r, color.g, color.b, i == selected ? 0.25f : 0.08f), color);
                GUI.Label(new Rect(r.x + 2, r.y + 1, 220, 16), $"{item.labelId} {(string.IsNullOrEmpty(item.catalogId) ? "unknown" : item.catalogId)}", EditorStyles.whiteMiniLabel);
            }
            if (boxStart.HasValue) Handles.DrawSolidRectangleWithOutline(BoxToScreen(preview, boxDraft), new Color(1, 1, 1, 0.1f), Color.white);

            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && preview.Contains(e.mousePosition))
            {
                var hit = -1;
                for (var i = label.items.Count - 1; i >= 0 && hit < 0; i--)
                    if (BoxToScreen(preview, label.items[i].box01).Contains(e.mousePosition)) hit = i;
                if (hit >= 0 && !e.shift) selected = hit;
                else boxStart = ScreenToBox(preview, e.mousePosition);
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseDrag && boxStart.HasValue)
            {
                var a = boxStart.Value;
                var b = ScreenToBox(preview, e.mousePosition);
                boxDraft = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseUp && boxStart.HasValue)
            {
                if (boxDraft.width > 0.01f && boxDraft.height > 0.01f)
                {
                    var kind = selected >= 0 && selected < label.items.Count ? label.items[selected].kind : "fish";
                    label.items.Add(new EvaluationLabel.Item { labelId = label.NextLabelId(), kind = kind, box01 = boxDraft, layer = kind == "fish" ? "mid" : "mid" });
                    selected = label.items.Count - 1;
                }
                boxStart = null;
                boxDraft = default;
                e.Use();
                Repaint();
            }
        }

        private void DrawFields()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(position.width * 0.45f)))
                {
                    EditorGUILayout.LabelField("缸體與照片", EditorStyles.boldLabel);
                    EditorGUI.BeginChangeCheck();
                    var cm = EditorGUILayout.Vector3Field("內部尺寸（cm：寬、高、深）", label.innerSizeM * 100f);
                    if (EditorGUI.EndChangeCheck())
                    {
                        label.innerSizeM = cm / 100f;
                        UpdateRectified();
                    }
                    label.waterLevel01 = EditorGUILayout.Slider("水位", label.waterLevel01, 0.3f, 1f);
                    EditorGUILayout.LabelField("使用許可", EditorStyles.boldLabel);
                    label.licenseProvider = EditorGUILayout.TextField("提供者", label.licenseProvider);
                    label.licenseDate = EditorGUILayout.TextField("日期", label.licenseDate);
                    label.evaluationUse = EditorGUILayout.Toggle("同意用於評估", label.evaluationUse);
                    EditorGUILayout.LabelField("情境", EditorStyles.boldLabel);
                    using (new EditorGUILayout.HorizontalScope())
                        foreach (var tag in EvaluationLabel.Tags)
                        {
                            var on = GUILayout.Toggle(label.tags.Contains(tag), tag, "Button");
                            if (on && !label.tags.Contains(tag)) label.tags.Add(tag);
                            if (!on) label.tags.Remove(tag);
                        }
                    EditorGUILayout.LabelField("底床與燈光水色", EditorStyles.boldLabel);
                    label.substrateId = CatalogPopup("底床", "substrate", label.substrateId, false);
                    label.frontDepthM = EditorGUILayout.Slider("前方厚度（m）", label.frontDepthM, 0f, 0.2f);
                    label.backDepthM = EditorGUILayout.Slider("後方厚度（m）", label.backDepthM, 0f, 0.2f);
                    label.colorTempK = EditorGUILayout.Slider("色溫（K）", label.colorTempK, 4000f, 10000f);
                    label.intensity01 = EditorGUILayout.Slider("亮度", label.intensity01, 0f, 1f);
                    label.tannin01 = EditorGUILayout.Slider("單寧", label.tannin01, 0f, 1f);
                    label.turbidity01 = EditorGUILayout.Slider("濁度", label.turbidity01, 0f, 1f);
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField($"項目（{label.items.Count}）：在右邊的校正圖上拖曳拉出邊界框；按住 Shift 可在既有框內新增", EditorStyles.boldLabel);
                    for (var i = 0; i < label.items.Count; i++)
                    {
                        var item = label.items[i];
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Toggle(i == selected, item.labelId, "Button", GUILayout.Width(40))) selected = i;
                            GUILayout.Label($"{item.kind} {(string.IsNullOrEmpty(item.catalogId) ? "unknown" : item.catalogId)}" + (item.kind == "fish" ? $" ×{item.count}" : ""));
                        }
                    }
                    if (selected < 0 || selected >= label.items.Count) return;
                    var sel = label.items[selected];
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField("選取的項目 " + sel.labelId, EditorStyles.boldLabel);
                    var kinds = new[] { "fish", "plant", "hardscape" };
                    var kindIndex = EditorGUILayout.Popup("種類", Mathf.Max(0, System.Array.IndexOf(kinds, sel.kind)), kinds);
                    if (kinds[kindIndex] != sel.kind)
                    {
                        sel.kind = kinds[kindIndex];
                        sel.catalogId = string.Empty;
                    }
                    sel.catalogId = CatalogPopup("catalogId", sel.kind, sel.catalogId, true);
                    if (sel.kind == "fish") sel.count = Mathf.Max(1, EditorGUILayout.IntField("數量", sel.count));
                    var layerIndex = EditorGUILayout.Popup("圖層", Mathf.Max(0, System.Array.IndexOf(EvaluationLabel.Layers, sel.layer)), EvaluationLabel.Layers);
                    sel.layer = EvaluationLabel.Layers[layerIndex];
                    if (sel.kind == "plant")
                    {
                        var hosts = new List<string> { "（無）" };
                        hosts.AddRange(label.items.Where(i => i.kind == "hardscape").Select(i => i.labelId));
                        var hostIndex = Mathf.Max(0, hosts.IndexOf(sel.attachedTo));
                        hostIndex = EditorGUILayout.Popup("附生在", hostIndex, hosts.ToArray());
                        sel.attachedTo = hostIndex == 0 ? string.Empty : hosts[hostIndex];
                        if (!string.IsNullOrEmpty(sel.attachedTo)) sel.layer = "host";
                    }
                    if (GUILayout.Button("刪除這個項目"))
                    {
                        foreach (var other in label.items) if (other.attachedTo == sel.labelId) other.attachedTo = string.Empty;
                        label.items.RemoveAt(selected);
                        selected = -1;
                    }
                }
            }
        }

        private string CatalogPopup(string title, string kind, string current, bool allowUnknown)
        {
            var ids = new List<string>();
            if (allowUnknown) ids.Add("（unknown：目錄中沒有）");
            if (catalog != null) ids.AddRange(catalog.Entries.Where(e => e.kind.ToString().ToLowerInvariant() == kind).Select(e => e.catalogId));
            var index = string.IsNullOrEmpty(current) ? 0 : Mathf.Max(0, ids.IndexOf(current));
            index = EditorGUILayout.Popup(title, index, ids.ToArray());
            return allowUnknown && index == 0 ? string.Empty : ids.Count > index ? ids[index] : current;
        }
    }
}
