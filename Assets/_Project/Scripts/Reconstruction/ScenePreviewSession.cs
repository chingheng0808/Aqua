using System;
using Aquarium.Shop;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 照片重建的預覽（AQ-170）：在目前的魚缸上原地顯示重建結果（缸體、造景、水草、魚、燈光水色），以便自由觀賞、與照片並排比較。
    ///
    /// 開始時記下目前的完整存檔資料並暫停存檔（GameSave.SavingSuspended），預覽期間磁碟上的存檔不變；
    /// 取消時原地還原成開始前的狀態；確認時先還原，再以 SceneImporter.Apply 正式套用（保留還原點、立即存檔），
    /// 或建立新的魚缸後套用到新魚缸（目前的魚缸完全不變）。
    /// </summary>
    public sealed class ScenePreviewSession
    {
        private readonly GameSave save;
        private string original;

        public bool Active => original != null;
        public SceneImportPreview Preview { get; private set; }

        public ScenePreviewSession(GameSave gameSave) => save = gameSave;

        /// <summary>顯示（或更新）預覽；描述不合法時不改變畫面並回傳報告。</summary>
        public SceneValidationReport Show(AquariumSceneDescription description, SceneValidationReport report)
        {
            report ??= new SceneValidationReport();
            if (save == null) return report;
            var preview = SceneImporter.BuildPreview(description, save, report);
            if (!preview.CanApply) return report;
            if (!Active)
            {
                original = JsonUtility.ToJson(save.Capture());
                save.SavingSuspended = true;
            }
            var data = JsonUtility.FromJson<GameSaveData>(original);
            data.InjectTank(SceneImporter.TankStateFor(preview, save, data));
            save.ApplySynced(data, false);
            Preview = preview;
            return report;
        }

        /// <summary>取消預覽：原地還原成開始前的狀態並恢復存檔。</summary>
        public void Cancel()
        {
            if (!Active) return;
            save.ApplySynced(JsonUtility.FromJson<GameSaveData>(original), false);
            original = null;
            Preview = null;
            save.SavingSuspended = false;
        }

        /// <summary>
        /// 確認套用：replace 為 true 時取代目前的魚缸（保留還原點）；否則建立新的魚缸套用（目前的魚缸不變）。
        /// 失敗時目前的狀態回到預覽前並回傳 false。
        /// </summary>
        public bool Commit(bool replace, string newTankName, out SceneRestorePoint restorePoint, out string error)
        {
            restorePoint = null;
            error = null;
            var preview = Preview;
            if (!Active || preview == null)
            {
                error = "沒有預覽可以套用";
                return false;
            }
            Cancel();
            try
            {
                if (!replace && save.CreateTank(newTankName) == null)
                {
                    error = "無法建立新的魚缸";
                    return false;
                }
            }
            catch (Exception exception)
            {
                error = "無法建立新的魚缸：" + exception.Message;
                return false;
            }
            // 新魚缸已切換過去：重新以新魚缸的位置建構（缸底中心相同，描述不變）。
            var rebuilt = SceneImporter.BuildPreview(preview.Description, save, new SceneValidationReport());
            return SceneImporter.Apply(rebuilt.CanApply ? rebuilt : preview, save, out restorePoint, out error);
        }
    }
}
