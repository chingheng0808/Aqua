using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Aquarium.Reconstruction
{
    /// <summary>JSON 節點的種類。</summary>
    public enum JsonKind
    {
        Null,
        Bool,
        Number,
        String,
        Array,
        Object,
    }

    /// <summary>
    /// 小型 JSON 樹（AQ-156）。JsonUtility 分不出「欄位缺少」與「值為 0」，也不會回報未知欄位，
    /// 場景描述的驗證需要兩者，所以自己解析成樹再逐欄位轉換。物件保留鍵的順序，數字以 double 保存。
    /// </summary>
    public sealed class JsonNode
    {
        public JsonKind Kind { get; private set; }
        public bool Bool { get; private set; }
        public double Number { get; private set; }
        public string String { get; private set; }
        public List<JsonNode> Items { get; private set; }
        /// <summary>物件的成員（依出現順序）。</summary>
        public List<KeyValuePair<string, JsonNode>> Members { get; private set; }
        /// <summary>節點在原文的位置（1 起算），錯誤訊息使用。</summary>
        public int Line { get; private set; }
        public int Column { get; private set; }

        public static JsonNode Null() => new JsonNode { Kind = JsonKind.Null };
        public static JsonNode From(bool value) => new JsonNode { Kind = JsonKind.Bool, Bool = value };
        public static JsonNode From(double value) => new JsonNode { Kind = JsonKind.Number, Number = value };
        public static JsonNode From(string value) => value == null ? Null() : new JsonNode { Kind = JsonKind.String, String = value };
        public static JsonNode NewArray() => new JsonNode { Kind = JsonKind.Array, Items = new List<JsonNode>() };
        public static JsonNode NewObject() => new JsonNode { Kind = JsonKind.Object, Members = new List<KeyValuePair<string, JsonNode>>() };

        public JsonNode this[string key]
        {
            get
            {
                if (Kind != JsonKind.Object) return null;
                foreach (var member in Members)
                    if (member.Key == key) return member.Value;
                return null;
            }
        }

        public bool Has(string key) => this[key] != null;

        /// <summary>設定（或取代）物件成員，保留原本的位置。</summary>
        public void Set(string key, JsonNode value)
        {
            for (var i = 0; i < Members.Count; i++)
                if (Members[i].Key == key)
                {
                    Members[i] = new KeyValuePair<string, JsonNode>(key, value);
                    return;
                }
            Members.Add(new KeyValuePair<string, JsonNode>(key, value));
        }

        public bool Remove(string key)
        {
            for (var i = 0; i < Members.Count; i++)
                if (Members[i].Key == key)
                {
                    Members.RemoveAt(i);
                    return true;
                }
            return false;
        }

        public string KindName => Kind switch
        {
            JsonKind.Null => "null",
            JsonKind.Bool => "布林值",
            JsonKind.Number => "數字",
            JsonKind.String => "字串",
            JsonKind.Array => "陣列",
            _ => "物件",
        };

        // ------------------------------------------------------------------
        // 建構與寫出
        // ------------------------------------------------------------------

        public static JsonNode From(int value) => From((double)value);

        public static JsonNode From(float value) => From((double)value);

        /// <summary>陣列加入元素（回傳自己，方便串接）。</summary>
        public JsonNode Add(JsonNode item)
        {
            Items.Add(item);
            return this;
        }

        /// <summary>
        /// 寫出 JSON：2 空白縮排、LF 換行；數字以 InvariantCulture 的最短往返格式（float 精度的值寫成 float 的 "R"，整數不帶小數點）。
        /// 只有數字的短陣列（例如座標 [x, y]）寫在同一行。
        /// </summary>
        public string ToJson()
        {
            var builder = new StringBuilder();
            Write(builder, 0);
            return builder.Append('\n').ToString();
        }

        private void Write(StringBuilder builder, int depth)
        {
            switch (Kind)
            {
                case JsonKind.Null: builder.Append("null"); break;
                case JsonKind.Bool: builder.Append(Bool ? "true" : "false"); break;
                case JsonKind.Number: builder.Append(FormatNumber(Number)); break;
                case JsonKind.String: WriteString(builder, String); break;
                case JsonKind.Array:
                    if (Items.Count == 0)
                    {
                        builder.Append("[]");
                        break;
                    }
                    var inline = Items.Count <= 4 && Items.TrueForAll(i => i.Kind == JsonKind.Number);
                    builder.Append('[');
                    for (var i = 0; i < Items.Count; i++)
                    {
                        if (i > 0) builder.Append(inline ? ", " : ",");
                        if (!inline) builder.Append('\n').Append(' ', (depth + 1) * 2);
                        Items[i].Write(builder, depth + 1);
                    }
                    if (!inline) builder.Append('\n').Append(' ', depth * 2);
                    builder.Append(']');
                    break;
                default:
                    if (Members.Count == 0)
                    {
                        builder.Append("{}");
                        break;
                    }
                    builder.Append('{');
                    for (var i = 0; i < Members.Count; i++)
                    {
                        if (i > 0) builder.Append(',');
                        builder.Append('\n').Append(' ', (depth + 1) * 2);
                        WriteString(builder, Members[i].Key);
                        builder.Append(": ");
                        Members[i].Value.Write(builder, depth + 1);
                    }
                    builder.Append('\n').Append(' ', depth * 2).Append('}');
                    break;
            }
        }

        private static string FormatNumber(double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < 1e15) return ((long)value).ToString(CultureInfo.InvariantCulture);
            var single = (float)value;
            // 原本就是 float 精度的值（Unity 端寫入的）以 float 的最短格式寫出，不出現 0.10000000149 這類尾數。
            return single == value || Math.Abs(single - value) < 1e-9 * Math.Max(1.0, Math.Abs(value))
                ? single.ToString("R", CultureInfo.InvariantCulture)
                : value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static void WriteString(StringBuilder builder, string value)
        {
            builder.Append('"');
            foreach (var c in value ?? string.Empty)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < 0x20) builder.Append("\\u").Append(((int)c).ToString("x4"));
                        else builder.Append(c);
                        break;
                }
            }
            builder.Append('"');
        }

        // ------------------------------------------------------------------
        // 解析
        // ------------------------------------------------------------------

        /// <summary>解析 JSON；格式錯誤時丟出 <see cref="JsonParseException"/>（含行與欄）。</summary>
        public static JsonNode Parse(string text)
        {
            var parser = new Parser(text ?? string.Empty);
            parser.SkipWhitespace();
            var root = parser.ReadValue(0);
            parser.SkipWhitespace();
            if (!parser.AtEnd) parser.Fail("JSON 結尾之後還有多餘的內容");
            return root;
        }

        private sealed class Parser
        {
            private const int MaxDepth = 64;
            private readonly string text;
            private int index;
            private int line = 1;
            private int lineStart;

            public Parser(string text) => this.text = text;

            public bool AtEnd => index >= text.Length;

            public void Fail(string message) => throw new JsonParseException(message, line, index - lineStart + 1);

            public void SkipWhitespace()
            {
                while (index < text.Length)
                {
                    var c = text[index];
                    if (c == '\n') { line++; index++; lineStart = index; }
                    else if (c == ' ' || c == '\t' || c == '\r' || c == '﻿') index++;
                    else break;
                }
            }

            public JsonNode ReadValue(int depth)
            {
                if (depth > MaxDepth) Fail("巢狀層數過深");
                if (AtEnd) Fail("JSON 意外結束");
                var startLine = line;
                var startColumn = index - lineStart + 1;
                JsonNode node;
                var c = text[index];
                if (c == '{') node = ReadObject(depth);
                else if (c == '[') node = ReadArray(depth);
                else if (c == '"') node = From(ReadString());
                else if (c == 't') { Expect("true"); node = From(true); }
                else if (c == 'f') { Expect("false"); node = From(false); }
                else if (c == 'n') { Expect("null"); node = Null(); }
                else if (c == '-' || (c >= '0' && c <= '9')) node = From(ReadNumber());
                else
                {
                    Fail($"無法辨識的字元「{c}」");
                    return null;
                }
                node.Line = startLine;
                node.Column = startColumn;
                return node;
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(text, index, word, 0, word.Length) != 0) Fail($"應為 {word}");
                index += word.Length;
            }

            private JsonNode ReadObject(int depth)
            {
                var node = NewObject();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                index++;
                SkipWhitespace();
                if (!AtEnd && text[index] == '}') { index++; return node; }
                while (true)
                {
                    SkipWhitespace();
                    if (AtEnd || text[index] != '"') Fail("物件的鍵必須是字串");
                    var key = ReadString();
                    if (!keys.Add(key)) Fail($"重複的鍵「{key}」");
                    SkipWhitespace();
                    if (AtEnd || text[index] != ':') Fail("鍵之後應為「:」");
                    index++;
                    SkipWhitespace();
                    node.Members.Add(new KeyValuePair<string, JsonNode>(key, ReadValue(depth + 1)));
                    SkipWhitespace();
                    if (AtEnd) Fail("物件沒有結束");
                    if (text[index] == ',') { index++; continue; }
                    if (text[index] == '}') { index++; return node; }
                    Fail("物件成員之間應為「,」");
                }
            }

            private JsonNode ReadArray(int depth)
            {
                var node = NewArray();
                index++;
                SkipWhitespace();
                if (!AtEnd && text[index] == ']') { index++; return node; }
                while (true)
                {
                    SkipWhitespace();
                    node.Items.Add(ReadValue(depth + 1));
                    SkipWhitespace();
                    if (AtEnd) Fail("陣列沒有結束");
                    if (text[index] == ',') { index++; continue; }
                    if (text[index] == ']') { index++; return node; }
                    Fail("陣列元素之間應為「,」");
                }
            }

            private string ReadString()
            {
                var builder = new StringBuilder();
                index++;
                while (true)
                {
                    if (AtEnd) Fail("字串沒有結束");
                    var c = text[index++];
                    if (c == '"') return builder.ToString();
                    if (c == '\n') Fail("字串中不能換行");
                    if (c != '\\') { builder.Append(c); continue; }
                    if (AtEnd) Fail("字串沒有結束");
                    var escape = text[index++];
                    switch (escape)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                            var code = 0;
                            if (index + 4 > text.Length ||
                                !int.TryParse(text.Substring(index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                Fail("\\u 之後應為 4 位十六進位數字");
                            builder.Append((char)code);
                            index += 4;
                            break;
                        default:
                            Fail($"無效的跳脫字元「\\{escape}」");
                            break;
                    }
                }
            }

            private double ReadNumber()
            {
                var start = index;
                if (text[index] == '-') index++;
                while (index < text.Length && "0123456789.eE+-".IndexOf(text[index]) >= 0) index++;
                var token = text.Substring(start, index - start);
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                    double.IsNaN(value) || double.IsInfinity(value))
                    Fail($"無效的數字「{token}」");
                return value;
            }
        }
    }

    /// <summary>JSON 格式錯誤（含行與欄）。</summary>
    public sealed class JsonParseException : Exception
    {
        public int Line { get; }
        public int Column { get; }

        public JsonParseException(string message, int line, int column) : base($"第 {line} 行第 {column} 欄：{message}")
        {
            Line = line;
            Column = column;
        }
    }
}
