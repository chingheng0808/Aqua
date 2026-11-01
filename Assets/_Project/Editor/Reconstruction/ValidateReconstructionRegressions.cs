using System;
using System.IO;
using System.Reflection;
using Aquarium.Reconstruction;
using Aquarium.Reconstruction.UI;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>AQ-172、173：真實 UI 方法的關閉、返回清單、重送與過期回應驗證，使用獨立測試缸。</summary>
    public static class ValidateReconstructionRegressions
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

        private sealed class PendingTransport : IRecognitionTransport
        {
            public int Calls;
            public Func<bool> Cancelled;
            public readonly AwaitableCompletionSource<RecognitionResponse> Completion = new AwaitableCompletionSource<RecognitionResponse>();
            public Awaitable<RecognitionResponse> SendAsync(RecognitionRequest request, Func<bool> cancelled)
            {
                Calls++;
                Cancelled = cancelled;
                return Completion.Awaitable;
            }
        }

        [MenuItem("Aquarium/Validation/Validate Reconstruction Regressions")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var root = Path.Combine(Path.GetTempPath(), "aq172-" + Guid.NewGuid().ToString("N"));
            var previousRoot = SaveSlots.RootOverride;
            var ambient = RenderSettings.ambientLight;
            var probe = RenderSettings.ambientProbe;
            var metrics = ReconstructionMetrics.FilePath;
            var metricLines = File.Exists(metrics) ? File.ReadAllLines(metrics) : Array.Empty<string>();
            ValidateSceneImport.ImportRig rig = null;
            GameObject go = null;
            ScenePreviewSession session = null;
            try
            {
                SaveSlots.RootOverride = root;
                rig = new ValidateSceneImport.ImportRig(new Vector3(2400f, 50f, 2400f));
                var save = rig.Rig.Save;
                save.CapturePristine();
                var before = Normalize(save.Capture());
                var draft = SceneDraft.FromJson(File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/draft-example.json"));
                var flow = NewFlow(draft);
                session = new ScenePreviewSession(save);
                go = new GameObject("__AQ172UI") { hideFlags = HideFlags.HideAndDontSave };
                var ui = go.AddComponent<PhotoReconstructionUI>();
                ui.Configure(save, null, null, null);
                void Set(string field, object value) => typeof(PhotoReconstructionUI).GetField(field, Flags).SetValue(ui, value);
                void Call(string method, params object[] args) => typeof(PhotoReconstructionUI).GetMethod(method, Flags).Invoke(ui, args);
                Set("flow", flow);
                Set("preview", session);
                Set("overlay", new VisualElement());
                Set("body", new VisualElement());
                Set("footer", new VisualElement());
                Set("title", new Label());
                Set("steps", new Label());
                Set("sessionId", "aq172-regression");
                Set("<IsOpen>k__BackingField", true);
                flow.TryTransition(ReconstructionState.AwaitingPlacementReview);
                Call("ShowPreview");
                Require(session.Active && save.SavingSuspended, "測試預覽應先啟動");
                Set("pendingPreview", 0.00001f);
                Call("Go", ReconstructionState.AwaitingInventoryReview);
                Call("Update");
                Require(!session.Active && !save.SavingSuspended && Normalize(save.Capture()) == before, "返回清單後延遲預覽仍執行");
                flow.TryTransition(ReconstructionState.AwaitingPlacementReview);
                Call("ShowPreview");
                Set("pendingPreview", 0.00001f);
                Call("Close");
                Call("Update");
                Require(!ui.IsOpen && !session.Active && !save.SavingSuspended && Normalize(save.Capture()) == before, "關閉後延遲預覽仍執行");
                Debug.Log("[AQ-172] 快速關閉與返回清單後延遲更新不改變魚缸，預覽解除、存檔恢復，驗證通過");

                // 從清單啟動辨識，由可控制完成時機的 transport 驗證真正送出請求。
                flow = NewFlow(draft);
                Set("flow", flow);
                Set("<IsOpen>k__BackingField", true);
                Set("photo", new PhotoPreparation.Result { Jpeg = new byte[] { 1 }, Width = 100, Height = 100 });
                var first = new PendingTransport();
                ui.RecognitionTransportOverride = first;
                Call("Recognize");
                Require(first.Calls == 1 && flow.State == ReconstructionState.Recognizing, "清單重新辨識沒有送出一次請求");
                // 先取消，再啟動第二次；第一個回應最後才到，不得結束第二次。
                Call("Close");
                Require(first.Cancelled(), "關閉後舊請求沒有收到取消");
                var second = new PendingTransport();
                flow = NewFlow(draft);
                Set("flow", flow);
                Set("<IsOpen>k__BackingField", true);
                Set("photo", new PhotoPreparation.Result { Jpeg = new byte[] { 1 }, Width = 100, Height = 100 });
                ui.RecognitionTransportOverride = second;
                Call("Recognize");
                first.Completion.SetResult(new RecognitionResponse { Status = 200, Draft = draft });
                Require(second.Calls == 1 && flow.State == ReconstructionState.Recognizing, "舊回應影響新一輪辨識");
                // 取消結果走既有回復流程，不寫入正式草稿。
                second.Completion.SetResult(new RecognitionResponse { Kind = RecognitionFailure.Cancelled });
                Require(flow.State == ReconstructionState.Cancelled, "第二個回應沒有交給自己的流程");
                Call("Close");
                Debug.Log("[AQ-173] 清單重新辨識送出一次請求；關閉後舊回應不影響新流程，驗證通過");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                session?.Cancel();
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                rig?.Dispose();
                SaveSlots.RootOverride = previousRoot;
                if (Directory.Exists(root)) Directory.Delete(root, true);
                if (File.Exists(metrics)) File.WriteAllLines(metrics, metricLines);
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientProbe = probe;
            }
        }

        private static PhotoReconstructionFlow NewFlow(SceneDraft draft)
        {
            var flow = new PhotoReconstructionFlow();
            flow.BeginRecognition();
            flow.Complete(new RecognitionResponse { Status = 200, Draft = draft });
            return flow;
        }

        private static string Normalize(GameSaveData data)
        {
            data.savedAt = string.Empty;
            if (data.layout != null) data.layout.savedAt = string.Empty;
            return JsonUtility.ToJson(data);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-172/173] " + message);
        }
    }
}
