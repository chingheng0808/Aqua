using System;
using UnityEngine;

namespace Aquarium.Lighting
{
    /// <summary>燈具開關模式：定時（依開燈／關燈時刻，含日出日落漸變）、常亮、關閉。</summary>
    public enum LampMode
    {
        Schedule = 0,
        AlwaysOn = 1,
        Off = 2,
    }

    /// <summary>
    /// 魚缸燈的定時開關設定（存檔版本 11）。onHour 為開始漸亮的時刻、offHour 為完全熄燈的時刻（可跨午夜）。
    /// set 為 false 代表舊存檔或尚未設定，使用 <see cref="Default"/>（05:30–19:30，與原本日夜曲線完全相同）。
    /// </summary>
    [Serializable]
    public struct LampSchedule
    {
        public bool set;
        public LampMode mode;
        [Range(0f, 24f)] public float onHour;
        [Range(0f, 24f)] public float offHour;
        [Tooltip("熄燈時保留藍色月光燈")]
        public bool moonlight;

        public static LampSchedule Default => new LampSchedule { set = true, mode = LampMode.Schedule, onHour = 5.5f, offHour = 19.5f, moonlight = true };

        /// <summary>夾住範圍；開關燈時刻相同時視為整天關燈以外的錯誤設定，改回預設長度。</summary>
        public LampSchedule Sanitized()
        {
            if (!set) return Default;
            var s = this;
            s.onHour = Mathf.Repeat(Round(onHour), 24f);
            s.offHour = Mathf.Repeat(Round(offHour), 24f);
            if (!Enum.IsDefined(typeof(LampMode), s.mode)) s.mode = LampMode.Schedule;
            if (Mathf.Approximately(s.onHour, s.offHour)) s.offHour = Mathf.Repeat(s.onHour + 14f, 24f);
            return s;
        }

        /// <summary>每天開燈的時數。</summary>
        public float Duration => Mathf.Repeat(offHour - onHour, 24f);

        /// <summary>時刻是否在開燈時段內（定時模式）。</summary>
        public bool IsWithin(float hour) => Mathf.Repeat(hour - onHour, 24f) < Duration;

        private static float Round(float hour) => Mathf.Round(hour * 4f) / 4f; // 15 分鐘一格

        public static string Format(float hour)
        {
            var minutes = Mathf.RoundToInt(Mathf.Repeat(hour, 24f) * 60f) % (24 * 60);
            return $"{minutes / 60:00}:{minutes % 60:00}";
        }
    }
}
