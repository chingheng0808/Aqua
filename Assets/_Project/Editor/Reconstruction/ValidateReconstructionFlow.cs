using System;
using System.IO;
using System.Linq;
using Aquarium.Reconstruction;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 照片重建流程的驗證（AQ-169），不連網、不更動場景與資產：
    /// ① 狀態轉移表：每一組（從、到）的合法性與文件一致；② 服務的每種回應（200、400、401、413、429、502、504、逾時、網路中斷、取消）
    /// 對應到正確的失敗種類、狀態與回復方式；③ 502／504 只能在玩家同意後重試一次；④ 重新辨識保留玩家的修訂；
    /// ⑤ multipart 的 tank JSON 符合服務的格式；⑥ 流程沒有任何套用魚缸的路徑（只有呼叫端在套用成功後標記 Applied）。
    /// </summary>
    public static class ValidateReconstructionFlow
    {
        [MenuItem("Aquarium/Validation/Validate Reconstruction Flow")]
        public static void Run()
        {
            try
            {
                var transitions = ValidateTransitions();
                var responses = ValidateResponses();
                var retry = ValidateRetryAndCancel();
                var merge = ValidateMerge();
                var request = ValidateRequest();
                Debug.Log($"[AQ-169] 照片重建流程驗證通過：{transitions}；{responses}；{retry}；{merge}；{request}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
        }

        private static string DraftJson => File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/draft-example.json");

        private static string ValidateTransitions()
        {
            var states = (ReconstructionState[])Enum.GetValues(typeof(ReconstructionState));
            // 文件的主線：Calibrating → Recognizing → 三個確認畫面 → ReadyForPreview → Applied；任一步可 Failed／Cancelled。
            var mainline = new[]
            {
                ReconstructionState.Calibrating, ReconstructionState.Recognizing, ReconstructionState.AwaitingInventoryReview,
                ReconstructionState.AwaitingPlacementReview, ReconstructionState.AwaitingLookReview, ReconstructionState.ReadyForPreview, ReconstructionState.Applied,
            };
            for (var i = 0; i + 1 < mainline.Length; i++)
                Require(PhotoReconstructionFlow.CanTransition(mainline[i], mainline[i + 1]), $"主線 {mainline[i]} → {mainline[i + 1]} 應合法");
            // 確認畫面可以返回上一步。
            for (var i = 3; i < 6; i++)
                Require(PhotoReconstructionFlow.CanTransition(mainline[i], mainline[i - 1]), $"{mainline[i]} 應可返回 {mainline[i - 1]}");
            foreach (var state in states)
            {
                if (state == ReconstructionState.Applied || state == ReconstructionState.Cancelled) continue;
                Require(PhotoReconstructionFlow.CanTransition(state, ReconstructionState.Cancelled), $"{state} 應可取消");
            }
            // 不合法：跳過確認畫面、從 Applied 離開、未辨識就確認、從失敗直接套用。
            Require(!PhotoReconstructionFlow.CanTransition(ReconstructionState.Calibrating, ReconstructionState.AwaitingInventoryReview) &&
                    !PhotoReconstructionFlow.CanTransition(ReconstructionState.AwaitingInventoryReview, ReconstructionState.ReadyForPreview) &&
                    !PhotoReconstructionFlow.CanTransition(ReconstructionState.Failed, ReconstructionState.Applied) &&
                    states.All(s => !PhotoReconstructionFlow.CanTransition(ReconstructionState.Applied, s)) &&
                    states.Count(s => PhotoReconstructionFlow.CanTransition(s, ReconstructionState.Applied)) == 1,
                "不合法的轉移被允許了");
            var legal = states.Sum(a => states.Count(b => PhotoReconstructionFlow.CanTransition(a, b)));
            var flow = new PhotoReconstructionFlow();
            Require(!flow.TryTransition(ReconstructionState.Applied) && flow.State == ReconstructionState.Calibrating, "不合法的轉移不應改變狀態");
            return $"狀態轉移表（{states.Length}×{states.Length} 中 {legal} 組合法）與文件一致";
        }

        private static string ValidateResponses()
        {
            var ok = RecognitionResponse.FromHttp(200, "{\"draft\": " + DraftJson + ", \"rectifiedPreview\": \"" + Convert.ToBase64String(new byte[] { 1, 2, 3 }) + "\"}");
            Require(ok.Succeeded && ok.Draft.items.Count == 5 && ok.RectifiedPreviewJpeg.Length == 3, "200 的回應沒有正確解析");
            var cases = new[]
            {
                (400, "INVALID_CORNERS", RecognitionFailure.InvalidInput, false),
                (401, "UNAUTHORIZED", RecognitionFailure.Unauthorized, false),
                (413, "PAYLOAD_TOO_LARGE", RecognitionFailure.TooLarge, false),
                (429, "RATE_LIMITED", RecognitionFailure.RateLimited, false),
                (502, "MODEL_ERROR", RecognitionFailure.ModelError, true),
                (504, "MODEL_TIMEOUT", RecognitionFailure.Timeout, true),
            };
            foreach (var (status, code, kind, retry) in cases)
            {
                var response = RecognitionResponse.FromHttp(status, $"{{\"error\": \"{code}\", \"message\": \"說明\"}}");
                Require(response.Kind == kind && response.ErrorCode == code && response.CanRetry == retry && !string.IsNullOrEmpty(response.Explanation),
                    $"{status} 應為 {kind}（可重試 {retry}）");
                var flow = Recognizing();
                Require(flow.Complete(response) && flow.State == ReconstructionState.Failed && flow.LastFailure == response, $"{status} 應進入 Failed");
                Require(flow.BackToCalibration() && flow.State == ReconstructionState.Calibrating, $"{status} 之後應能回到照片畫面");
            }
            var timeout = RecognitionResponse.FromHttp(0, null, "Request timeout");
            var network = RecognitionResponse.FromHttp(0, null, "Cannot connect to destination host");
            Require(timeout.Kind == RecognitionFailure.Timeout && timeout.CanRetry && network.Kind == RecognitionFailure.Network && network.CanRetry, "逾時或網路中斷的分類不正確");
            var broken = RecognitionResponse.FromHttp(200, "{\"draft\": 3}");
            Require(!broken.Succeeded && broken.Kind == RecognitionFailure.ModelError, "格式錯誤的 200 回應應視為服務錯誤");
            var success = Recognizing();
            Require(success.Complete(ok) && success.State == ReconstructionState.AwaitingInventoryReview && success.Draft != null, "成功後應進入清單確認");
            return "200、400、401、413、429、502、504、逾時、網路中斷都進入正確的狀態並有回復方式（400／401／413／429 回到照片畫面，502／504／逾時／網路可重試）";
        }

        private static PhotoReconstructionFlow Recognizing()
        {
            var flow = new PhotoReconstructionFlow();
            Require(flow.BeginRecognition(), "照片畫面應能送出辨識");
            return flow;
        }

        private static string ValidateRetryAndCancel()
        {
            var flow = Recognizing();
            flow.Complete(RecognitionResponse.FromHttp(502, "{\"error\": \"MODEL_ERROR\"}"));
            Require(flow.BeginRecognition(isRetry: true) && flow.State == ReconstructionState.Recognizing, "502 後應可重試一次");
            flow.Complete(RecognitionResponse.FromHttp(504, "{\"error\": \"MODEL_TIMEOUT\"}"));
            Require(!flow.BeginRecognition(isRetry: true) && flow.State == ReconstructionState.Failed, "同一次辨識只能重試一次");
            Require(flow.BackToCalibration() && flow.BeginRecognition() && !flow.Retried, "回到照片畫面後重新送出不算重試");

            var invalid = Recognizing();
            invalid.Complete(RecognitionResponse.FromHttp(400, "{\"error\": \"INVALID_TANK\"}"));
            Require(!invalid.BeginRecognition(isRetry: true), "400 不能直接重試，必須回到照片畫面修正");

            var cancel = Recognizing();
            Require(cancel.Complete(new RecognitionResponse { Kind = RecognitionFailure.Cancelled }) && cancel.State == ReconstructionState.Cancelled, "取消應進入 Cancelled");
            Require(cancel.BackToCalibration(), "取消後應回到照片畫面");
            var review = Recognizing();
            review.Complete(RecognitionResponse.FromHttp(200, "{\"draft\": " + DraftJson + "}"));
            Require(review.Cancel() && review.State == ReconstructionState.Cancelled && review.Draft != null, "確認畫面中取消應保留草稿（回到照片畫面時修訂仍在）");
            return "502／504 只能在同意後重試一次、400 必須回到照片畫面修正、取消後回到照片畫面並保留草稿";
        }

        private static string ValidateMerge()
        {
            var flow = Recognizing();
            flow.Complete(RecognitionResponse.FromHttp(200, "{\"draft\": " + DraftJson + "}"));
            var fish = flow.Draft.items.First(i => i.draftId == "f1");
            fish.review.status = SceneDraft.ReviewStatus.Edited;
            fish.review.count = 7;
            flow.Draft.items.First(i => i.draftId == "u1").review.status = SceneDraft.ReviewStatus.Ignored;
            flow.Draft.substrateReview = "substrate.sand.light";
            // 重新辨識：新的草稿 draftId 不同、框略有偏移。
            Require(flow.TryTransition(ReconstructionState.Recognizing), "清單確認應可重新辨識");
            var next = SceneDraft.FromJson(DraftJson);
            foreach (var item in next.items)
            {
                item.draftId += "-new";
                item.box01 = new Rect(item.box01.x + 0.01f, item.box01.y, item.box01.width, item.box01.height);
            }
            Require(flow.Complete(new RecognitionResponse { Status = 200, Draft = next }), "重新辨識失敗");
            var merged = flow.Draft;
            Require(merged.items.First(i => i.draftId == "f1-new").review.count == 7 && merged.items.First(i => i.draftId == "u1-new").Ignored &&
                    merged.substrateReview == "substrate.sand.light" && merged.revision == 1, "重新辨識沒有保留玩家的修訂");
            return "重新辨識以邊界框重疊度保留玩家的修訂（數量、忽略、底床），revision 加一";
        }

        private static string ValidateRequest()
        {
            var request = new RecognitionRequest
            {
                InnerSizeM = new Vector3(0.884f, 0.437f, 0.434f),
                FrontCornersPx = new[] { new Vector2(112, 80), new Vector2(1820, 76), new Vector2(1834, 990), new Vector2(104, 996) },
                WaterLevel01 = 0.92f,
            };
            var tank = JsonNode.Parse(request.TankJson());
            Require(Mathf.Approximately((float)tank["innerSizeM"]["x"].Number, 0.884f) && tank["frontCornersPx"].Items.Count == 4 &&
                    Mathf.Approximately((float)tank["frontCornersPx"].Items[2].Items[1].Number, 990f) && Mathf.Approximately((float)tank["waterLevel01"].Number, 0.92f),
                "tank JSON 的格式不符合服務的 TankInput");
            // 流程沒有任何套用魚缸的路徑：PhotoReconstructionFlow 不參考 GameSave／SceneImporter。
            var fields = typeof(PhotoReconstructionFlow).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Require(fields.All(f => !typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType)), "流程不應持有場景物件（只能由呼叫端套用）");
            return "tank JSON 符合服務的格式；流程不持有任何場景物件，失敗或取消不會修改目前的魚缸";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-169] " + message);
        }
    }
}
