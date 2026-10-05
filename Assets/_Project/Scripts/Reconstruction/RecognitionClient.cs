using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Aquarium.Reconstruction
{
    /// <summary>辨識失敗的種類與回復方式（AQ-169）。</summary>
    public enum RecognitionFailure
    {
        None,
        /// <summary>400：輸入不合法 → 回到照片畫面修正。</summary>
        InvalidInput,
        /// <summary>401：權杖或登入問題。</summary>
        Unauthorized,
        /// <summary>413：檔案太大 → 重新縮圖。</summary>
        TooLarge,
        /// <summary>429：次數或預算上限 → 明天再試。</summary>
        RateLimited,
        /// <summary>502：模型服務錯誤 → 玩家同意後重試一次。</summary>
        ModelError,
        /// <summary>504 或用戶端逾時 → 玩家同意後重試一次。</summary>
        Timeout,
        /// <summary>網路中斷或服務無法連線。</summary>
        Network,
        Cancelled,
    }

    /// <summary>一次辨識的請求：已移除 EXIF 並縮圖的 JPEG 與缸體參數。</summary>
    public sealed class RecognitionRequest
    {
        public byte[] PhotoJpeg;
        public Vector3 InnerSizeM;
        public Vector2[] FrontCornersPx;
        public float WaterLevel01;
        public string CatalogVersion;
        public string ClientVersion;

        public string TankJson()
        {
            var tank = JsonNode.NewObject();
            var size = JsonNode.NewObject();
            size.Set("x", JsonNode.From(InnerSizeM.x));
            size.Set("y", JsonNode.From(InnerSizeM.y));
            size.Set("z", JsonNode.From(InnerSizeM.z));
            tank.Set("innerSizeM", size);
            var corners = JsonNode.NewArray();
            foreach (var c in FrontCornersPx) corners.Add(JsonNode.NewArray().Add(JsonNode.From(c.x)).Add(JsonNode.From(c.y)));
            tank.Set("frontCornersPx", corners);
            tank.Set("waterLevel01", JsonNode.From(WaterLevel01));
            return tank.ToJson();
        }
    }

    /// <summary>辨識的結果：成功時有草稿與校正預覽，失敗時有種類、訊息與可否重試。</summary>
    public sealed class RecognitionResponse
    {
        public int Status;
        public SceneDraft Draft;
        public byte[] RectifiedPreviewJpeg;
        public RecognitionFailure Kind;
        public string ErrorCode = string.Empty;
        public string Message = string.Empty;

        public bool Succeeded => Kind == RecognitionFailure.None && Draft != null;
        /// <summary>502 與逾時可以在玩家同意後重試一次。</summary>
        public bool CanRetry => Kind == RecognitionFailure.ModelError || Kind == RecognitionFailure.Timeout || Kind == RecognitionFailure.Network;

        /// <summary>給玩家看的說明與回復方式。</summary>
        public string Explanation => Kind switch
        {
            RecognitionFailure.InvalidInput => $"照片或缸體參數有問題：{Message}。請回到照片畫面修正後再試。",
            RecognitionFailure.Unauthorized => "無法驗證你的身分，請確認已登入或重新啟動遊戲。",
            RecognitionFailure.TooLarge => "照片太大，請改用較小的照片（長邊 2048 像素以內）。",
            RecognitionFailure.RateLimited => $"{Message}。",
            RecognitionFailure.ModelError => "辨識服務暫時發生錯誤，可以再試一次。",
            RecognitionFailure.Timeout => "辨識花了太久的時間，可以再試一次。",
            RecognitionFailure.Network => "無法連線到辨識服務，請確認網路後再試。",
            RecognitionFailure.Cancelled => "已取消。",
            _ => string.Empty,
        };

        public static RecognitionResponse FromHttp(int status, string body, string transportError = null)
        {
            var response = new RecognitionResponse { Status = status };
            if (transportError != null && status == 0)
            {
                response.Kind = transportError.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 ? RecognitionFailure.Timeout : RecognitionFailure.Network;
                response.Message = transportError;
                return response;
            }
            if (status == 200)
            {
                try
                {
                    var root = JsonNode.Parse(body);
                    var draft = root["draft"];
                    if (draft == null || draft.Kind != JsonKind.Object || draft["items"]?.Kind != JsonKind.Array)
                        throw new FormatException("回應沒有草稿");
                    response.Draft = SceneDraft.FromJson(Serialize(draft));
                    var preview = root["rectifiedPreview"];
                    if (preview?.Kind == JsonKind.String) response.RectifiedPreviewJpeg = Convert.FromBase64String(preview.String);
                    return response;
                }
                catch (Exception exception) when (exception is JsonParseException || exception is FormatException || exception is NullReferenceException)
                {
                    response.Kind = RecognitionFailure.ModelError;
                    response.Message = "服務的回應格式錯誤";
                    return response;
                }
            }
            try
            {
                var root = JsonNode.Parse(body ?? "{}");
                response.ErrorCode = root["error"]?.String ?? string.Empty;
                response.Message = root["message"]?.String ?? string.Empty;
            }
            catch (JsonParseException)
            {
                response.Message = body ?? string.Empty;
            }
            response.Kind = status switch
            {
                400 => RecognitionFailure.InvalidInput,
                401 => RecognitionFailure.Unauthorized,
                413 => RecognitionFailure.TooLarge,
                429 => RecognitionFailure.RateLimited,
                504 => RecognitionFailure.Timeout,
                _ => RecognitionFailure.ModelError,
            };
            return response;
        }

        private static string Serialize(JsonNode node) => node.ToJson();
    }

    /// <summary>送出辨識的方式：正式的 HTTP、本機 mock（不連網）、驗證用的假服務。</summary>
    public interface IRecognitionTransport
    {
        Awaitable<RecognitionResponse> SendAsync(RecognitionRequest request, Func<bool> cancelled);
    }

    /// <summary>以 UnityWebRequest 送出 multipart（照片、tank JSON、catalogVersion、clientVersion），逾時 90 秒。</summary>
    public sealed class HttpRecognitionTransport : IRecognitionTransport
    {
        private readonly string url;
        private readonly string token;
        private readonly int timeoutSeconds;

        public HttpRecognitionTransport(string serviceUrl, string bearerToken, int timeout = 90)
        {
            url = serviceUrl.TrimEnd('/') + "/v1/recognize";
            token = bearerToken;
            timeoutSeconds = timeout;
        }

        public async Awaitable<RecognitionResponse> SendAsync(RecognitionRequest request, Func<bool> cancelled)
        {
            var form = new List<IMultipartFormSection>
            {
                new MultipartFormFileSection("photo", request.PhotoJpeg, "tank.jpg", "image/jpeg"),
                new MultipartFormDataSection("tank", request.TankJson()),
                new MultipartFormDataSection("catalogVersion", request.CatalogVersion),
                new MultipartFormDataSection("clientVersion", request.ClientVersion),
            };
            using var web = UnityWebRequest.Post(url, form);
            web.timeout = timeoutSeconds;
            if (!string.IsNullOrEmpty(token)) web.SetRequestHeader("Authorization", "Bearer " + token);
            var operation = web.SendWebRequest();
            while (!operation.isDone)
            {
                if (cancelled != null && cancelled())
                {
                    web.Abort();
                    return new RecognitionResponse { Kind = RecognitionFailure.Cancelled };
                }
                await Awaitable.NextFrameAsync();
            }
            var status = (int)web.responseCode;
            var error = web.result == UnityWebRequest.Result.ConnectionError ? web.error : null;
            return RecognitionResponse.FromHttp(status, web.downloadHandler?.text, error);
        }
    }

    /// <summary>本機 mock：不連網，直接回傳範例草稿（開發與驗證使用）。</summary>
    public sealed class MockRecognitionTransport : IRecognitionTransport
    {
        private readonly string draftJson;

        public MockRecognitionTransport(string exampleDraftJson) => draftJson = exampleDraftJson;

        public async Awaitable<RecognitionResponse> SendAsync(RecognitionRequest request, Func<bool> cancelled)
        {
            await Awaitable.NextFrameAsync();
            if (cancelled != null && cancelled()) return new RecognitionResponse { Kind = RecognitionFailure.Cancelled };
            var draft = SceneDraft.FromJson(draftJson);
            draft.tankInnerSizeM = request.InnerSizeM;
            draft.frontCornersPx = request.FrontCornersPx;
            draft.waterLevel01 = request.WaterLevel01;
            return new RecognitionResponse { Status = 200, Draft = draft };
        }
    }

    /// <summary>
    /// 服務的設定：網址與開發用權杖。權杖不寫進 repo：依序讀環境變數 AQ_RECOGNITION_TOKEN、
    /// persistentDataPath/Reconstruction/token.txt。useMock 時不連網。
    /// </summary>
    [CreateAssetMenu(menuName = "Aquarium/Reconstruction Service Settings", fileName = "ReconstructionService")]
    public sealed class ReconstructionServiceSettings : ScriptableObject
    {
        [SerializeField] private string serviceUrl = "http://127.0.0.1:8080";
        [SerializeField] private bool useMock = true;
        [Range(10, 180)] [SerializeField] private int timeoutSeconds = 90;
        [Tooltip("mock 模式回傳的範例草稿")]
        [SerializeField] private TextAsset mockDraft;

        public string ServiceUrl => serviceUrl;
        public bool UseMock => useMock;
        public int TimeoutSeconds => timeoutSeconds;

        public static string TokenPath => Path.Combine(Application.persistentDataPath, "Reconstruction", "token.txt");

        public static string LoadToken()
        {
            var token = Environment.GetEnvironmentVariable("AQ_RECOGNITION_TOKEN");
            if (!string.IsNullOrEmpty(token)) return token.Trim();
            return File.Exists(TokenPath) ? File.ReadAllText(TokenPath, Encoding.UTF8).Trim() : string.Empty;
        }

        public IRecognitionTransport CreateTransport() =>
            useMock ? new MockRecognitionTransport(mockDraft != null ? mockDraft.text : "{}") : new HttpRecognitionTransport(serviceUrl, LoadToken(), timeoutSeconds);
    }
}
