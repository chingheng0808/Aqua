using System;
using System.Collections.Generic;

namespace Aquarium.Reconstruction
{
    /// <summary>照片重建流程的狀態（階段 9 文件）。</summary>
    public enum ReconstructionState
    {
        Calibrating,
        Recognizing,
        AwaitingInventoryReview,
        AwaitingPlacementReview,
        AwaitingLookReview,
        ReadyForPreview,
        Applied,
        Failed,
        Cancelled,
    }

    /// <summary>
    /// 照片重建流程的狀態機（AQ-169）：合法的轉移寫成表格，介面只能經由這裡切換畫面。
    /// 流程本身不碰目前的魚缸：只有 ReadyForPreview → Applied 由呼叫端在套用成功後標記，任何失敗或取消都不會修改魚缸。
    /// 失敗與取消可以回到照片畫面（保留尺寸、四角與已有的修訂）。
    /// </summary>
    public sealed class PhotoReconstructionFlow
    {
        private static readonly Dictionary<ReconstructionState, ReconstructionState[]> Transitions = new Dictionary<ReconstructionState, ReconstructionState[]>
        {
            [ReconstructionState.Calibrating] = new[] { ReconstructionState.Recognizing, ReconstructionState.Cancelled },
            [ReconstructionState.Recognizing] = new[] { ReconstructionState.AwaitingInventoryReview, ReconstructionState.Failed, ReconstructionState.Cancelled },
            [ReconstructionState.AwaitingInventoryReview] = new[] { ReconstructionState.AwaitingPlacementReview, ReconstructionState.Calibrating, ReconstructionState.Recognizing, ReconstructionState.Cancelled },
            [ReconstructionState.AwaitingPlacementReview] = new[] { ReconstructionState.AwaitingLookReview, ReconstructionState.AwaitingInventoryReview, ReconstructionState.Cancelled },
            [ReconstructionState.AwaitingLookReview] = new[] { ReconstructionState.ReadyForPreview, ReconstructionState.AwaitingPlacementReview, ReconstructionState.Cancelled },
            [ReconstructionState.ReadyForPreview] = new[] { ReconstructionState.Applied, ReconstructionState.AwaitingLookReview, ReconstructionState.Failed, ReconstructionState.Cancelled },
            [ReconstructionState.Applied] = Array.Empty<ReconstructionState>(),
            [ReconstructionState.Failed] = new[] { ReconstructionState.Calibrating, ReconstructionState.Recognizing, ReconstructionState.Cancelled },
            [ReconstructionState.Cancelled] = new[] { ReconstructionState.Calibrating },
        };

        public ReconstructionState State { get; private set; } = ReconstructionState.Calibrating;
        /// <summary>辨識成功後的草稿（返回或重新辨識時保留玩家的修訂）。</summary>
        public SceneDraft Draft { get; private set; }
        public RecognitionResponse LastFailure { get; private set; }
        /// <summary>這次辨識失敗後已經重試過（502／504 只能在玩家同意後重試一次）。</summary>
        public bool Retried { get; private set; }

        public event Action<ReconstructionState, ReconstructionState> Changed;

        public static bool CanTransition(ReconstructionState from, ReconstructionState to) =>
            Transitions.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

        public bool TryTransition(ReconstructionState to)
        {
            if (!CanTransition(State, to)) return false;
            var from = State;
            State = to;
            Changed?.Invoke(from, to);
            return true;
        }

        /// <summary>送出辨識（照片畫面或重試）。</summary>
        public bool BeginRecognition(bool isRetry = false)
        {
            if (isRetry && (State != ReconstructionState.Failed || Retried || LastFailure == null || !LastFailure.CanRetry)) return false;
            if (!TryTransition(ReconstructionState.Recognizing)) return false;
            Retried = isRetry;
            return true;
        }

        /// <summary>
        /// 辨識的結果：成功時進入清單確認。重新辨識時以 draftId 與邊界框重疊度保留舊的修訂（AQ-165 使用 Merge）。
        /// </summary>
        public bool Complete(RecognitionResponse response)
        {
            if (State != ReconstructionState.Recognizing || response == null) return false;
            if (response.Succeeded)
            {
                Draft = Draft != null ? SceneDraftMerge.Merge(Draft, response.Draft) : response.Draft;
                LastFailure = null;
                return TryTransition(ReconstructionState.AwaitingInventoryReview);
            }
            LastFailure = response;
            return TryTransition(response.Kind == RecognitionFailure.Cancelled ? ReconstructionState.Cancelled : ReconstructionState.Failed);
        }

        public bool Cancel() => TryTransition(ReconstructionState.Cancelled);

        /// <summary>回到照片畫面（失敗、取消、或從清單確認返回）。</summary>
        public bool BackToCalibration()
        {
            if (!TryTransition(ReconstructionState.Calibrating)) return false;
            Retried = false;
            return true;
        }
    }

    /// <summary>重新辨識時保留玩家的修訂：以 draftId 對應，沒有時以邊界框重疊度（IoU ≥ 0.5）與種類對應。</summary>
    public static class SceneDraftMerge
    {
        public static SceneDraft Merge(SceneDraft previous, SceneDraft next)
        {
            foreach (var item in next.items)
            {
                SceneDraft.Item match = null;
                var best = 0.5f;
                foreach (var old in previous.items)
                {
                    if (old.kind != item.kind || old.review.status == SceneDraft.ReviewStatus.Pending) continue;
                    if (old.draftId == item.draftId && Iou(old.box01, item.box01) > 0.2f)
                    {
                        match = old;
                        break;
                    }
                    var iou = Iou(old.box01, item.box01);
                    if (iou >= best)
                    {
                        best = iou;
                        match = old;
                    }
                }
                if (match != null) item.review = match.review;
            }
            next.substrateReview = previous.substrateReview;
            next.lookReview = previous.lookReview;
            next.revision = previous.revision + 1;
            return next;
        }

        public static float Iou(UnityEngine.Rect a, UnityEngine.Rect b)
        {
            var w = Math.Max(0f, Math.Min(a.xMax, b.xMax) - Math.Max(a.xMin, b.xMin));
            var h = Math.Max(0f, Math.Min(a.yMax, b.yMax) - Math.Max(a.yMin, b.yMin));
            var inter = w * h;
            var union = a.width * a.height + b.width * b.height - inter;
            return union > 0f ? inter / union : 0f;
        }
    }
}
