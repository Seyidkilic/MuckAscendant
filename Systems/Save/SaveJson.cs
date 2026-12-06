using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// Minimal JSON document model for save files and save transfers. Unlike Unity's JsonUtility it keeps every key it
    /// does not know, in its original order, so a save written by a newer version survives being re-saved by an older one.
    /// Output is plain ASCII: anything else is written as a \u escape.
    /// </summary>
    public abstract class JsonNode
    {
        public virtual JsonObject AsObject { get { return null; } }
        public virtual JsonArray AsArray { get { return null; } }
    }

    public sealed class JsonValue : JsonNode
    {
        public static readonly JsonValue Null = new JsonValue(null);

        public readonly object Value;      // null, string, double or bool

        public JsonValue(object value) { Value = value; }

        public double Number(double fallback)
        {
            if (Value is double) return (double)Value;
            if (Value is bool) return (bool)Value ? 1d : 0d;
            double parsed;
            var text = Value as string;
            return text != null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        public string Text(string fallback)
        {
            if (Value is string) return (string)Value;
            if (Value is double) return ((double)Value).ToString("R", CultureInfo.InvariantCulture);
            if (Value is bool) return (bool)Value ? "true" : "false";
            return fallback;
        }
    }

    public sealed class JsonArray : JsonNode
    {
        public readonly List<JsonNode> Items = new List<JsonNode>();

        public override JsonArray AsArray { get { return this; } }
        public int Count { get { return Items.Count; } }
        public JsonNode this[int index] { get { return index >= 0 && index < Items.Count ? Items[index] : null; } }

        public JsonArray Add(JsonNode node)
        {
            Items.Add(node ?? JsonValue.Null);
            return this;
        }

        public JsonArray Add(double value) { return Add(new JsonValue(value)); }
        public JsonArray Add(string value) { return Add(new JsonValue(value)); }

        public double Number(int index, double fallback)
        {
            var value = this[index] as JsonValue;
            return value != null ? value.Number(fallback) : fallback;
        }
    }

    public sealed class JsonObject : JsonNode
    {
        private readonly List<KeyValuePair<string, JsonNode>> entries = new List<KeyValuePair<string, JsonNode>>();

        public override JsonObject AsObject { get { return this; } }
        public IEnumerable<KeyValuePair<string, JsonNode>> Entries { get { return entries; } }
        public int Count { get { return entries.Count; } }

        private int IndexOf(string key)
        {
            for (int i = 0; i < entries.Count; i++) if (entries[i].Key == key) return i;
            return -1;
        }

        public JsonNode Get(string key)
        {
            int index = IndexOf(key);
            return index >= 0 ? entries[index].Value : null;
        }

        public bool Has(string key) { return IndexOf(key) >= 0; }

        /// <summary>Replaces the value in place (keeping the key's position) or appends a new key.</summary>
        public JsonObject Set(string key, JsonNode node)
        {
            node = node ?? JsonValue.Null;
            int index = IndexOf(key);
            if (index >= 0) entries[index] = new KeyValuePair<string, JsonNode>(key, node);
            else entries.Add(new KeyValuePair<string, JsonNode>(key, node));
            return this;
        }

        public JsonObject Set(string key, double value) { return Set(key, new JsonValue(value)); }
        public JsonObject Set(string key, string value) { return Set(key, value != null ? new JsonValue(value) : JsonValue.Null); }
        public JsonObject Set(string key, bool value) { return Set(key, new JsonValue(value)); }

        public void Remove(string key)
        {
            int index = IndexOf(key);
            if (index >= 0) entries.RemoveAt(index);
        }

        public JsonObject Obj(string key) { var node = Get(key); return node != null ? node.AsObject : null; }
        public JsonArray Arr(string key) { var node = Get(key); return node != null ? node.AsArray : null; }

        public double Num(string key, double fallback)
        {
            var value = Get(key) as JsonValue;
            return value != null ? value.Number(fallback) : fallback;
        }

        public float Float(string key, float fallback)
        {
            double value = Num(key, fallback);
            return double.IsNaN(value) || double.IsInfinity(value) ? fallback : (float)value;
        }

        public int Int(string key, int fallback)
        {
            double value = Num(key, fallback);
            if (double.IsNaN(value) || value < int.MinValue || value > int.MaxValue) return fallback;
            return (int)Math.Round(value);
        }

        public bool Bool(string key, bool fallback)
        {
            var value = Get(key) as JsonValue;
            return value != null && value.Value is bool ? (bool)value.Value : fallback;
        }

        public string Str(string key, string fallback)
        {
            var value = Get(key) as JsonValue;
            return value != null ? value.Text(fallback) : fallback;
        }

        /// <summary>The child object under <paramref name="key"/>, created when missing.</summary>
        public JsonObject Child(string key)
        {
            JsonObject child = Obj(key);
            if (child != null) return child;
            child = new JsonObject();
            Set(key, child);
            return child;
        }
    }

    public sealed class JsonException : Exception
    {
        public JsonException(string message) : base(message) { }
    }

    public static class Json
    {
        private const int MaxDepth = 64;

        public static JsonNode Parse(string text)
        {
            if (text == null) throw new JsonException("no text");
            int position = 0;
            JsonNode node = ParseValue(text, ref position, 0);
            SkipSpace(text, ref position);
            if (position != text.Length) throw new JsonException("unexpected text at " + position);
            return node;
        }

        public static JsonObject ParseObject(string text)
        {
            JsonObject root = Parse(text) as JsonObject;
            if (root == null) throw new JsonException("the document is not a JSON object");
            return root;
        }

        public static string Write(JsonNode node, bool indented)
        {
            var builder = new StringBuilder(4096);
            WriteNode(builder, node, indented, 0);
            if (indented) builder.Append('\n');
            return builder.ToString();
        }

        // ---------------------------------------------------------------- reading

        private static void SkipSpace(string text, ref int position)
        {
            while (position < text.Length && (text[position] == ' ' || text[position] == '\t' || text[position] == '\r' || text[position] == '\n' || text[position] == '\uFEFF')) position++;
        }

        private static JsonNode ParseValue(string text, ref int position, int depth)
        {
            if (depth > MaxDepth) throw new JsonException("nested too deeply");
            SkipSpace(text, ref position);
            if (position >= text.Length) throw new JsonException("unexpected end");
            char c = text[position];
            switch (c)
            {
                case '{': return ParseObject(text, ref position, depth);
                case '[': return ParseArray(text, ref position, depth);
                case '"': return new JsonValue(ParseString(text, ref position));
                case 't': Expect(text, ref position, "true"); return new JsonValue(true);
                case 'f': Expect(text, ref position, "false"); return new JsonValue(false);
                case 'n': Expect(text, ref position, "null"); return JsonValue.Null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9')) return new JsonValue(ParseNumber(text, ref position));
                    throw new JsonException("unexpected character at " + position);
            }
        }

        private static void Expect(string text, ref int position, string word)
        {
            if (string.CompareOrdinal(text, position, word, 0, word.Length) != 0) throw new JsonException("unexpected text at " + position);
            position += word.Length;
        }

        private static JsonObject ParseObject(string text, ref int position, int depth)
        {
            var result = new JsonObject();
            position++;
            SkipSpace(text, ref position);
            if (position < text.Length && text[position] == '}')
            {
                position++;
                return result;
            }
            while (true)
            {
                SkipSpace(text, ref position);
                if (position >= text.Length || text[position] != '"') throw new JsonException("expected a key at " + position);
                string key = ParseString(text, ref position);
                SkipSpace(text, ref position);
                if (position >= text.Length || text[position] != ':') throw new JsonException("expected ':' at " + position);
                position++;
                result.Set(key, ParseValue(text, ref position, depth + 1));
                SkipSpace(text, ref position);
                if (position >= text.Length) throw new JsonException("unexpected end");
                if (text[position] == ',') { position++; continue; }
                if (text[position] == '}') { position++; return result; }
                throw new JsonException("expected ',' or '}' at " + position);
            }
        }

        private static JsonArray ParseArray(string text, ref int position, int depth)
        {
            var result = new JsonArray();
            position++;
            SkipSpace(text, ref position);
            if (position < text.Length && text[position] == ']')
            {
                position++;
                return result;
            }
            while (true)
            {
                result.Add(ParseValue(text, ref position, depth + 1));
                SkipSpace(text, ref position);
                if (position >= text.Length) throw new JsonException("unexpected end");
                if (text[position] == ',') { position++; continue; }
                if (text[position] == ']') { position++; return result; }
                throw new JsonException("expected ',' or ']' at " + position);
            }
        }

        private static string ParseString(string text, ref int position)
        {
            var builder = new StringBuilder();
            position++;
            while (position < text.Length)
            {
                char c = text[position++];
                if (c == '"') return builder.ToString();
                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }
                if (position >= text.Length) break;
                char escape = text[position++];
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
                        int code;
                        if (position + 4 > text.Length || !int.TryParse(text.Substring(position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            throw new JsonException("bad escape at " + position);
                        builder.Append((char)code);
                        position += 4;
                        break;
                    default: throw new JsonException("bad escape at " + position);
                }
            }
            throw new JsonException("unterminated string");
        }

        private static double ParseNumber(string text, ref int position)
        {
            int start = position;
            while (position < text.Length && "+-0123456789.eE".IndexOf(text[position]) >= 0) position++;
            double value;
            if (!double.TryParse(text.Substring(start, position - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw new JsonException("bad number at " + start);
            return value;
        }

        // ---------------------------------------------------------------- writing

        private static void NewLine(StringBuilder builder, bool indented, int depth)
        {
            if (!indented) return;
            builder.Append('\n');
            builder.Append(' ', depth * 2);
        }

        private static void WriteNode(StringBuilder builder, JsonNode node, bool indented, int depth)
        {
            var obj = node as JsonObject;
            if (obj != null)
            {
                if (obj.Count == 0) { builder.Append("{}"); return; }
                builder.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, JsonNode> entry in obj.Entries)
                {
                    if (!first) builder.Append(',');
                    first = false;
                    NewLine(builder, indented, depth + 1);
                    WriteString(builder, entry.Key);
                    builder.Append(indented ? ": " : ":");
                    WriteNode(builder, entry.Value, indented, depth + 1);
                }
                NewLine(builder, indented, depth);
                builder.Append('}');
                return;
            }
            var array = node as JsonArray;
            if (array != null)
            {
                if (array.Count == 0) { builder.Append("[]"); return; }
                // Arrays of plain numbers (positions, id ranges) stay on one line.
                bool flat = true;
                foreach (JsonNode item in array.Items) flat &= item is JsonValue;
                builder.Append('[');
                for (int i = 0; i < array.Count; i++)
                {
                    if (i > 0) builder.Append(flat && indented ? ", " : ",");
                    if (!flat) NewLine(builder, indented, depth + 1);
                    WriteNode(builder, array.Items[i], indented, depth + 1);
                }
                if (!flat) NewLine(builder, indented, depth);
                builder.Append(']');
                return;
            }
            var value = node as JsonValue;
            object raw = value != null ? value.Value : null;
            if (raw == null) builder.Append("null");
            else if (raw is bool) builder.Append((bool)raw ? "true" : "false");
            else if (raw is double) WriteNumber(builder, (double)raw);
            else WriteString(builder, raw.ToString());
        }

        private static void WriteNumber(StringBuilder builder, double number)
        {
            if (double.IsNaN(number) || double.IsInfinity(number)) number = 0d;
            if (Math.Abs(number) < 1e15 && number == Math.Floor(number)) builder.Append(((long)number).ToString(CultureInfo.InvariantCulture));
            else builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder builder, string text)
        {
            builder.Append('"');
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c > 0x7E) builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else builder.Append(c);
                        break;
                }
            }
            builder.Append('"');
        }
    }
}
