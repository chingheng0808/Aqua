using System.Collections.Generic;
using System.Linq;
using Aquarium.Recognition;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aquarium.Reconstruction.UI
{
    /// <summary>清單確認（AQ-165）、位置確認（AQ-167）、外觀確認（AQ-168）、預覽與套用（AQ-170）。</summary>
    public sealed partial class PhotoReconstructionUI
    {
        private const string IgnoreChoice = "（忽略這個項目）";
        private const string UnknownChoice = "（未選擇：unknown）";
        private int selectedItem = -1;
        private string addingKind;
        private float pendingPreview = -1f;
        private int rating;

        private SceneDraft Draft => flow.Draft;
        private RecognitionCatalog Catalog => save != null ? save.RecognitionCatalog : null;

        private string NameOf(string catalogId) =>
            string.IsNullOrEmpty(catalogId) ? "unknown" : Catalog != null && Catalog.TryGet(catalogId, out var entry) ? entry.displayName : catalogId;

        // ------------------------------------------------------------------
        // 清單確認（AQ-165）
        // ------------------------------------------------------------------

        /// <summary>還沒處理的 unknown（沒有選替代品也沒有忽略）。</summary>
        public static int UnresolvedCount(SceneDraft draft) => draft.items.Count(i => !i.Ignored && string.IsNullOrEmpty(i.EffectiveCatalogId));

        private void RenderInventory()
        {
            title.text = "清單確認";
            var left = Column(58f);
            var right = Column(42f);
            body.Add(left);
            body.Add(right);
            if (rectifiedTexture != null)
            {
                FittedImage(rectifiedTexture, left, out var content);
                for (var i = 0; i < Draft.items.Count; i++) content.Add(BoxElement(i));
                foreach (var warning in Draft.warnings.Where(w => w.box01.HasValue))
                    content.Add(Box(warning.box01.Value, new Color(1f, 0.85f, 0.2f, 0.6f), "⚠ " + warning.code, -1));
                content.Add(AddBoxLayer());
            }
            var add = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 6 } };
            add.Add(Text(addingKind == null ? "新增遺漏的項目：" : "在照片上拖曳拉出邊界框", 12, 0.8f));
            foreach (var (kind, label) in new[] { ("fish", "＋魚"), ("plant", "＋水草"), ("hardscape", "＋造景") })
                add.Add(MakeButton(label, () =>
                {
                    addingKind = kind;
                    Render();
                }));
            left.Add(add);

            var substrates = Catalog != null ? Catalog.Entries.Where(e => e.kind == RecognitionKind.Substrate).Select(e => e.catalogId).ToList() : new List<string>();
            var substrateField = new DropdownField("底床", substrates.Select(NameOf).ToList(), Mathf.Max(0, substrates.IndexOf(Draft.EffectiveSubstrate)));
            substrateField.RegisterValueChangedCallback(e =>
            {
                Draft.substrateReview = substrates[substrateField.index];
                Edited();
            });
            right.Add(substrateField);

            var list = new ScrollView { style = { flexGrow = 1 } };
            right.Add(list);
            for (var i = 0; i < Draft.items.Count; i++) list.Add(ItemRow(i));

            var unresolved = UnresolvedCount(Draft);
            footer.Add(Text(unresolved > 0 ? $"還有 {unresolved} 個 unknown 需要選擇替代品或忽略" : "清單已確認", 12, 0.8f));
            footer.Add(MakeButton("重新辨識", Recognize));
            footer.Add(MakeButton("回到照片", () => Go(ReconstructionState.Calibrating)));
            var next = MakeButton("下一步：位置", () =>
            {
                foreach (var item in Draft.items)
                    if (item.review.status == SceneDraft.ReviewStatus.Pending) item.review.status = SceneDraft.ReviewStatus.Accepted;
                DraftStore.SaveRevision(Draft);
                Go(ReconstructionState.AwaitingPlacementReview);
            }, true);
            next.SetEnabled(unresolved == 0);
            footer.Add(next);
        }

        private VisualElement ItemRow(int index)
        {
            var item = Draft.items[index];
            var row = new VisualElement { style = { marginBottom = 6, paddingLeft = 6, paddingTop = 4, paddingBottom = 4,
                backgroundColor = index == selectedItem ? new Color(1, 1, 1, 0.08f) : new Color(0, 0, 0, 0) } };
            var status = item.Ignored ? "已忽略" : item.match == "unknown" && string.IsNullOrEmpty(item.review.catalogId) ? "unknown" : item.match == "approximate" ? "替代" : "已辨識";
            var confidence = item.candidates.Count > 0 ? $"　信心 {Mathf.RoundToInt(item.candidates[0].confidence * 100f)} 分" : string.Empty;
            var header = Text($"<b>{item.draftId}</b>　{KindName(item.kind)}　{status}{confidence}", 13);
            header.RegisterCallback<ClickEvent>(_ =>
            {
                selectedItem = index;
                Render();
            });
            row.Add(header);

            // 物種：前三名候選，接著是同種類的目錄項目，最後是忽略。
            var choices = new List<string>();
            foreach (var c in item.candidates.Take(3)) if (!choices.Contains(c.catalogId)) choices.Add(c.catalogId);
            if (Catalog != null)
                foreach (var e in Catalog.Entries.Where(e => e.kind.ToString().ToLowerInvariant() == item.kind))
                    if (!choices.Contains(e.catalogId)) choices.Add(e.catalogId);
            var labels = choices.Select(id => item.candidates.Any(c => c.catalogId == id) ? $"{NameOf(id)}　{Mathf.RoundToInt(item.candidates.First(c => c.catalogId == id).confidence * 100f)}分" : NameOf(id)).ToList();
            labels.Insert(0, UnknownChoice);
            labels.Add(IgnoreChoice);
            var current = item.Ignored ? labels.Count - 1 : string.IsNullOrEmpty(item.EffectiveCatalogId) ? 0 : choices.IndexOf(item.EffectiveCatalogId) + 1;
            var species = new DropdownField(labels, Mathf.Max(0, current));
            species.RegisterValueChangedCallback(_ =>
            {
                if (species.index == labels.Count - 1) item.review.status = SceneDraft.ReviewStatus.Ignored;
                else
                {
                    item.review.status = SceneDraft.ReviewStatus.Edited;
                    item.review.catalogId = species.index == 0 ? null : choices[species.index - 1];
                }
                Edited();
                Render();
            });
            row.Add(species);
            if (item.kind == "fish" && !item.Ignored)
            {
                var count = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                count.Add(MakeButton("−", () => ChangeCount(item, -1)));
                count.Add(Text($"{item.EffectiveCount} 條" + (item.countSuggested.HasValue ? $"（建議 {item.countSuggested}，範圍 {item.countMin}–{item.countMax}）" : string.Empty), 12));
                count.Add(MakeButton("＋", () => ChangeCount(item, 1)));
                row.Add(count);
            }
            return row;
        }

        private void ChangeCount(SceneDraft.Item item, int delta)
        {
            item.review.count = Mathf.Clamp(item.EffectiveCount + delta, 1, 200);
            if (item.review.status == SceneDraft.ReviewStatus.Pending) item.review.status = SceneDraft.ReviewStatus.Edited;
            Edited();
            Render();
        }

        private static string KindName(string kind) => kind == "fish" ? "魚" : kind == "plant" ? "水草" : kind == "hardscape" ? "造景" : kind;

        private VisualElement BoxElement(int index)
        {
            var item = Draft.items[index];
            var color = item.Ignored ? new Color(0.6f, 0.6f, 0.6f, 0.5f)
                : string.IsNullOrEmpty(item.EffectiveCatalogId) ? new Color(1f, 0.35f, 0.35f)
                : item.match == "approximate" && string.IsNullOrEmpty(item.review.catalogId) ? new Color(1f, 0.75f, 0.3f) : Accent;
            return Box(item.box01, color, $"{item.draftId} {NameOf(item.EffectiveCatalogId)}", index);
        }

        /// <summary>box01（y 向上）的框，位置以圖片的比例表示。</summary>
        private VisualElement Box(Rect box, Color color, string label, int index)
        {
            var element = new VisualElement
            {
                style =
                {
                    position = Position.Absolute,
                    left = Length.Percent(box.xMin * 100f), width = Length.Percent(box.width * 100f),
                    top = Length.Percent((1f - box.yMax) * 100f), height = Length.Percent(box.height * 100f),
                    borderLeftWidth = index == selectedItem ? 3 : 1.5f, borderRightWidth = index == selectedItem ? 3 : 1.5f,
                    borderTopWidth = index == selectedItem ? 3 : 1.5f, borderBottomWidth = index == selectedItem ? 3 : 1.5f,
                    borderLeftColor = color, borderRightColor = color, borderTopColor = color, borderBottomColor = color,
                },
            };
            element.Add(new Label(label) { style = { fontSize = 11, color = color, backgroundColor = new Color(0, 0, 0, 0.55f), alignSelf = Align.FlexStart } });
            if (index >= 0)
                element.RegisterCallback<ClickEvent>(_ =>
                {
                    selectedItem = index;
                    Render();
                });
            return element;
        }

        /// <summary>新增模式時在圖片上拖曳拉出邊界框。</summary>
        private VisualElement AddBoxLayer()
        {
            var layer = new VisualElement { style = { position = Position.Absolute, left = 0, right = 0, top = 0, bottom = 0 } };
            layer.pickingMode = addingKind == null ? PickingMode.Ignore : PickingMode.Position;
            Vector2? start = null;
            Vector2 end = default;
            Vector2 Box01(Vector2 local) => new Vector2(Mathf.Clamp01(local.x / layer.layout.width), Mathf.Clamp01(1f - local.y / layer.layout.height));
            layer.generateVisualContent += context =>
            {
                if (!start.HasValue) return;
                var painter = context.painter2D;
                painter.strokeColor = Color.white;
                painter.lineWidth = 2f;
                var a = new Vector2(start.Value.x * layer.layout.width, (1f - start.Value.y) * layer.layout.height);
                var b = new Vector2(end.x * layer.layout.width, (1f - end.y) * layer.layout.height);
                painter.BeginPath();
                painter.MoveTo(a);
                painter.LineTo(new Vector2(b.x, a.y));
                painter.LineTo(b);
                painter.LineTo(new Vector2(a.x, b.y));
                painter.ClosePath();
                painter.Stroke();
            };
            layer.RegisterCallback<PointerDownEvent>(e =>
            {
                start = end = Box01(e.localPosition);
                layer.CapturePointer(e.pointerId);
            });
            layer.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!start.HasValue) return;
                end = Box01(e.localPosition);
                layer.MarkDirtyRepaint();
            });
            layer.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!start.HasValue) return;
                layer.ReleasePointer(e.pointerId);
                var box = Rect.MinMaxRect(Mathf.Min(start.Value.x, end.x), Mathf.Min(start.Value.y, end.y), Mathf.Max(start.Value.x, end.x), Mathf.Max(start.Value.y, end.y));
                start = null;
                if (box.width > 0.02f && box.height > 0.02f) AddItem(Draft, addingKind, box);
                addingKind = null;
                Edited();
                Render();
            });
            return layer;
        }

        /// <summary>新增玩家補上的項目（unknown，必須在清單選擇物種）。</summary>
        public static SceneDraft.Item AddItem(SceneDraft draft, string kind, Rect box)
        {
            var n = 1;
            while (draft.items.Any(i => i.draftId == $"m{n}")) n++;
            var item = new SceneDraft.Item { draftId = $"m{n}", kind = kind, match = "unknown", box01 = box, review = { status = SceneDraft.ReviewStatus.Edited } };
            if (kind == "fish") item.countSuggested = item.countMin = item.countMax = 1;
            draft.items.Add(item);
            return item;
        }

        // ------------------------------------------------------------------
        // 位置確認（AQ-167）：右半邊透明，直接看到預覽中的魚缸
        // ------------------------------------------------------------------

        private void Update()
        {
            if (!CanPreview)
            {
                pendingPreview = -1f;
                return;
            }
            if (pendingPreview > 0f && Time.realtimeSinceStartup >= pendingPreview)
            {
                pendingPreview = -1f;
                ShowPreview();
            }
        }

        /// <summary>修改後 0.3 秒更新預覽（連續拖曳滑桿時不重複重建）。</summary>
        private bool CanPreview => IsOpen && flow?.Draft != null &&
            (flow.State == ReconstructionState.AwaitingPlacementReview ||
             flow.State == ReconstructionState.AwaitingLookReview || flow.State == ReconstructionState.ReadyForPreview);

        private void SchedulePreview() => pendingPreview = CanPreview ? Time.realtimeSinceStartup + 0.3f : -1f;

        private SceneValidationReport ShowPreview()
        {
            if (!CanPreview) return new SceneValidationReport();
            var context = SceneImporter.ContextFor(save);
            var scene = DraftConverter.ConvertAndValidate(Draft, context, out var report);
            if (scene != null) preview.Show(scene, report);
            return report;
        }

        private void RenderPlacement()
        {
            title.text = "位置確認";
            if (!preview.Active) ShowPreview();
            var left = Column(40f);
            body.Add(left);
            body.Add(new VisualElement { style = { flexGrow = 1 }, pickingMode = PickingMode.Ignore });
            if (rectifiedTexture != null)
            {
                FittedImage(rectifiedTexture, left, out var content);
                for (var i = 0; i < Draft.items.Count; i++)
                    if (!Draft.items[i].Ignored) content.Add(BoxElement(i));
            }
            var items = Draft.items.Where(i => !i.Ignored && i.kind != "fish").ToList();
            if (selectedItem < 0 || selectedItem >= Draft.items.Count || Draft.items[selectedItem].Ignored) selectedItem = items.Count > 0 ? Draft.items.IndexOf(items[0]) : -1;
            var names = items.Select(i => $"{i.draftId} {NameOf(i.EffectiveCatalogId)}").ToList();
            if (selectedItem >= 0 && names.Count > 0)
            {
                var item = Draft.items[selectedItem];
                var pick = new DropdownField("項目", names, Mathf.Max(0, items.IndexOf(item)));
                pick.RegisterValueChangedCallback(_ =>
                {
                    selectedItem = Draft.items.IndexOf(items[pick.index]);
                    Render();
                });
                left.Add(pick);
                var layers = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                layers.Add(Text("圖層：", 12));
                foreach (var (layer, label) in new[] { ("front", "前"), ("mid", "中"), ("back", "後") })
                    layers.Add(MakeButton(label + (item.review.layer == layer ? " ✓" : string.Empty), () =>
                    {
                        item.review.layer = layer;
                        item.review.z01 = null;
                        Placed(item);
                    }));
                left.Add(layers);
                left.Add(ReviewSlider("左右位置", 0f, 1f, item.review.x01 ?? item.box01.center.x, v => item.review.x01 = v, item));
                left.Add(ReviewSlider("前後位置（0 = 前玻璃）", 0.05f, 0.95f, item.review.z01 ?? DraftConverter.RangeFor(item, CatalogEntry(item)).x, v => item.review.z01 = v, item));
                if (item.kind == "hardscape")
                {
                    left.Add(ReviewSlider("大小", 0.5f, 2f, item.review.sizeScale ?? 1f, v => item.review.sizeScale = v, item));
                    left.Add(ReviewSlider("朝向（度）", -180f, 180f, item.review.yawDeg ?? 0f, v => item.review.yawDeg = v, item));
                }
            }
            var report = preview.Preview?.Report;
            if (report != null)
                foreach (var issue in report.Issues.Where(i => i.Code == SceneBuilder.PushedBack || i.Code == SceneBuilder.Separated || i.Code == SceneBuilder.PlantsMoved).Take(4))
                    left.Add(Text("⚠ " + issue.Message, 11, 0.75f));
            footer.Add(MakeButton("回到清單", () =>
            {
                preview.Cancel();
                Go(ReconstructionState.AwaitingInventoryReview);
            }));
            footer.Add(MakeButton("下一步：外觀", () => Go(ReconstructionState.AwaitingLookReview), true));
        }

        private RecognitionCatalog.Entry CatalogEntry(SceneDraft.Item item) =>
            Catalog != null && Catalog.TryGet(item.EffectiveCatalogId ?? string.Empty, out var entry) ? entry : new RecognitionCatalog.Entry();

        private VisualElement ReviewSlider(string label, float min, float max, float value, System.Action<float> set, SceneDraft.Item item)
        {
            var slider = new Slider(label, min, max) { value = value, showInputField = true };
            slider.RegisterValueChangedCallback(e =>
            {
                set(e.newValue);
                Placed(item);
            });
            return slider;
        }

        private void Placed(SceneDraft.Item item)
        {
            if (item.review.status == SceneDraft.ReviewStatus.Pending || item.review.status == SceneDraft.ReviewStatus.Accepted) item.review.status = SceneDraft.ReviewStatus.Edited;
            Edited();
            SchedulePreview();
        }

        // ------------------------------------------------------------------
        // 外觀確認（AQ-168）
        // ------------------------------------------------------------------

        private void RenderLook()
        {
            title.text = "外觀確認";
            if (!preview.Active) ShowPreview();
            var left = Column(40f);
            body.Add(left);
            body.Add(new VisualElement { style = { flexGrow = 1 }, pickingMode = PickingMode.Ignore });
            if (rectifiedTexture != null) FittedImage(rectifiedTexture, left, out _);
            left.Add(Text("左邊是照片，右邊是重建的魚缸；調整到看起來相近。", 12, 0.75f));
            var look = Draft.lookReview ?? Draft.look.Clone();
            void Changed()
            {
                Draft.lookReview = look;
                screenEdits++;
                ApplyLook();
            }
            left.Add(LookSlider("色溫（K）", 4000f, 10000f, look.colorTempK, v => { look.colorTempK = v; Changed(); }));
            left.Add(LookSlider("亮度", 0f, 1f, look.intensity01, v => { look.intensity01 = v; Changed(); }));
            left.Add(LookSlider("單寧（茶色）", 0f, 1f, look.tannin01, v => { look.tannin01 = v; Changed(); }));
            left.Add(LookSlider("濁度", 0f, 1f, look.turbidity01, v => { look.turbidity01 = v; Changed(); }));
            left.Add(MakeButton("重設為 AI 的估計", () =>
            {
                Draft.lookReview = null;
                ApplyLook();
                Edited();
                Render();
            }));
            footer.Add(MakeButton("回到位置", () => Go(ReconstructionState.AwaitingPlacementReview)));
            footer.Add(MakeButton("下一步：預覽", () =>
            {
                DraftStore.SaveRevision(Draft);
                Go(ReconstructionState.ReadyForPreview);
            }, true));
        }

        private static Slider LookSlider(string label, float min, float max, float value, System.Action<float> set)
        {
            var slider = new Slider(label, min, max) { value = value, showInputField = true };
            slider.RegisterValueChangedCallback(e => set(e.newValue));
            return slider;
        }

        /// <summary>即時套用燈光與水色到預覽中的魚缸（只改燈光與水質，不重建造景）。</summary>
        private void ApplyLook()
        {
            if (!preview.Active || save == null) return;
            var look = Draft.EffectiveLook;
            var scene = new AquariumSceneDescription { lighting = { colorTempK = look.colorTempK, intensity01 = look.intensity01 } };
            if (save.DayCycle != null) save.DayCycle.SetLampLook(SceneLook.LampKelvin(scene), SceneLook.LampBrightness(scene));
            if (save.Quality != null)
            {
                var state = save.Quality.State;
                state.tannin = look.tannin01;
                state.turbidity = look.turbidity01;
                SceneLook.ApplyWater(state, save.Quality);
            }
        }

        // ------------------------------------------------------------------
        // 預覽與套用（AQ-170）
        // ------------------------------------------------------------------

        private void RenderPreview()
        {
            title.text = "預覽";
            var report = ShowPreview();
            body.Add(new VisualElement { style = { flexGrow = 1 }, pickingMode = PickingMode.Ignore });
            var bar = Column(100f);
            bar.style.position = Position.Absolute;
            bar.style.bottom = 0;
            bar.style.maxHeight = Length.Percent(40f);
            var scroll = new ScrollView();
            bar.Add(scroll);
            body.Add(bar);
            var p = preview.Preview;
            if (p == null || !report.CanApply)
            {
                scroll.Add(Text("無法套用：\n" + report, 13));
                footer.Add(MakeButton("回到外觀", () => Go(ReconstructionState.AwaitingLookReview)));
                return;
            }
            scroll.Add(Text("將建立：" + p.Summary().Split('\n')[0], 13));
            var substituted = report.Issues.Where(i => i.Code == SceneValidationReport.Substituted || i.Code == DraftConverter.Approximate).Select(i => i.Message).ToList();
            var ignored = Draft.items.Where(i => i.Ignored).Select(i => i.draftId).ToList();
            var warnings = report.Issues.Where(i => i.Severity == SceneIssueSeverity.Warning).Select(i => i.Message).ToList();
            if (substituted.Count > 0) scroll.Add(Text("替代：" + string.Join("；", substituted), 12, 0.8f));
            if (ignored.Count > 0) scroll.Add(Text("忽略：" + string.Join("、", ignored), 12, 0.8f));
            if (warnings.Count > 0) scroll.Add(Text("警告：" + string.Join("；", warnings), 12, 0.8f));
            var current = save.Tanks.FirstOrDefault(t => t.id == save.TankId)?.name ?? "目前的魚缸";
            scroll.Add(Text($"「取代目前的魚缸」會取代「{current}」的內容（可以還原）；「建立為新的魚缸」不影響目前的魚缸。", 12, 0.7f));
            footer.Add(MakeButton("回到外觀", () => Go(ReconstructionState.AwaitingLookReview)));
            footer.Add(MakeButton("建立為新的魚缸", () => Commit(false)));
            footer.Add(MakeButton("取代目前的魚缸", () => Commit(true), true));
        }

        private SceneRestorePoint appliedRestore;
        private string commitError;

        private void Commit(bool replace)
        {
            LeaveScreen();
            if (preview.Commit(replace, "照片重建 " + System.DateTime.Now.ToString("MM-dd HH:mm"), out appliedRestore, out commitError))
            {
                ReconstructionMetrics.Log(sessionId, replace ? "applied-replace" : "applied-new-tank");
                flow.TryTransition(ReconstructionState.Applied);
                ReleaseTemporaryPhoto();
            }
            else
            {
                ReconstructionMetrics.Log(sessionId, "apply-failed");
                flow.TryTransition(ReconstructionState.Failed);
            }
            Render();
            if (flow.State == ReconstructionState.Failed) body.Add(Text("套用失敗，目前的魚缸沒有改變：" + commitError, 14));
        }

        /// <summary>流程結束後不保留照片：只留下草稿的修訂（不含影像）。</summary>
        private void ReleaseTemporaryPhoto() => photo = null;

        private void RenderApplied()
        {
            title.text = "已套用";
            body.Add(new VisualElement { style = { flexGrow = 1 }, pickingMode = PickingMode.Ignore });
            footer.Add(Text("像不像你的魚缸？", 13));
            for (var score = 1; score <= 5; score++)
            {
                var s = score;
                footer.Add(MakeButton(score + (rating == score ? " ✓" : string.Empty), () =>
                {
                    rating = s;
                    ReconstructionMetrics.Log(sessionId, "rating", rating: s);
                    Render();
                }));
            }
            if (appliedRestore != null)
                footer.Add(MakeButton("還原到套用前", () =>
                {
                    SceneImporter.Restore(appliedRestore, save);
                    ReconstructionMetrics.Log(sessionId, "restored");
                    appliedRestore = null;
                    Render();
                }));
            footer.Add(MakeButton("完成", Close, true));
        }
    }
}
