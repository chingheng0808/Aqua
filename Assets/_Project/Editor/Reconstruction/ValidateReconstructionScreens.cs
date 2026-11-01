using System;
using System.IO;
using System.Linq;
using Aquarium.Aquascape;
using Aquarium.Reconstruction;
using Aquarium.Reconstruction.UI;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 照片重建畫面背後的邏輯驗證（AQ-164、165、167、168、170），不更動場景與資產：
    /// Validate Photo Calibration：EXIF 方向旋正、移除所有 EXIF、長邊 2048、缸角與尺寸的檢查、水位線；
    /// Validate Inventory Review：修訂寫成新的 revision、r0 不變、unknown 未處理時不能前進、新增與忽略、重新載入後一致；
    /// Validate Reconstruction Apply：預覽不寫入存檔、取消完全還原、位置與外觀的修訂反映在預覽、取代與新建魚缸兩種套用、還原、評估紀錄。
    /// </summary>
    public static class ValidateReconstructionScreens
    {
        // ------------------------------------------------------------------
        // AQ-164
        // ------------------------------------------------------------------

        [MenuItem("Aquarium/Validation/Validate Photo Calibration")]
        public static void PhotoCalibration()
        {
            Texture2D source = null, result = null;
            try
            {
                // 400×200 的照片，左上角紅色；EXIF 方向 6（相機直拿：要順時針轉 90°），另含相機型號與 GPS。
                source = new Texture2D(400, 200, TextureFormat.RGB24, false);
                var pixels = Enumerable.Repeat(new Color32(30, 90, 60, 255), 400 * 200).ToArray();
                for (var y = 0; y < 30; y++)
                for (var x = 0; x < 30; x++) pixels[(199 - y) * 400 + x] = new Color32(255, 0, 0, 255);
                source.SetPixels32(pixels);
                source.Apply();
                var jpeg = WithExif(source.EncodeToJPG(95), orientation: 6);
                Require(PhotoPreparation.ReadOrientation(jpeg, out var had) == 6 && had, "測試照片的 EXIF 方向應為 6");
                Require(Contains(jpeg, "TestCam") && Contains(jpeg, "GPS"), "測試照片應含相機型號與 GPS");

                var prepared = PhotoPreparation.Prepare(jpeg);
                Require(prepared != null && prepared.Width == 200 && prepared.Height == 400 && prepared.Orientation == 6 && prepared.HadExif, "旋正後應為 200×400");
                PhotoPreparation.ReadOrientation(prepared.Jpeg, out var stillHas);
                Require(!stillHas && !Contains(prepared.Jpeg, "Exif") && !Contains(prepared.Jpeg, "TestCam") && !Contains(prepared.Jpeg, "GPS"), "處理後仍有 EXIF");
                result = new Texture2D(2, 2);
                result.LoadImage(prepared.Jpeg);
                // 順時針轉 90°：原本的左上角到右上角（貼圖的列從底部開始）。
                var topRight = result.GetPixel(result.width - 10, result.height - 10);
                var topLeft = result.GetPixel(10, result.height - 10);
                Require(topRight.r > 0.7f && topRight.g < 0.3f && topLeft.r < 0.4f, $"方向沒有旋正（右上 {topRight}、左上 {topLeft}）");

                // 長邊縮到 2048。
                var big = new Texture2D(3000, 1000, TextureFormat.RGB24, false);
                var large = PhotoPreparation.Prepare(big.EncodeToJPG(80));
                Object.DestroyImmediate(big);
                Require(large.Width == 2048 && large.Height == 683, $"長邊應為 2048（實際 {large.Width}×{large.Height}）");

                // 缸角、尺寸與水位線。
                var corners = new[] { new Vector2(40, 40), new Vector2(360, 30), new Vector2(370, 180), new Vector2(30, 170) };
                var size = new Vector3(0.884f, 0.442f, 0.434f);
                Require(PhotoPreparation.Check(corners, 400, 200, size) == null, "合法的缸角被拒絕");
                Require(PhotoPreparation.Check(new[] { corners[0], corners[2], corners[1], corners[3] }, 400, 200, size) != null, "交叉的四角應被拒絕");
                Require(PhotoPreparation.Check(new[] { new Vector2(-5, 0), corners[1], corners[2], corners[3] }, 400, 200, size) != null, "照片外的缸角應被拒絕");
                Require(PhotoPreparation.Check(corners, 400, 200, new Vector3(90f, 45f, 45f)) != null, "公分當公尺的尺寸應被拒絕");
                var water = PhotoPreparation.WaterPoint(corners, 0.9f, false);
                Require((water - Vector2.Lerp(corners[3], corners[0], 0.9f)).magnitude < 1e-4f, "水位線的位置不正確");
                Debug.Log("[AQ-164] 照片與缸角驗證通過：EXIF 方向 6 旋正為 200×400（左上角轉到右上角）、移除所有 EXIF（含相機型號與 GPS）、長邊縮到 2048、缸角的凸性與範圍、尺寸單位、水位線換算");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
            finally
            {
                if (source != null) Object.DestroyImmediate(source);
                if (result != null) Object.DestroyImmediate(result);
            }
        }

        /// <summary>在 SOI 之後插入 APP1 Exif：IFD0 有 Make、Orientation 與 GPS IFD 指標（小端序）。</summary>
        private static byte[] WithExif(byte[] jpeg, int orientation)
        {
            var tiff = new System.Collections.Generic.List<byte> { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 };
            void U16(int v) { tiff.Add((byte)v); tiff.Add((byte)(v >> 8)); }
            void U32(int v) { U16(v & 0xffff); U16(v >> 16); }
            const int entries = 3;
            var dataOffset = 8 + 2 + entries * 12 + 4;
            U16(entries);
            U16(0x010F); U16(2); U32(8); U32(dataOffset);                 // Make（ASCII，8 bytes）
            U16(0x0112); U16(3); U32(1); U16(orientation); U16(0);       // Orientation
            U16(0x8825); U16(4); U32(1); U32(dataOffset + 8);            // GPS IFD 指標
            U32(0);
            tiff.AddRange(System.Text.Encoding.ASCII.GetBytes("TestCam\0"));
            U16(1); U16(0x0001); U16(2); U32(2); tiff.AddRange(new byte[] { (byte)'N', 0, 0, 0 }); U32(0); // GPSLatitudeRef
            tiff.AddRange(System.Text.Encoding.ASCII.GetBytes("GPS\0"));
            var payload = new System.Collections.Generic.List<byte>(System.Text.Encoding.ASCII.GetBytes("Exif\0\0"));
            payload.AddRange(tiff);
            var segment = new System.Collections.Generic.List<byte> { 0xFF, 0xE1, (byte)((payload.Count + 2) >> 8), (byte)((payload.Count + 2) & 0xff) };
            segment.AddRange(payload);
            var output = new System.Collections.Generic.List<byte> { jpeg[0], jpeg[1] };
            output.AddRange(segment);
            output.AddRange(jpeg.Skip(2));
            return output.ToArray();
        }

        private static bool Contains(byte[] data, string text)
        {
            var needle = System.Text.Encoding.ASCII.GetBytes(text);
            for (var i = 0; i + needle.Length <= data.Length; i++)
            {
                var match = true;
                for (var j = 0; j < needle.Length && match; j++) match = data[i + j] == needle[j];
                if (match) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // AQ-165
        // ------------------------------------------------------------------

        [MenuItem("Aquarium/Validation/Validate Inventory Review")]
        public static void InventoryReview()
        {
            var draft = SceneDraft.FromJson(File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/draft-example.json"));
            draft.photoId = "aq165-validation";
            var folder = DraftStore.FolderFor(draft.photoId);
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                var r0 = File.ReadAllText(DraftStore.Save(draft));
                // unknown 未處理時不能前進：把被忽略的 u1 改回未處理。
                var unknown = draft.items.First(i => i.draftId == "u1");
                unknown.review.status = SceneDraft.ReviewStatus.Pending;
                Require(PhotoReconstructionUI.UnresolvedCount(draft) == 1, "未處理的 unknown 應被計入");
                unknown.review.status = SceneDraft.ReviewStatus.Edited;
                unknown.review.catalogId = "plant.carpet.generic";
                Require(PhotoReconstructionUI.UnresolvedCount(draft) == 0, "選擇替代品後應可以前進");
                DraftStore.SaveRevision(draft);
                // 修改物種與數量、刪除（忽略）、新增遺漏的項目（新增的是 unknown，必須選物種）。
                var fish = draft.items.First(i => i.draftId == "f1");
                fish.review.status = SceneDraft.ReviewStatus.Edited;
                fish.review.catalogId = "fish.tetra.small.generic";
                fish.review.count = 14;
                draft.items.First(i => i.draftId == "p2").review.status = SceneDraft.ReviewStatus.Ignored;
                var added = PhotoReconstructionUI.AddItem(draft, "hardscape", Rect.MinMaxRect(0.7f, 0.05f, 0.85f, 0.3f));
                Require(added.draftId == "m1" && PhotoReconstructionUI.UnresolvedCount(draft) == 1, "新增的項目應為 unknown");
                added.review.catalogId = "hardscape.rock.generic";
                draft.substrateReview = "substrate.sand.light";
                DraftStore.SaveRevision(draft);

                Require(DraftStore.LatestRevision(draft.photoId) == 2 && File.ReadAllText(DraftStore.PathFor(draft.photoId, 0)) == r0, "修訂應寫成新的 revision，r0 不變");
                var reloaded = DraftStore.Load(draft.photoId, 2);
                Require(reloaded.ToJson() == draft.ToJson(), "重新載入的修訂與寫出的不同");
                var f = reloaded.items.First(i => i.draftId == "f1");
                Require(f.EffectiveCatalogId == "fish.tetra.small.generic" && f.EffectiveCount == 14 && reloaded.items.First(i => i.draftId == "p2").Ignored &&
                        reloaded.items.First(i => i.draftId == "m1").EffectiveCatalogId == "hardscape.rock.generic" && reloaded.EffectiveSubstrate == "substrate.sand.light",
                    "重新載入後修訂不完整");
                var scene = DraftConverter.ConvertAndValidate(reloaded, SceneDescriptionContext.Load(), out var report);
                Require(scene != null && scene.hardscape.Count == 2 && scene.fish[0].count == 14, "修訂後的草稿無法轉換：\n" + report);
                Debug.Log("[AQ-165] 清單確認驗證通過：修改物種與數量、忽略、新增遺漏的項目、選擇底床都寫成新的 revision（r0 不變），unknown 未處理時不能前進，重新載入後修訂完整並可轉換");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        // ------------------------------------------------------------------
        // AQ-167、168、170
        // ------------------------------------------------------------------

        [MenuItem("Aquarium/Validation/Validate Reconstruction Apply")]
        public static void ReconstructionApply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行套用驗證。");
                return;
            }
            var root = Path.Combine(Application.temporaryCachePath, "aq170");
            ValidateSceneImport.ImportRig rig = null;
            var ambient = RenderSettings.ambientLight;
            var probe = RenderSettings.ambientProbe;
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                SaveSlots.RootOverride = root;
                rig = new ValidateSceneImport.ImportRig(new Vector3(1900f, 50f, 1900f));
                var save = rig.Rig.Save;
                save.CapturePristine();
                save.UseIndex(SaveSlots.LoadIndex());
                save.Game.Wallet.Set(20000);
                save.Game.Catalog.TryGet("fish.neon_tetra", out var neon);
                Require(save.Game.Purchase(neon).Succeeded, "購買失敗");
                save.SaveNow();
                var before = Normalize(save.Capture());
                var fileBefore = File.ReadAllText(save.FilePath);
                var context = SceneImporter.ContextFor(save);
                var draft = SceneDraft.FromJson(File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/draft-example.json"));

                // 預覽：缸中顯示重建結果，但存檔不寫入；取消後完全還原。
                var session = new ScenePreviewSession(save);
                session.Show(DraftConverter.ConvertAndValidate(draft, context, out _), null);
                Require(session.Active && rig.Rig.School.Count == 20 && save.SavingSuspended, "預覽沒有顯示重建結果");
                save.SaveNow();
                Require(File.ReadAllText(save.FilePath) == fileBefore, "預覽期間寫入了存檔");
                // 位置與外觀的修訂反映在預覽（AQ-167、168）。
                var wood = draft.items.First(i => i.draftId == "h1");
                wood.review.status = SceneDraft.ReviewStatus.Edited;
                wood.review.layer = "front";
                draft.lookReview = new SceneDraft.Look { colorTempK = 5000f, intensity01 = 0.6f, tannin01 = 0.5f, turbidity01 = 0.1f };
                session.Show(DraftConverter.ConvertAndValidate(draft, context, out _), null);
                var layout = AquascapeLayout.Capture(rig.Rig.HardscapeRoot, rig.Rig.Field);
                var z01 = (layout.hardscape[0].pose.Contact.z - rig.Substrate.transform.position.z) / rig.Substrate.Size.y + 0.5f;
                Require(z01 < 0.4f && Mathf.Approximately(rig.Cycle.LampKelvin, 5000f) && Mathf.Approximately(rig.Rig.Quality.State.tannin, 0.5f),
                    $"位置或外觀的修訂沒有反映在預覽（z {z01:F2}、{rig.Cycle.LampKelvin} K、單寧 {rig.Rig.Quality.State.tannin:F2}）");
                session.Cancel();
                Require(Normalize(save.Capture()) == before && !save.SavingSuspended, "取消預覽後沒有完全還原");

                // 取代目前的魚缸：套用、立即存檔、還原點可以完整復原。
                session.Show(DraftConverter.ConvertAndValidate(draft, context, out _), null);
                Require(session.Commit(true, null, out var restore, out var error) && !save.SavingSuspended, "取代失敗：" + error);
                Require(rig.Rig.School.Count == 20 && File.ReadAllText(save.FilePath) != fileBefore, "取代後沒有套用或沒有存檔");
                SceneImporter.Restore(restore, save);
                Require(Normalize(save.Capture()) == before, "還原後與套用前不同");

                // 建立為新的魚缸：目前的魚缸不變，新魚缸是重建結果。
                var originalTank = save.TankId;
                session.Show(DraftConverter.ConvertAndValidate(draft, context, out _), null);
                var diskBeforeFailure = File.ReadAllText(save.FilePath);
                var blockedPath = save.FilePath + ".tmp";
                Directory.CreateDirectory(blockedPath);
                try
                {
                    Require(!session.Commit(false, "不能留下的空缸", out _, out error), "AQ-171：新魚缸寫檔失敗不能回報成功");
                    Require(save.TankId == originalTank && save.Tanks.Count == 1 && Normalize(save.Capture()) == before && !save.SavingSuspended,
                        "AQ-171：新魚缸套用失敗後沒有完整回復");
                    Require(File.ReadAllText(save.FilePath) == diskBeforeFailure, "AQ-171：新建失敗改變了舊存檔");
                }
                finally { Directory.Delete(blockedPath); }
                session.Show(DraftConverter.ConvertAndValidate(draft, context, out _), null);
                Require(session.Commit(false, "照片重建", out var newRestore, out error), "建立新魚缸失敗：" + error);
                Require(save.TankId != originalTank && save.Tanks.Count == 2 && rig.Rig.School.Count == 20, "沒有建立新的魚缸");
                Require(save.SwitchTank(originalTank) && rig.Rig.School.Count == 1, "原本的魚缸被改變了");
                SceneImporter.Restore(newRestore, save);
                Require(save.Tanks.Count == 1 && Normalize(save.Capture()) == before, "AQ-171：新建的還原點應回到建立前的完整存檔");
                Debug.Log("[AQ-171] 取代與新建的真實寫檔失敗回報、完整還原與重試驗證通過");

                // 評估紀錄。
                var metrics = ReconstructionMetrics.FilePath;
                var lines = File.Exists(metrics) ? File.ReadAllLines(metrics).Length : 0;
                ReconstructionMetrics.Log("aq170", "screen", "inventory", 12.3f, 4);
                ReconstructionMetrics.Log("aq170", "rating", rating: 4);
                var all = File.ReadAllLines(metrics);
                Require(all.Length == lines + 2 && all[all.Length - 2].Contains("\"screen\": \"inventory\"") && all[all.Length - 1].Contains("\"rating\": 4"), "評估紀錄沒有寫入");
                File.WriteAllLines(metrics, all.Take(lines));
                Debug.Log("[AQ-170] 套用驗證通過：預覽在缸中顯示重建結果但不寫入存檔、取消後完全還原；位置（前景）與外觀（5000 K、單寧 0.5）的修訂反映在預覽；" +
                          "取代目前的魚缸並立即存檔、還原後與套用前完全相同；建立為新的魚缸時原本的魚缸不變；評估紀錄寫入 metrics.jsonl");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
            finally
            {
                rig?.Dispose();
                SaveSlots.RootOverride = null;
                if (Directory.Exists(root)) Directory.Delete(root, true);
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientProbe = probe;
            }
        }

        private static string Normalize(GameSaveData data)
        {
            var copy = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(data));
            copy.savedAt = string.Empty;
            if (copy.layout != null) copy.layout.savedAt = string.Empty;
            return JsonUtility.ToJson(copy);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-16x] " + message);
        }
    }
}
