using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aquarium.Reconstruction.UI
{
    /// <summary>照片與缸角（AQ-164）、辨識中與失敗（AQ-169）。</summary>
    public sealed partial class PhotoReconstructionUI
    {
        private const string ConsentKey = "aq.reconstruction.consent";
        private const float HandleRadius = 16f;

        // 常見規格（外部尺寸，cm）：內部尺寸扣掉玻璃。
        private static readonly Vector3[] Presets = { new Vector3(30, 18, 20), new Vector3(45, 27, 30), new Vector3(60, 30, 36), new Vector3(90, 45, 45), new Vector3(120, 50, 50) };

        private const string ConsentText =
            "照片會傳送給 Google 的 Gemini API（付費方案）處理，用來辨識魚、水草、石頭、沉木與底床並估計燈光水色；你的照片不會被用來訓練 Google 的產品。\n" +
            "我們不保存你的照片：只在處理時存在伺服器的記憶體中，回傳結果後立即丟棄。上傳前會移除照片的中繼資料（EXIF，包括 GPS 位置與拍攝時間），並縮小到長邊 2048 像素。\n" +
            "每天有使用次數上限。辨識結果只是建議，你可以修改所有項目。";

        private const string GuideText =
            "正對前玻璃拍攝、四個角都入鏡；開缸燈、關室內燈、不要用閃光燈；避免玻璃上的反光與倒影；擦乾淨前玻璃再拍。";

        private PhotoPreparation.Result photo;
        private Texture2D photoTexture;
        private Texture2D rectifiedTexture;
        private Vector2[] corners = new Vector2[4];
        private Vector3 innerSizeCm = new Vector3(88.4f, 44.2f, 43.4f);
        private float waterLevel = 0.92f;
        private bool cancelRequested;
        // 每次啟動或取消都更換代號，舊請求的回應不能影響新一輪辨識（AQ-173）。
        private int recognitionGeneration;
        internal IRecognitionTransport RecognitionTransportOverride { get; set; }
        private string photoMessage = string.Empty;

        private void ResetCalibration()
        {
            ReleasePhoto();
            corners = new Vector2[4];
            waterLevel = 0.92f;
            photoMessage = string.Empty;
        }

        private void ReleasePhoto()
        {
            if (photoTexture != null) Destroy(photoTexture);
            if (rectifiedTexture != null) Destroy(rectifiedTexture);
            photoTexture = rectifiedTexture = null;
            photo = null;
        }

        private void RenderCalibration()
        {
            title.text = service != null && service.UseMock ? "照片重建 · 範例預覽" : "照片重建 · AI 辨識";
            var left = Column(64f);
            var right = Column(36f);
            body.Add(left);
            body.Add(right);

            if (photoTexture == null)
                left.Add(Text("選擇一張魚缸的正面照片（JPG、JPEG、PNG、HEIC、HEIF、TIF 或 TIFF），會自動處理方向與格式。", 15));
            else
            {
                FittedImage(photoTexture, left, out var content);
                content.Add(CornerEditor(content));
            }

            right.Add(MakeButton(photoTexture == null ? "選擇照片…" : "換一張照片…", PickPhoto, photoTexture == null));
            if (service != null && service.UseMock)
                right.Add(Text("目前是範例預覽，不會分析你的照片；後續內容來自固定範例。", 14));
            right.Add(Text("拍攝引導：" + GuideText, 12, 0.75f));
            right.Add(Text("缸體內部尺寸（cm）", 14));
            var presetNames = new List<string> { "自訂" };
            foreach (var p in Presets) presetNames.Add($"{p.x:0}×{p.y:0}×{p.z:0}（外部）");
            var presets = new DropdownField("常見規格", presetNames, 0);
            presets.RegisterValueChangedCallback(e =>
            {
                var index = presetNames.IndexOf(e.newValue) - 1;
                if (index < 0) return;
                innerSizeCm = new Vector3(Presets[index].x - 1.6f, Presets[index].y - 0.8f, Presets[index].z - 1.6f);
                Render();
            });
            right.Add(presets);
            right.Add(SizeField("寬", 0));
            right.Add(SizeField("高", 1));
            right.Add(SizeField("深", 2));
            right.Add(Text($"水位：缸高的 {waterLevel * 100f:F0}%（拖曳照片上的藍線）", 12, 0.75f));

            var consent = new Toggle("我已閱讀並同意以下說明") { value = PlayerPrefs.GetInt(ConsentKey, 0) == 1 };
            consent.RegisterValueChangedCallback(e =>
            {
                PlayerPrefs.SetInt(ConsentKey, e.newValue ? 1 : 0);
                Render();
            });
            right.Add(consent);
            right.Add(Text(ConsentText, 11, 0.7f));

            var problem = photoTexture == null ? "還沒有選擇照片"
                : PhotoPreparation.Check(corners, photo.Width, photo.Height, innerSizeCm / 100f) ?? (consent.value ? null : "請先同意說明");
            if (!string.IsNullOrEmpty(photoMessage)) footer.Add(Text(photoMessage, 12, 0.8f));
            if (problem != null) footer.Add(Text(problem, 12, 0.8f));
            var start = MakeButton("開始辨識", Recognize, true);
            start.SetEnabled(problem == null);
            footer.Add(start);
            if (flow.Draft != null)
            {
                // 回到照片畫面時保留草稿與修訂：可以直接回到清單而不重新辨識。
                var back = MakeButton("回到清單（不重新辨識）", () =>
                {
                    if (flow.State == ReconstructionState.Cancelled) flow.BackToCalibration();
                    flow.BeginRecognition();
                    flow.Complete(new RecognitionResponse { Status = 200, Draft = flow.Draft });
                    Render();
                });
                footer.Add(back);
            }
        }

        private VisualElement SizeField(string label, int axis)
        {
            var field = new FloatField(label) { value = Mathf.Round(innerSizeCm[axis] * 10f) / 10f };
            field.RegisterValueChangedCallback(e =>
            {
                innerSizeCm[axis] = Mathf.Clamp(e.newValue, 10f, 200f);
            });
            field.RegisterCallback<FocusOutEvent>(_ => Render());
            return field;
        }

        /// <summary>四角與水位線：拖曳控制點（照片像素，y 向下）。</summary>
        private VisualElement CornerEditor(VisualElement content)
        {
            var layer = new VisualElement { style = { position = Position.Absolute, left = 0, right = 0, top = 0, bottom = 0 } };
            var dragging = -1;
            Vector2 ToLocal(Vector2 px) => new Vector2(px.x / photo.Width * content.layout.width, px.y / photo.Height * content.layout.height);
            Vector2 ToPhoto(Vector2 local) => new Vector2(Mathf.Clamp(local.x / content.layout.width * photo.Width, 0, photo.Width), Mathf.Clamp(local.y / content.layout.height * photo.Height, 0, photo.Height));
            layer.generateVisualContent += context =>
            {
                if (photo == null || content.layout.width <= 0) return;
                var painter = context.painter2D;
                painter.lineWidth = 2f;
                painter.strokeColor = Homography.IsConvexQuad(corners) ? Accent : Color.red;
                painter.BeginPath();
                painter.MoveTo(ToLocal(corners[0]));
                for (var i = 1; i < 4; i++) painter.LineTo(ToLocal(corners[i]));
                painter.ClosePath();
                painter.Stroke();
                painter.strokeColor = new Color(0.35f, 0.65f, 1f);
                painter.BeginPath();
                painter.MoveTo(ToLocal(PhotoPreparation.WaterPoint(corners, waterLevel, false)));
                painter.LineTo(ToLocal(PhotoPreparation.WaterPoint(corners, waterLevel, true)));
                painter.Stroke();
                painter.fillColor = Color.yellow;
                foreach (var c in corners)
                {
                    painter.BeginPath();
                    painter.Arc(ToLocal(c), 7f, 0f, 360f);
                    painter.Fill();
                }
                painter.fillColor = new Color(0.35f, 0.65f, 1f);
                painter.BeginPath();
                painter.Arc((ToLocal(PhotoPreparation.WaterPoint(corners, waterLevel, false)) + ToLocal(PhotoPreparation.WaterPoint(corners, waterLevel, true))) * 0.5f, 7f, 0f, 360f);
                painter.Fill();
            };
            layer.RegisterCallback<PointerDownEvent>(e =>
            {
                var local = (Vector2)e.localPosition;
                dragging = -1;
                for (var i = 0; i < 4; i++)
                    if (Vector2.Distance(ToLocal(corners[i]), local) <= HandleRadius) dragging = i;
                var mid = (ToLocal(PhotoPreparation.WaterPoint(corners, waterLevel, false)) + ToLocal(PhotoPreparation.WaterPoint(corners, waterLevel, true))) * 0.5f;
                if (dragging < 0 && Vector2.Distance(mid, local) <= HandleRadius) dragging = 4;
                if (dragging >= 0) layer.CapturePointer(e.pointerId);
            });
            layer.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (dragging < 0) return;
                var local = (Vector2)e.localPosition;
                if (dragging < 4) corners[dragging] = ToPhoto(local);
                else
                {
                    var bottom = (ToLocal(corners[2]) + ToLocal(corners[3])) * 0.5f;
                    var top = (ToLocal(corners[0]) + ToLocal(corners[1])) * 0.5f;
                    waterLevel = Mathf.Clamp(Mathf.InverseLerp(bottom.y, top.y, local.y), 0.3f, 1f);
                }
                layer.MarkDirtyRepaint();
            });
            layer.RegisterCallback<PointerUpEvent>(e =>
            {
                if (dragging < 0) return;
                dragging = -1;
                layer.ReleasePointer(e.pointerId);
                Render();
            });
            return layer;
        }

        private void PickPhoto()
        {
            var path = OpenFileDialog();
            if (string.IsNullOrEmpty(path)) return;
            LoadPhoto(path);
            Render();
        }

        /// <summary>讀取並處理照片（旋正、縮圖、去除 EXIF），四角預設為照片內縮 10%。</summary>
        public bool LoadPhoto(string path)
        {
            ReleasePhoto();
            try
            {
                photo = PhotoPreparation.Prepare(File.ReadAllBytes(path));
            }
            catch (System.Exception exception) when (exception is IOException || exception is System.UnauthorizedAccessException)
            {
                photoMessage = "無法讀取照片：" + exception.Message;
                return false;
            }
            if (photo == null)
            {
                photoMessage = "無法解碼這張照片。請確認檔案完整，並使用 JPG、JPEG、PNG、HEIC、HEIF、TIF 或 TIFF 格式。";
                return false;
            }
            photoTexture = new Texture2D(2, 2);
            photoTexture.LoadImage(photo.Jpeg);
            corners = new[]
            {
                new Vector2(photo.Width * 0.1f, photo.Height * 0.1f), new Vector2(photo.Width * 0.9f, photo.Height * 0.1f),
                new Vector2(photo.Width * 0.9f, photo.Height * 0.9f), new Vector2(photo.Width * 0.1f, photo.Height * 0.9f),
            };
            photoMessage = photo.HadExif ? "已移除照片的中繼資料（EXIF）" : string.Empty;
            return true;
        }

        private static string OpenFileDialog()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorUtility.OpenFilePanelWithFilters("選擇魚缸照片", System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyPictures),
                new[] { "照片", "jpg,jpeg,png,heic,heif,tif,tiff", "所有檔案", "*" });
#else
            // macOS 建置版：以系統的選檔視窗（osascript），不需要額外套件。
            try
            {
                var start = new ProcessStartInfo("/usr/bin/osascript")
                {
                    RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
                };
                start.ArgumentList.Add("-e");
                start.ArgumentList.Add("POSIX path of (choose file of type {\"public.image\"} with prompt \"選擇魚缸照片（JPG、PNG、HEIC、TIFF）\")");
                using var process = Process.Start(start);
                var output = process?.StandardOutput.ReadToEnd().Trim();
                process?.WaitForExit();
                return process != null && process.ExitCode == 0 ? output : null;
            }
            catch (System.Exception)
            {
                return null;
            }
#endif
        }

        // ------------------------------------------------------------------
        // 辨識中與失敗（AQ-169）
        // ------------------------------------------------------------------

        private async void Recognize()
        {
            if (photo == null || save == null || (service == null && RecognitionTransportOverride == null)) return;
            var catalog = save.RecognitionCatalog;
            var request = new RecognitionRequest
            {
                PhotoJpeg = photo.Jpeg,
                InnerSizeM = innerSizeCm / 100f,
                FrontCornersPx = (Vector2[])corners.Clone(),
                WaterLevel01 = waterLevel,
                CatalogVersion = catalog != null ? catalog.CatalogVersion : string.Empty,
                ClientVersion = Application.version,
            };
            if (flow.State == ReconstructionState.Cancelled) flow.BackToCalibration();
            var retry = flow.State == ReconstructionState.Failed;
            if (!flow.BeginRecognition(retry)) return;
            var generation = ++recognitionGeneration;
            var requestFlow = flow;
            cancelRequested = false;
            Render();
            var response = await (RecognitionTransportOverride ?? service.CreateTransport()).SendAsync(request,
                () => cancelRequested || generation != recognitionGeneration);
            if (!IsOpen || generation != recognitionGeneration || flow != requestFlow || flow.State != ReconstructionState.Recognizing) return;
            if (flow.Complete(response) && response.Succeeded)
            {
                PrepareRectified(response.RectifiedPreviewJpeg);
                DraftStore.Save(flow.Draft);
            }
            Render();
        }

        /// <summary>校正預覽：服務回傳的預覽圖，mock 時以本機透視轉換產生。</summary>
        private void PrepareRectified(byte[] jpeg)
        {
            if (rectifiedTexture != null) Destroy(rectifiedTexture);
            rectifiedTexture = null;
            if (jpeg != null && jpeg.Length > 0)
            {
                rectifiedTexture = new Texture2D(2, 2);
                if (rectifiedTexture.LoadImage(jpeg)) return;
            }
            if (photoTexture == null || !Homography.IsConvexQuad(corners)) return;
            const int width = 1024;
            var height = Mathf.Clamp(Mathf.RoundToInt(width * innerSizeCm.y / Mathf.Max(1f, innerSizeCm.x)), 128, 1024);
            rectifiedTexture = Homography.Rectify(photoTexture, corners, width, height);
        }

        private void RenderRecognizing()
        {
            title.text = "辨識中";
            var column = Column(100f);
            column.style.alignItems = Align.Center;
            column.style.justifyContent = Justify.Center;
            body.Add(column);
            // 不顯示虛假的百分比，只說明目前的步驟。
            column.Add(Text(service != null && service.UseMock
                ? "正在載入範例結果，這個模式不會分析照片。"
                : "已上傳照片，等待 AI 辨識魚與造景、估計燈光水色並驗證結果…", 16));
            column.Add(Text("通常需要 10–60 秒。", 13, 0.7f));
            footer.Add(MakeButton("取消", () =>
            {
                cancelRequested = true;
                recognitionGeneration++;
                flow.Complete(new RecognitionResponse { Kind = RecognitionFailure.Cancelled });
                flow.BackToCalibration();
                Render();
            }));
        }

        private void RenderFailure()
        {
            title.text = "辨識失敗";
            var column = Column(100f);
            body.Add(column);
            var failure = flow.LastFailure;
            column.Add(Text(failure != null ? failure.Explanation : "發生未知的錯誤。", 16));
            if (failure != null && !string.IsNullOrEmpty(failure.ErrorCode)) column.Add(Text("代碼：" + failure.ErrorCode, 12, 0.6f));
            column.Add(Text("目前的魚缸沒有任何改變。", 13, 0.75f));
            footer.Add(MakeButton("回到照片畫面", () =>
            {
                flow.BackToCalibration();
                Render();
            }));
            if (failure != null && failure.CanRetry && !flow.Retried) footer.Add(MakeButton("再試一次", Recognize, true));
        }
    }
}
