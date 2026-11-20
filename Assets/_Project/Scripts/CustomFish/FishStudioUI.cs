using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Aquarium.Reconstruction;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.CustomFish
{
    /// <summary>
    /// 「新增魚種」畫面：上傳照片＋描述或只輸入魚名，交給本機 Fish Studio 生成；顯示工作進度與費用，完成後預覽並匯入遊戲。
    /// 匯入後的魚立即出現在商店（CustomFishRegistry）。開啟時暫停所有快捷鍵。版面在 FishStudioUI.uxml／.uss。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishStudioUI : MonoBehaviour
    {
        private const int MaxPhotos = 6;
        private const float PollSeconds = 2f;
        private const float OfflinePollSeconds = 5f;

        [SerializeField] private VisualTreeAsset layout;
        [SerializeField] private PanelSettings panelSettings;
        [SerializeField] private CustomFishRegistry registry;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private string serviceUrl = "http://127.0.0.1:8082";
        [Tooltip("Start Fish Studio.command 的絕對路徑（由 Add Fish Studio to Game Scene 寫入）；服務未啟動時「啟動服務」按鈕會開啟它")]
        [SerializeField] private string serviceLauncher;

        private static readonly Dictionary<string, string> StatusText = new Dictionary<string, string>
        {
            ["queued"] = "排隊中", ["running"] = "生成中", ["ready"] = "完成", ["failed"] = "失敗",
            ["over_budget"] = "超過費用上限", ["interrupted"] = "已中斷", ["needs_confirmation"] = "待確認學名",
        };
        private static readonly Dictionary<string, string> StepText = new Dictionary<string, string>
        {
            ["prepare"] = "整理魚種資料", ["validate"] = "檢查資料", ["reference"] = "生成參考圖", ["nofins"] = "生成去鰭圖",
            ["vision"] = "辨識胸鰭與眼睛", ["build"] = "建立 3D 模型", ["qa"] = "外觀檢查", ["package"] = "打包",
        };

        private UIDocument document;
        private VisualElement panel, uploadSection, photosRow;
        private Label serviceLabel, messageLabel, modeNote;
        private Button uploadMode, searchMode, submit, addPhoto, launch;
        private TextField nameField, scientificField, lengthField, descriptionField;
        private ScrollView jobsList, packagesList;
        private readonly List<InputActionMap> pausedMaps = new List<InputActionMap>();
        private readonly List<(byte[] jpeg, Texture2D thumb)> photos = new List<(byte[], Texture2D)>();
        private readonly Dictionary<string, Texture2D> previews = new Dictionary<string, Texture2D>();
        private readonly HashSet<string> importing = new HashSet<string>();
        private readonly Dictionary<string, string> typedNames = new Dictionary<string, string>();
        private readonly Dictionary<string, Texture2D> candidates = new Dictionary<string, Texture2D>();
        private string lastJobsJson;
        private string pendingDelete;
        private float pendingDeleteUntil;
        private FishStudioClient client;
        private bool searchModeActive, busy, connected, stale, refreshing, refreshAgain;
        private int pollGeneration;

        public bool IsOpen { get; private set; }

        public void Configure(VisualTreeAsset uxml, PanelSettings panel, CustomFishRegistry customFish, InputActionAsset input, string launcherPath = null)
        {
            layout = uxml; panelSettings = panel; registry = customFish; inputActions = input; serviceLauncher = launcherPath;
        }

        private void OnEnable()
        {
            if (panelSettings == null || layout == null) return;
            client = new FishStudioClient(serviceUrl);
            var go = new GameObject("__FishStudioUI") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            document = go.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            document.sortingOrder = 41;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            layout.CloneTree(root);
            // 與商店共用 PanelSettings 時，各文件根元素是並排的兄弟元素；UIDocument 根元素的定位無法由 USS 覆寫（實測 .fs-document 不生效），
            // 與 PhotoReconstructionUI 相同，只在根元素以程式設定撐滿畫面，其餘樣式都在 FishStudioUI.uss。
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            Aquarium.UI.RuntimeFont.Apply(root);

            panel = root.Q("fs-panel");
            uploadSection = root.Q("fs-upload");
            photosRow = root.Q("fs-photos");
            serviceLabel = root.Q<Label>("fs-service");
            messageLabel = root.Q<Label>("fs-message");
            modeNote = root.Q<Label>("fs-mode-note");
            uploadMode = root.Q<Button>("fs-mode-upload");
            searchMode = root.Q<Button>("fs-mode-search");
            submit = root.Q<Button>("fs-submit");
            addPhoto = root.Q<Button>("fs-add-photo");
            launch = root.Q<Button>("fs-launch");
            nameField = root.Q<TextField>("fs-name");
            scientificField = root.Q<TextField>("fs-scientific");
            lengthField = root.Q<TextField>("fs-length");
            descriptionField = root.Q<TextField>("fs-description");
            jobsList = root.Q<ScrollView>("fs-jobs");
            packagesList = root.Q<ScrollView>("fs-packages");

            root.Q<Button>("fs-open").clicked += () => SetOpen(!IsOpen);
            root.Q<Button>("fs-close").clicked += () => SetOpen(false);
            root.Q<Button>("fs-refresh").clicked += () => _ = RefreshAll(true);
            launch.clicked += () => { if (stale) _ = RestartService(); else LaunchService(); };
            uploadMode.clicked += () => SetMode(false);
            searchMode.clicked += () => SetMode(true);
            addPhoto.clicked += AddPhoto;
            submit.clicked += () => _ = Submit();
            if (registry != null) registry.Changed += OnRegistryChanged;
            SetMode(false);
        }

        private void OnDisable()
        {
            if (IsOpen) SetOpen(false);
            if (registry != null) registry.Changed -= OnRegistryChanged;
            ClearPhotos();
            foreach (var texture in previews.Values) Destroy(texture);
            previews.Clear();
            foreach (var texture in candidates.Values) Destroy(texture);
            candidates.Clear();
            if (document != null) Destroy(document.gameObject);
            document = null;
        }

        public void SetOpen(bool open)
        {
            if (panel == null || open == IsOpen) return;
            IsOpen = open;
            panel.EnableInClassList("fs-visible", open);
            pollGeneration++;
            if (open)
            {
                PauseShortcuts();
                if (registry != null && registry.LoadErrors.Count > 0)
                    ShowMessage("部分自訂魚無法載入：" + string.Join("；", registry.LoadErrors), true);
                _ = Poll(pollGeneration);
            }
            else ResumeShortcuts();
        }

        private void SetMode(bool search)
        {
            searchModeActive = search;
            uploadMode.EnableInClassList("fs-active", !search);
            searchMode.EnableInClassList("fs-active", search);
            uploadSection.EnableInClassList("fs-hidden", search);
            modeNote.text = search
                ? "會從維基百科與維基共享資源取得資料與授權明確的照片，再交給 Gemini 整理；查不到時請改用上傳模式。"
                : "照片與描述會傳送至本機 Fish Studio 與 Gemini API 處理；描述不會經外部來源查證。";
        }

        private void AddPhoto()
        {
            if (photos.Count >= MaxPhotos) { ShowMessage($"最多 {MaxPhotos} 張照片。", true); return; }
            var paths = Aquarium.UI.NativeFileDialog.OpenImages("選擇魚的照片（可按住 Command 一次選多張；JPG、PNG、HEIC）");
            if (paths.Length == 0) return;
            int added = 0, failed = 0, skipped = 0;
            foreach (var path in paths)
            {
                if (photos.Count >= MaxPhotos) { skipped++; continue; }
                PhotoPreparation.Result prepared;
                try { prepared = PhotoPreparation.Prepare(File.ReadAllBytes(path)); }
                catch (Exception) { prepared = null; }
                if (prepared == null) { failed++; continue; }
                var thumb = new Texture2D(2, 2);
                thumb.LoadImage(prepared.Jpeg, true);
                photos.Add((prepared.Jpeg, thumb));
                photosRow.Add(new Image { image = thumb, scaleMode = ScaleMode.ScaleAndCrop }.WithClass("fs-photo"));
                added++;
            }
            var note = $"已加入 {added} 張，共 {photos.Count} 張照片（已轉正並移除 EXIF）。";
            if (failed > 0) note += $"{failed} 張無法讀取。";
            if (skipped > 0) note += $"超過 {MaxPhotos} 張上限，略過 {skipped} 張。";
            ShowMessage(note, failed > 0 || skipped > 0);
        }

        private void ClearPhotos()
        {
            foreach (var (_, thumb) in photos) Destroy(thumb);
            photos.Clear();
            photosRow?.Clear();
        }

        private async Awaitable Submit()
        {
            if (busy) return;
            var name = nameField.value?.Trim() ?? string.Empty;
            if (name.Length == 0) { ShowMessage("請輸入魚名。", true); return; }
            var length = lengthField.value?.Trim() ?? string.Empty;
            if (length.Length > 0 && (!float.TryParse(length, NumberStyles.Float, CultureInfo.InvariantCulture, out var cm) || cm < 0.8f || cm > 60f))
            {
                ShowMessage("全長需為 0.8–60 公分。", true);
                return;
            }
            if (!searchModeActive && photos.Count == 0) { ShowMessage("上傳模式至少需要一張照片。", true); return; }
            busy = true;
            submit.SetEnabled(false);
            ShowMessage("送出中…", false);
            try
            {
                var jpegs = new List<byte[]>();
                if (!searchModeActive) foreach (var (jpeg, _) in photos) jpegs.Add(jpeg);
                var response = await client.CreateSpecies(searchModeActive ? "search" : "upload", name,
                    searchModeActive ? string.Empty : descriptionField.value, scientificField.value, length, jpegs);
                if (!response.Ok) { ShowMessage(response.Message, true); return; }
                ShowMessage($"已開始生成「{name}」，完成後會出現在下方「可匯入的魚」。", false);
                nameField.value = scientificField.value = lengthField.value = descriptionField.value = string.Empty;
                ClearPhotos();
                await RefreshAll(false);
            }
            finally
            {
                busy = false;
                submit.SetEnabled(true);
            }
        }

        private async Awaitable Poll(int generation)
        {
            await RefreshAll(true);
            while (IsOpen && generation == pollGeneration && this != null && isActiveAndEnabled)
            {
                // 未連線時只每 5 秒檢查一次健康狀態，不連續送出清單請求（避免洗滿 Player.log）。
                await Awaitable.WaitForSecondsAsync(connected ? PollSeconds : OfflinePollSeconds);
                if (!IsOpen || generation != pollGeneration) return;
                await RefreshAll(!connected);
            }
        }

        /// <summary>請服務結束並由啟動器自動重新啟動（載入更新後的程式）。</summary>
        private async Awaitable RestartService()
        {
            launch.SetEnabled(false);
            var response = await client.Restart();
            if (!response.Ok)
            {
                ShowMessage(response.Status == 404 ? "這個版本的服務不支援自動重新啟動；請關閉 Fish Studio 的 Terminal 視窗後按「啟動服務」。" : response.Message, true);
                launch.SetEnabled(true);
                return;
            }
            ShowMessage("Fish Studio 重新啟動中，幾秒後會自動重新連線。", false);
            stale = false;
        }

        /// <summary>開啟 Start Fish Studio.command（Terminal 視窗；關閉視窗即停止服務）。</summary>
        private void LaunchService()
        {
            if (string.IsNullOrEmpty(serviceLauncher) || !File.Exists(serviceLauncher))
            {
                ShowMessage("找不到 Start Fish Studio.command；請在 Unity 執行 Aquarium/Setup/Add Fish Studio to Game Scene 後重新建置，或手動啟動服務。", true);
                return;
            }
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add(serviceLauncher);
                System.Diagnostics.Process.Start(start)?.Dispose();
                ShowMessage("已開啟 Fish Studio 啟動視窗，連線後會自動更新（保持該視窗開啟）。", false);
                launch.SetEnabled(false);
            }
            catch (Exception e)
            {
                ShowMessage("無法啟動服務：" + e.Message, true);
            }
        }

        /// <summary>輪詢、按鈕與匯入都可能要求重新整理；同時只跑一次，期間的要求合併成結束後再跑一次，避免清單重複。</summary>
        private async Awaitable RefreshAll(bool checkHealth)
        {
            if (client == null) return;
            if (refreshing)
            {
                refreshAgain = true;
                return;
            }
            refreshing = true;
            try
            {
                do
                {
                    refreshAgain = false;
                    await RefreshOnce(checkHealth);
                    checkHealth = false;
                } while (refreshAgain && this != null);
            }
            finally
            {
                refreshing = false;
            }
        }

        private async Awaitable RefreshOnce(bool checkHealth)
        {
            if (checkHealth)
            {
                var health = await client.Health();
                var ok = false;
                if (health.Ok)
                {
                    var json = health.Json();
                    ok = json?["ok"]?.Bool == true;
                    stale = json?["stale"]?.Bool == true;
                    serviceLabel.text = stale ? "Fish Studio 程式已更新，請按「重新啟動服務」載入新版"
                        : ok
                        ? $"Fish Studio 已連線 · 今日已用 NT${json["todaySpentTwd"]?.Number:0.##} / NT${json["dailyBudgetTwd"]?.Number:0}"
                        : json?["blender"]?.Bool != true ? "Fish Studio 找不到 Blender" : "Fish Studio 尚未設定 Gemini 金鑰";
                }
                else serviceLabel.text = health.Status == 0 ? "Fish Studio 服務未啟動" : health.Message;
                submit.SetEnabled(ok && !busy && !stale);
                connected = health.Ok;
                if (!connected) stale = false;
                launch.text = stale ? "重新啟動服務" : "啟動服務";
                launch.EnableInClassList("fs-hidden", connected && !stale);
                if (connected) launch.SetEnabled(true);
                serviceLabel.EnableInClassList("fs-error", !ok || stale);
                if (!health.Ok) return;
            }
            var jobs = await client.Jobs();
            if (jobs.Ok)
            {
                // 資料沒變就不重畫：避免清掉玩家正在輸入的學名與「確定刪除？」狀態。
                var json = jobs.Text;
                if (json != lastJobsJson || (pendingDelete != null && Time.unscaledTime > pendingDeleteUntil))
                {
                    if (pendingDelete != null && Time.unscaledTime > pendingDeleteUntil) pendingDelete = null;
                    lastJobsJson = json;
                    await RenderJobs(jobs.Json());
                }
            }
            var packages = await client.Packages();
            if (packages.Ok) await RenderPackages(packages.Json());
        }

        private async Awaitable RenderJobs(JsonNode list)
        {
            jobsList.Clear();
            if (list == null || list.Kind != JsonKind.Array || list.Items.Count == 0)
            {
                jobsList.Add(new Label("還沒有生成工作。").WithClass("fs-empty"));
                return;
            }
            for (var i = list.Items.Count - 1; i >= 0 && i >= list.Items.Count - 8; i--)
            {
                var job = list.Items[i];
                var status = Str(job, "status");
                var card = new VisualElement().WithClass("fs-card");
                var info = new VisualElement().WithClass("fs-card-info");
                info.Add(new Label(Str(job, "folder")).WithClass("fs-card-name"));
                var failed = status == "failed" || status == "over_budget" || status == "interrupted";
                var confirming = status == "needs_confirmation";
                var statusLabel = new Label(StatusText.TryGetValue(status, out var s) ? s : status).WithClass("fs-status");
                statusLabel.EnableInClassList("fs-error", failed);
                info.Add(statusLabel);
                var step = Str(job, "step");
                var detail = $"花費 NT${Num(job, "costTwd"):0.##} / 上限 NT${Num(job, "costCapTwd"):0.##}";
                if (status == "running" && StepText.TryGetValue(step, out var stepText)) detail = stepText + " · " + detail;
                info.Add(new Label(detail).WithClass("fs-card-detail"));
                var error = Str(job, "error");
                var id = Str(job, "id");
                if (!string.IsNullOrEmpty(error)) info.Add(new Label(error).WithClass(confirming ? "fs-card-question" : "fs-card-error"));
                if (confirming) AddCandidate(info, id, job["confirmation"]);
                AddWarnings(info, job["warnings"], 2);
                // 「只輸入魚名」找不到魚或待確認時，可直接填寫學名再試（服務會檢查是否適用）。
                if (confirming || (status == "failed" && error.Contains("學名")))
                {
                    var row = new VisualElement().WithClass("fs-name-row");
                    var field = new TextField { value = typedNames.TryGetValue(id, out var typed) ? typed : string.Empty, maxLength = 120 }.WithClass("fs-name-input");
                    field.textEdition.placeholder = "學名，例如 Oryzias woworae";
                    field.RegisterValueChangedCallback(e => typedNames[id] = e.newValue);
                    row.Add(field);
                    row.Add(new Button(() => _ = Confirm(id, field.value, true)) { text = confirming ? "改用這個學名" : "用這個學名重試" }.WithClass("fs-button"));
                    info.Add(row);
                }
                card.Add(info);
                var actions = new VisualElement().WithClass("fs-card-actions");
                if (confirming)
                    actions.Add(new Button(() => _ = Confirm(id, null, false)) { text = "是這種魚，繼續" }.WithClass("fs-button").WithClass("fs-primary"));
                if (status == "failed" || status == "interrupted")
                    actions.Add(new Button(() => _ = Resume(id)) { text = "續跑" }.WithClass("fs-button"));
                if (status != "queued" && status != "running")
                {
                    var deleting = pendingDelete == id;
                    var delete = new Button(() => _ = Delete(id)) { text = deleting ? "確定刪除？" : "刪除" }.WithClass("fs-button").WithClass("fs-danger");
                    if (deleting) delete.AddToClassList("fs-danger-armed");
                    actions.Add(delete);
                }
                if (actions.childCount > 0) card.Add(actions);
                jobsList.Add(card);
                if (confirming) await LoadCandidate(id);
            }
        }

        /// <summary>待確認卡片：AI 推定的學名、維基百科對照與照片（授權）。</summary>
        private void AddCandidate(VisualElement info, string id, JsonNode confirmation)
        {
            if (confirmation == null || confirmation.Kind != JsonKind.Object) return;
            var english = Str(confirmation, "englishName");
            info.Add(new Label($"AI 推定學名：{Str(confirmation, "scientificName")}{(string.IsNullOrEmpty(english) ? "" : $"（{english}）")}・信心 {Num(confirmation, "confidence"):0%}").WithClass("fs-card-name"));
            var articles = confirmation["articles"];
            var titles = new List<string>();
            if (articles != null && articles.Kind == JsonKind.Array)
                foreach (var a in articles.Items) titles.Add(Str(a, "title"));
            info.Add(new Label(titles.Count > 0 ? "維基百科條目：" + string.Join("、", titles) : "維基百科沒有此物種條目；繼續的話資料將由 AI 依物種知識整理（未經查證）").WithClass("fs-card-detail"));
            var image = confirmation["image"];
            if (image != null && image.Kind == JsonKind.Object)
            {
                var picture = new Image { name = "fs-candidate-" + id, scaleMode = ScaleMode.ScaleToFit }.WithClass("fs-card-candidate");
                if (candidates.TryGetValue(id, out var cached)) picture.image = cached;
                info.Add(picture);
                info.Add(new Label($"照片：維基共享資源（{Str(image, "license")}）{Str(image, "author")}").WithClass("fs-card-detail"));
            }
            else info.Add(new Label(confirmation["imageUnavailable"]?.Bool == true
                ? "維基共享資源的照片暫時無法下載（限流），可先依學名確認"
                : "找不到授權明確的照片可供比對").WithClass("fs-card-detail"));
        }

        private async Awaitable LoadCandidate(string id)
        {
            if (candidates.ContainsKey(id)) return;
            var file = await client.Candidate(id);
            if (!file.Ok || file.Data == null) return;
            var texture = new Texture2D(2, 2);
            if (!texture.LoadImage(file.Data, true)) { Destroy(texture); return; }
            candidates[id] = texture;
            var picture = jobsList.Q<Image>("fs-candidate-" + id);
            if (picture != null) picture.image = texture;
        }

        private async Awaitable Confirm(string id, string typedName, bool requireName)
        {
            if (requireName && string.IsNullOrWhiteSpace(typedName)) { ShowMessage("請先填寫學名。", true); return; }
            var response = await client.Confirm(id, requireName ? typedName : null);
            ShowMessage(response.Ok ? "已確認學名，繼續整理資料與生成。" : response.Message, !response.Ok);
            if (response.Ok) typedNames.Remove(id);
            await RefreshAll(false);
        }

        /// <summary>刪除要按兩次：第一次變成「確定刪除？」，3 秒內再按才刪。</summary>
        private async Awaitable Delete(string id)
        {
            if (pendingDelete != id || Time.unscaledTime > pendingDeleteUntil)
            {
                pendingDelete = id;
                pendingDeleteUntil = Time.unscaledTime + 3f;
                lastJobsJson = null; // 重畫以顯示確認狀態
                await RefreshAll(false);
                return;
            }
            pendingDelete = null;
            var response = await client.Delete(id);
            if (!response.Ok) ShowMessage(response.Message, true);
            else
            {
                var removed = response.Json()?["removedFolder"]?.Bool == true;
                ShowMessage(removed ? "已刪除紀錄與未完成的草稿資料夾，名稱可以重新使用。" : "已刪除紀錄（魚種資料夾保留）。", false);
                typedNames.Remove(id);
                if (candidates.TryGetValue(id, out var texture)) { Destroy(texture); candidates.Remove(id); }
            }
            await RefreshAll(false);
        }

        private async Awaitable Resume(string id)
        {
            var response = await client.Resume(id);
            ShowMessage(response.Ok ? "已重新排入工作（已完成的步驟不會重複付費）。" : response.Message, !response.Ok);
            await RefreshAll(false);
        }

        private async Awaitable RenderPackages(JsonNode list)
        {
            packagesList.Clear();
            if (list == null || list.Kind != JsonKind.Array || list.Items.Count == 0)
            {
                packagesList.Add(new Label("還沒有可匯入的魚。").WithClass("fs-empty"));
                return;
            }
            var pending = new List<(string folder, string key, Image image)>();
            foreach (var package in list.Items)
            {
                var folder = Str(package, "folder");
                var id = Str(package, "id");
                var createdAt = Str(package, "createdAt");
                var card = new VisualElement().WithClass("fs-card");
                var image = new Image { scaleMode = ScaleMode.ScaleToFit }.WithClass("fs-card-preview");
                var key = folder + "|" + createdAt;
                if (previews.TryGetValue(key, out var cached)) image.image = cached;
                else pending.Add((folder, key, image));
                card.Add(image);
                var info = new VisualElement().WithClass("fs-card-info");
                info.Add(new Label(Str(package, "nameZh")).WithClass("fs-card-name"));
                info.Add(new Label($"{Str(package, "scientificName")} · 全長 {Num(package, "lengthM") * 100:0.#} cm · 生成花費 NT${Num(package, "costTwd"):0.##}").WithClass("fs-card-detail"));
                AddWarnings(info, package["warnings"], 3);
                card.Add(info);
                var actions = new VisualElement().WithClass("fs-card-actions");
                var installed = registry != null && registry.TryGet(id, out var species) && species.Manifest.CreatedAt == createdAt;
                var updating = registry != null && !installed && registry.TryGet(id, out _);
                var button = new Button(() => _ = Import(folder)) { text = installed ? "已匯入" : updating ? "更新匯入" : "匯入遊戲" }.WithClass("fs-button");
                if (!installed) button.AddToClassList("fs-primary");
                button.SetEnabled(!installed && registry != null && !importing.Contains(folder));
                actions.Add(button);
                card.Add(actions);
                packagesList.Add(card);
            }
            foreach (var (folder, key, image) in pending)
            {
                var file = await client.DownloadFile(folder, "preview_side.png");
                if (!file.Ok || file.Data == null || previews.ContainsKey(key)) continue;
                var texture = new Texture2D(2, 2);
                if (!texture.LoadImage(file.Data, true)) { Destroy(texture); continue; }
                previews[key] = texture;
                image.image = texture;
            }
        }

        /// <summary>下載模型包（manifest 與其中的檔案，逐一核對雜湊）並註冊到遊戲。</summary>
        private async Awaitable Import(string folder)
        {
            if (registry == null || !importing.Add(folder)) return;
            ShowMessage($"正在匯入「{folder}」…", false);
            try
            {
                var manifestResponse = await client.Manifest(folder);
                if (!manifestResponse.Ok) { ShowMessage(manifestResponse.Message, true); return; }
                CustomFishManifest manifest;
                try { manifest = CustomFishManifest.Parse(manifestResponse.Text); }
                catch (InvalidOperationException e) { ShowMessage("模型包不正確：" + e.Message, true); return; }
                var files = new Dictionary<string, byte[]>();
                var wanted = new List<string> { manifest.MotionFile, manifest.AlbedoFile };
                wanted.AddRange(manifest.Previews);
                foreach (var name in wanted)
                {
                    if (files.ContainsKey(name)) continue;
                    var file = await client.DownloadFile(folder, name);
                    if (!file.Ok || file.Data == null) { ShowMessage($"下載 {name} 失敗：{file.Message}", true); return; }
                    files[name] = file.Data;
                }
                try
                {
                    var species = registry.Import(manifestResponse.Text, files);
                    ShowMessage($"「{species.Manifest.NameZh}」已加入商店的生物分類（{species.Product.Price} 元）。", false);
                }
                catch (Exception e) when (e is InvalidOperationException || e is IOException || e is ArgumentException)
                {
                    ShowMessage("匯入失敗：" + e.Message, true);
                }
            }
            finally
            {
                importing.Remove(folder);
                await RefreshAll(false);
            }
        }

        private void OnRegistryChanged()
        {
            if (IsOpen) _ = RefreshAll(false);
        }

        private static void AddWarnings(VisualElement info, JsonNode warnings, int max)
        {
            if (warnings == null || warnings.Kind != JsonKind.Array) return;
            var shown = 0;
            foreach (var item in warnings.Items)
            {
                if (item.Kind != JsonKind.String || item.String.Contains("只能作為生成參考")) continue; // 來源授權提醒在資料夾中查看
                var text = item.String.Length > 90 ? item.String.Substring(0, 90) + "…" : item.String;
                info.Add(new Label("⚠ " + text).WithClass("fs-card-warning"));
                if (++shown >= max) break;
            }
        }

        private void ShowMessage(string text, bool error)
        {
            if (messageLabel == null) return;
            messageLabel.text = text;
            messageLabel.EnableInClassList("fs-error", error);
        }

        private static string Str(JsonNode node, string key)
        {
            var value = node?[key];
            return value != null && value.Kind == JsonKind.String ? value.String : string.Empty;
        }

        private static double Num(JsonNode node, string key)
        {
            var value = node?[key];
            return value != null && value.Kind == JsonKind.Number ? value.Number : 0;
        }

        private void PauseShortcuts()
        {
            pausedMaps.Clear();
            if (inputActions == null) return;
            foreach (var map in inputActions.actionMaps)
                if (map.enabled) { map.Disable(); pausedMaps.Add(map); }
        }

        private void ResumeShortcuts()
        {
            foreach (var map in pausedMaps) map.Enable();
            pausedMaps.Clear();
        }
    }

    internal static class VisualElementClassExtensions
    {
        public static T WithClass<T>(this T element, string className) where T : VisualElement
        {
            element.AddToClassList(className);
            return element;
        }
    }
}
