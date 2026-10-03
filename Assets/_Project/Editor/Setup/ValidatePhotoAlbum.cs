using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Shop;
using Aquarium.Viewing;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 相簿與攝影挑戰（AQ-130）的驗證：挑戰條件（燈科魚特寫、群游、日落夜景、健康全景）的正反例；
    /// 登記相片時第一次完成的挑戰發放一次獎勵、重複拍不再發；縮圖寬度正確；存檔讀回後索引與完成狀態保留、不重複領獎；
    /// 檔案遺失的相片略過、刪除相片移除檔案但保留完成狀態；舊版存檔從頭開始。相片寫在 temporaryCachePath，不動到玩家的相片與存檔。
    /// </summary>
    public static class ValidatePhotoAlbum
    {
        [MenuItem("Aquarium/Validation/Validate Photo Album")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行相簿驗證。");
                return;
            }
            var root = new GameObject("__AQ130Validation") { hideFlags = HideFlags.HideAndDontSave };
            var folder = Path.Combine(Application.temporaryCachePath, "aq130");
            string thumbnailProbe = null;
            try
            {
                Directory.CreateDirectory(folder);
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                Require(catalog != null && economy != null, "請先執行 Build Shop Catalog");

                // 1. 挑戰條件。
                var closeup = new PhotoContext { mode = ViewMode.Macro, targetSpecies = PhotoChallenges.NeonSpecies, hour = 12f, rating = 70f };
                bool Passes(string id, PhotoContext c) => PhotoChallenges.TryGet(id, out var ch) && ch.Condition(c);
                Require(Passes("photo.neon_closeup", closeup), "微距拍燈科魚應完成特寫挑戰");
                Require(!Passes("photo.neon_closeup", new PhotoContext { mode = ViewMode.Front, targetSpecies = PhotoChallenges.NeonSpecies }), "正面視角不算特寫");
                Require(!Passes("photo.neon_closeup", new PhotoContext { mode = ViewMode.Macro, targetSpecies = "FishProfile_Corydoras" }), "拍鼠魚不算燈科魚特寫");
                Require(Passes("photo.school", new PhotoContext { largestGroupInView = 8 }) && !Passes("photo.school", new PhotoContext { largestGroupInView = 7 }), "群游需要 8 條同種魚");
                Require(Passes("photo.dusk", new PhotoContext { hour = 18f }) && Passes("photo.dusk", new PhotoContext { hour = 3f }) && !Passes("photo.dusk", new PhotoContext { hour = 12f }),
                    "日落夜景的時刻判斷不正確");
                Require(Passes("photo.showcase", new PhotoContext { mode = ViewMode.Portrait, rating = 90f }) && !Passes("photo.showcase", new PhotoContext { mode = ViewMode.Macro, rating = 90f }) &&
                        !Passes("photo.showcase", new PhotoContext { mode = ViewMode.Front, rating = 80f }), "健康全景的判斷不正確");

                // 2. 縮圖。
                var shot = new Texture2D(1690, 920, TextureFormat.RGB24, false);
                thumbnailProbe = PhotoMode.SaveThumbnail(shot, Path.Combine(folder, "AQ130_probe.png"));
                var thumbTexture = new Texture2D(2, 2);
                thumbTexture.LoadImage(File.ReadAllBytes(thumbnailProbe));
                Require(thumbTexture.width == PhotoMode.ThumbnailWidth && thumbTexture.height == Mathf.RoundToInt(920f * PhotoMode.ThumbnailWidth / 1690f), "縮圖尺寸不正確");
                Object.DestroyImmediate(thumbTexture);
                var png = shot.EncodeToPNG();
                Object.DestroyImmediate(shot);

                // 3. 登記與獎勵。
                var game = root.AddComponent<AquariumGame>();
                game.Configure(catalog, economy);
                game.Wallet.Set(1000);
                var album = root.AddComponent<PhotoAlbum>();
                album.Configure(null, game, null, null, null, null);
                string Photo(string name)
                {
                    var path = Path.Combine(folder, name);
                    File.WriteAllBytes(path, png);
                    return path;
                }
                var dusk = closeup;
                dusk.hour = 18.5f;
                Require(album.Register(Photo("a.png"), string.Empty, dusk) == 2 && game.Wallet.Money == 1300, "特寫加日落應完成 2 個挑戰並得到 300 元");
                Require(album.Register(Photo("b.png"), string.Empty, dusk) == 0 && game.Wallet.Money == 1300, "重複拍不應再發獎勵");
                Require(album.Photos.Count == 2 && album.IsCompleted("photo.neon_closeup") && !album.IsCompleted("photo.school"), "相片索引或完成狀態不正確");

                // 4. 存檔讀回。
                var save = root.AddComponent<GameSave>();
                save.Configure(game, null, null, null, null, null);
                save.SetAlbum(album);
                var json = JsonUtility.ToJson(save.Capture());
                var data = JsonUtility.FromJson<GameSaveData>(json);
                Require(data.version == GameSaveData.CurrentVersion && data.photos.Count == 2 && data.photoChallenges.Count == 2, "存檔沒有寫入相簿");
                album.Restore(null, null);
                Require(album.Photos.Count == 0 && !album.IsCompleted("photo.dusk"), "清空後應從頭開始");
                album.Restore(data.photos, data.photoChallenges);
                Require(album.Photos.Count == 2 && album.IsCompleted("photo.dusk"), "讀檔後索引與完成狀態應保留");
                Require(album.Register(Photo("c.png"), string.Empty, dusk) == 0 && game.Wallet.Money == 1300, "讀檔後不應重複領獎");
                Require(album.Photos[0].context.targetSpecies == PhotoChallenges.NeonSpecies && album.Photos[0].challenges.Count == 2, "讀回的相片情境不正確");

                // 5. 遺失與刪除。
                File.Delete(album.Photos[1].path);
                Require(album.PruneMissing() == 1 && album.Photos.Count == 2, "檔案遺失的相片應被略過");
                var first = album.Photos[0];
                Require(album.Delete(first) && !File.Exists(first.path) && album.IsCompleted("photo.neon_closeup"), "刪除相片應移除檔案並保留挑戰完成狀態");
                var restoredMissing = JsonUtility.FromJson<GameSaveData>(json);
                album.Restore(restoredMissing.photos, restoredMissing.photoChallenges);
                Require(album.Photos.Count == 0 && album.IsCompleted("photo.dusk"), "讀檔時檔案不存在的相片應略過");

                // 6. 舊版存檔。
                var legacy = JsonUtility.FromJson<GameSaveData>(json.Replace("\"photos\"", "\"unusedPhotos\"").Replace("\"photoChallenges\"", "\"unusedChallenges\""));
                Require(legacy.photos.Count == 0 && legacy.photoChallenges.Count == 0, "舊版存檔應讀成空的相簿");

                Debug.Log($"[AQ-130] 相簿驗證通過：4 個挑戰的正反例；縮圖 {PhotoMode.ThumbnailWidth} 寬；特寫加日落一張完成 2 個挑戰得 300 元、重複拍不再發；" +
                          "存檔讀回索引與完成狀態保留且不重複領獎；檔案遺失的相片略過、刪除相片移除檔案但保留完成狀態；舊版存檔從頭開始");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                if (thumbnailProbe != null && File.Exists(thumbnailProbe)) File.Delete(thumbnailProbe);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-130] " + message);
        }
    }
}
