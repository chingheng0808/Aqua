using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Fish;
using Aquarium.Simulation;
using Aquarium.Viewing;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>一張相片拍攝當下的情境（AQ-130），挑戰依此判斷。</summary>
    [Serializable]
    public struct PhotoContext
    {
        public ViewMode mode;
        /// <summary>跟拍／微距的目標魚物種（FishProfile 名稱）與個體 ID；沒有目標時為空字串。</summary>
        public string targetSpecies;
        public string targetId;
        /// <summary>畫面中同一物種最多的條數（群游構圖用）。</summary>
        public int largestGroupInView;
        /// <summary>日夜時刻（0～24）。</summary>
        public float hour;
        /// <summary>水族箱總分（0～100）。</summary>
        public float rating;
    }

    /// <summary>相片索引的一筆（AQ-130），存在遊戲存檔中。</summary>
    [Serializable]
    public sealed class PhotoEntry
    {
        public string path;
        public string thumbnail;
        /// <summary>拍攝時間（UTC，ISO 8601）。</summary>
        public string takenAt;
        public double gameHours;
        public PhotoContext context;
        /// <summary>這張相片完成的挑戰 id。</summary>
        public List<string> challenges = new List<string>();
    }

    /// <summary>攝影挑戰（AQ-130）：條件為純運算，驗證直接呼叫。</summary>
    public static class PhotoChallenges
    {
        public readonly struct Challenge
        {
            public readonly string Id;
            public readonly string Title;
            public readonly string Description;
            public readonly int Reward;
            public readonly Func<PhotoContext, bool> Condition;

            public Challenge(string id, string title, string description, int reward, Func<PhotoContext, bool> condition)
            {
                Id = id;
                Title = title;
                Description = description;
                Reward = reward;
                Condition = condition;
            }
        }

        public const string NeonSpecies = "FishProfile_NeonTetra";
        public const int SchoolSize = 8;

        /// <summary>首批挑戰；id 是存檔的對應鍵，發布後不要改。</summary>
        public static readonly Challenge[] All =
        {
            new Challenge("photo.neon_closeup", "燈科魚特寫", "以微距或跟拍拍下一條燈科魚。", 150,
                c => (c.mode == ViewMode.Macro || c.mode == ViewMode.Follow) && c.targetSpecies == NeonSpecies),
            new Challenge("photo.school", "群游構圖", $"畫面中同時拍到至少 {SchoolSize} 條同種魚。", 200,
                c => c.largestGroupInView >= SchoolSize),
            new Challenge("photo.dusk", "日落與夜景", "在 17:30 之後或清晨 5 點前拍照。", 150,
                c => c.hour >= 17.5f || c.hour < 5f),
            new Challenge("photo.showcase", "健康水族箱全景", "以正面或作品構圖拍下總分 85 分以上的水族箱。", 300,
                c => (c.mode == ViewMode.Front || c.mode == ViewMode.Portrait) && c.rating >= 85f),
        };

        public static bool TryGet(string id, out Challenge challenge)
        {
            foreach (var item in All)
                if (item.Id == id)
                {
                    challenge = item;
                    return true;
                }
            challenge = default;
            return false;
        }
    }

    /// <summary>
    /// 相簿（AQ-130）：攝影模式每拍一張就登記索引（路徑、縮圖、拍攝時間、視角、目標魚、時刻、評分），
    /// 檢查攝影挑戰；每個挑戰第一次完成時發放一次獎勵並提示。索引與已完成的挑戰存在遊戲存檔中，檔案遺失的相片自動略過。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PhotoAlbum : MonoBehaviour
    {
        [SerializeField] private PhotoMode photoMode;
        [SerializeField] private AquariumGame game;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private AquariumRatingMonitor rating;
        [SerializeField] private FishSchool school;
        [SerializeField] private FishShotController shots;

        private readonly List<PhotoEntry> photos = new List<PhotoEntry>();
        private readonly HashSet<string> completed = new HashSet<string>();
        private bool subscribed;

        public IReadOnlyList<PhotoEntry> Photos => photos;
        public bool IsCompleted(string challengeId) => completed.Contains(challengeId);

        /// <summary>相片或挑戰改變時觸發（UI 更新、存檔）。</summary>
        public event Action Changed;

        /// <summary>登記了一張新相片（AQ-136 圖鑑記錄拍攝次數）。</summary>
        public event Action<PhotoEntry> Registered;

        public void Configure(PhotoMode mode, AquariumGame aquariumGame, WaterQuality waterQuality, AquariumRatingMonitor ratingMonitor,
            FishSchool fishSchool, FishShotController shotController)
        {
            photoMode = mode;
            game = aquariumGame;
            quality = waterQuality;
            rating = ratingMonitor;
            school = fishSchool;
            shots = shotController;
            Subscribe();
        }

        private void OnEnable() => Subscribe();

        private void OnDisable()
        {
            if (subscribed && photoMode != null) photoMode.PhotoTaken -= OnPhotoTaken;
            subscribed = false;
        }

        private void Subscribe()
        {
            if (subscribed || photoMode == null) return;
            photoMode.PhotoTaken += OnPhotoTaken;
            subscribed = true;
        }

        private void OnPhotoTaken(string path, string thumbnail, ViewMode mode) => Register(path, thumbnail, CaptureContext(mode));

        /// <summary>拍攝當下的情境：目標魚、畫面中最多的同種魚、時刻、評分。</summary>
        public PhotoContext CaptureContext(ViewMode mode)
        {
            var context = new PhotoContext { mode = mode, targetSpecies = string.Empty, targetId = string.Empty };
            if ((mode == ViewMode.Macro || mode == ViewMode.Follow) && shots != null && shots.Target != null &&
                shots.Target.TryGetComponent<FishAgent>(out var target) && target.Profile != null)
            {
                context.targetSpecies = target.Profile.name;
                context.targetId = target.EnsureId();
            }
            var dayCycle = FindAnyObjectByType<Lighting.AquariumDayCycle>();
            context.hour = dayCycle != null ? dayCycle.Hour : 12f;
            context.rating = rating != null ? rating.Refresh().Total : 0f;
            context.largestGroupInView = LargestGroupInView(Camera.main);
            return context;
        }

        /// <summary>畫面中同一物種最多的條數（魚中心在視野內、在攝影機前方）。</summary>
        public int LargestGroupInView(Camera camera)
        {
            if (school == null || camera == null) return 0;
            var counts = new Dictionary<FishProfile, int>();
            var best = 0;
            for (var i = 0; i < school.Count; i++)
            {
                var fish = school.FishAt(i);
                if (fish == null || !fish.TryGetComponent<FishAgent>(out var agent) || agent.Profile == null) continue;
                var viewport = camera.WorldToViewportPoint(fish.position);
                if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f) continue;
                counts.TryGetValue(agent.Profile, out var n);
                counts[agent.Profile] = ++n;
                best = Mathf.Max(best, n);
            }
            return best;
        }

        /// <summary>登記一張相片並檢查挑戰；第一次完成的挑戰發放獎勵（驗證直接呼叫）。回傳這張完成的挑戰數。</summary>
        public int Register(string path, string thumbnail, PhotoContext context)
        {
            var entry = new PhotoEntry
            {
                path = path,
                thumbnail = thumbnail,
                takenAt = DateTime.UtcNow.ToString("o"),
                gameHours = quality != null ? quality.ElapsedHours : 0.0,
                context = context,
            };
            foreach (var challenge in PhotoChallenges.All)
            {
                if (completed.Contains(challenge.Id) || !challenge.Condition(context)) continue;
                completed.Add(challenge.Id);
                entry.challenges.Add(challenge.Id);
                if (game != null)
                {
                    game.Wallet.Add(challenge.Reward);
                    game.Notify($"攝影挑戰完成：{challenge.Title}，獲得 {challenge.Reward} 元");
                }
            }
            photos.Add(entry);
            Registered?.Invoke(entry);
            Changed?.Invoke();
            return entry.challenges.Count;
        }

        /// <summary>刪除一張相片（含縮圖檔）；挑戰的完成狀態保留，不會因此能再領一次。</summary>
        public bool Delete(PhotoEntry entry)
        {
            if (entry == null || !photos.Remove(entry)) return false;
            TryDelete(entry.path);
            TryDelete(entry.thumbnail);
            Changed?.Invoke();
            return true;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch (IOException exception)
            {
                Debug.LogWarning($"[AQ-130] 無法刪除 {path}：{exception.Message}");
            }
        }

        /// <summary>移除檔案已經不存在的相片（例如玩家自己刪了資料夾），回傳移除的張數。</summary>
        public int PruneMissing()
        {
            var removed = photos.RemoveAll(entry => string.IsNullOrEmpty(entry.path) || !File.Exists(entry.path));
            if (removed > 0) Changed?.Invoke();
            return removed;
        }

        /// <summary>存檔用：相片索引與已完成挑戰的複本。</summary>
        public void Capture(List<PhotoEntry> photoIndex, List<string> challenges)
        {
            photoIndex.Clear();
            photoIndex.AddRange(photos);
            challenges.Clear();
            challenges.AddRange(completed);
            challenges.Sort(string.CompareOrdinal);
        }

        /// <summary>讀檔：以存檔取代索引與已完成的挑戰（不發放獎勵），檔案遺失的相片略過。</summary>
        public void Restore(List<PhotoEntry> photoIndex, List<string> challenges)
        {
            photos.Clear();
            completed.Clear();
            if (photoIndex != null)
                foreach (var entry in photoIndex)
                    if (entry != null && !string.IsNullOrEmpty(entry.path) && File.Exists(entry.path))
                        photos.Add(entry);
            if (challenges != null)
                foreach (var id in challenges)
                    if (PhotoChallenges.TryGet(id, out _)) completed.Add(id);
            Changed?.Invoke();
        }
    }
}
