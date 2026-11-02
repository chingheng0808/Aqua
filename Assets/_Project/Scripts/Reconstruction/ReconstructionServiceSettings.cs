using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 服務的設定：網址與開發用權杖。權杖不寫進 repo：依序讀環境變數 AQ_RECOGNITION_TOKEN、
    /// persistentDataPath/Reconstruction/token.txt。useMock 時不連網。
    /// Unity 序列化資產要求 ScriptableObject 位於與類別同名的檔案。
    /// </summary>
    [CreateAssetMenu(menuName = "Aquarium/Reconstruction Service Settings", fileName = "ReconstructionService")]
    public sealed class ReconstructionServiceSettings : ScriptableObject
    {
        [SerializeField] private string serviceUrl = "http://127.0.0.1:8081";
        [SerializeField] private bool useMock = false;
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
