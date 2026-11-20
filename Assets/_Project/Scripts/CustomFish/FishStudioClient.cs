using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Aquarium.Reconstruction;
using UnityEngine;
using UnityEngine.Networking;

namespace Aquarium.CustomFish
{
    /// <summary>
    /// 本機 Fish Studio 服務（Services/fishstudio，預設 http://127.0.0.1:8082）的用戶端。
    /// 權杖不寫進專案：依序讀環境變數 FS_TOKEN、persistentDataPath/FishStudio/token.txt（由服務啟動器寫入）。
    /// </summary>
    public sealed class FishStudioClient
    {
        public sealed class Response
        {
            public int Status;
            public string Text;
            public byte[] Data;
            public string Error;
            public bool Ok => Status >= 200 && Status < 300 && Error == null;

            /// <summary>給玩家看的錯誤訊息：連線失敗、權杖、服務回傳的 detail.message。</summary>
            public string Message
            {
                get
                {
                    if (Status == 0) return "無法連線 Fish Studio 服務；請雙擊 Services/fishstudio/Start Fish Studio.command 啟動。";
                    if (Status == 401) return "Fish Studio 權杖無效；請重新啟動服務。";
                    try
                    {
                        var detail = JsonNode.Parse(Text)?["detail"];
                        var message = detail?["message"];
                        if (message != null && message.Kind == JsonKind.String) return message.String;
                    }
                    catch (JsonParseException) { }
                    return $"Fish Studio 回應錯誤（HTTP {Status}）";
                }
            }

            public JsonNode Json() => JsonNode.Parse(Text);
        }

        private readonly string baseUrl;
        private readonly string token;
        private readonly int timeoutSeconds;

        public FishStudioClient(string serviceUrl, int timeout = 30)
        {
            baseUrl = serviceUrl.TrimEnd('/');
            token = LoadToken();
            timeoutSeconds = timeout;
        }

        public static string TokenPath => Path.Combine(Application.persistentDataPath, "FishStudio", "token.txt");

        public static string LoadToken()
        {
            var token = Environment.GetEnvironmentVariable("FS_TOKEN");
            if (!string.IsNullOrEmpty(token)) return token.Trim();
            return File.Exists(TokenPath) ? File.ReadAllText(TokenPath, Encoding.UTF8).Trim() : string.Empty;
        }

        public static string Segment(string value) => Uri.EscapeDataString(value ?? string.Empty);

        public Awaitable<Response> Health() => Send(UnityWebRequest.Get(baseUrl + "/healthz"), false);
        public Awaitable<Response> Jobs() => Send(UnityWebRequest.Get(baseUrl + "/v1/jobs"));
        public Awaitable<Response> Packages() => Send(UnityWebRequest.Get(baseUrl + "/v1/packages"));
        public Awaitable<Response> Manifest(string folder) => Send(UnityWebRequest.Get($"{baseUrl}/v1/packages/{Segment(folder)}/manifest"));
        public Awaitable<Response> DownloadFile(string folder, string name) => Send(UnityWebRequest.Get($"{baseUrl}/v1/packages/{Segment(folder)}/files/{Segment(name)}"));

        public Awaitable<Response> Candidate(string jobId) => Send(UnityWebRequest.Get($"{baseUrl}/v1/jobs/{Segment(jobId)}/candidate"));

        /// <summary>確認 AI 推定的學名；scientificName 不為空時改用玩家輸入的學名。</summary>
        public Awaitable<Response> Confirm(string jobId, string scientificName)
        {
            var body = JsonNode.NewObject();
            if (!string.IsNullOrWhiteSpace(scientificName)) body.Set("scientificName", JsonNode.From(scientificName.Trim()));
            var web = new UnityWebRequest($"{baseUrl}/v1/jobs/{Segment(jobId)}/confirm", "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToJson())),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            web.SetRequestHeader("Content-Type", "application/json");
            return Send(web);
        }

        public Awaitable<Response> Delete(string jobId)
        {
            var web = UnityWebRequest.Delete($"{baseUrl}/v1/jobs/{Segment(jobId)}");
            web.downloadHandler = new DownloadHandlerBuffer();
            return Send(web);
        }

        public Awaitable<Response> Restart()
        {
            var web = new UnityWebRequest(baseUrl + "/v1/restart", "POST") { downloadHandler = new DownloadHandlerBuffer() };
            return Send(web);
        }

        public Awaitable<Response> Resume(string jobId)
        {
            var web = new UnityWebRequest($"{baseUrl}/v1/jobs/{Segment(jobId)}/resume", "POST") { downloadHandler = new DownloadHandlerBuffer() };
            return Send(web);
        }

        public Awaitable<Response> CreateSpecies(string mode, string nameZh, string description, string scientificName, string lengthCm, IReadOnlyList<byte[]> photos)
        {
            var form = new List<IMultipartFormSection>
            {
                new MultipartFormDataSection("mode", mode),
                new MultipartFormDataSection("nameZh", nameZh),
            };
            if (!string.IsNullOrWhiteSpace(description)) form.Add(new MultipartFormDataSection("description", description));
            if (!string.IsNullOrWhiteSpace(scientificName)) form.Add(new MultipartFormDataSection("scientificName", scientificName.Trim()));
            if (!string.IsNullOrWhiteSpace(lengthCm)) form.Add(new MultipartFormDataSection("lengthCm", lengthCm.Trim()));
            for (var i = 0; i < photos.Count; i++) form.Add(new MultipartFormFileSection("images", photos[i], $"photo_{i + 1}.jpg", "image/jpeg"));
            return Send(UnityWebRequest.Post(baseUrl + "/v1/species", form));
        }

        private async Awaitable<Response> Send(UnityWebRequest web, bool authorize = true)
        {
            using (web)
            {
                web.timeout = timeoutSeconds;
                if (authorize && !string.IsNullOrEmpty(token)) web.SetRequestHeader("Authorization", "Bearer " + token);
                var operation = web.SendWebRequest();
                while (!operation.isDone) await Awaitable.NextFrameAsync();
                var status = web.result == UnityWebRequest.Result.ConnectionError ? 0 : (int)web.responseCode;
                return new Response
                {
                    Status = status,
                    Text = web.downloadHandler?.text,
                    Data = web.downloadHandler?.data,
                    Error = web.result == UnityWebRequest.Result.ConnectionError ? web.error : null,
                };
            }
        }
    }
}
