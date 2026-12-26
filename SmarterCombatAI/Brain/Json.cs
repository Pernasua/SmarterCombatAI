using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace SmarterCombatAI.Brain
{
    /// <summary>A JSON value with file and member paths for model validation errors.</summary>
    internal sealed class JsonValue
    {
        private static readonly JsonDocumentOptions Options = new JsonDocumentOptions
        {
            AllowDuplicateProperties = false,
            MaxDepth = 64,
        };

        private readonly JsonElement value;

        private JsonValue(JsonElement value, string file, string path)
        {
            this.value = value;
            File = file;
            Path = path;
        }

        public JsonValueKind Kind => value.ValueKind;
        public string File { get; }
        public string Path { get; }
        public bool IsNull => Kind == JsonValueKind.Null;

        public static JsonValue Parse(string text, string file)
        {
            ArgumentNullException.ThrowIfNull(text);
            // Accept the BOM left by callers that decode UTF-8 bytes directly.
            int start = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
            try
            {
                // JsonElement.Parse owns its storage; child values remain valid after this call.
                return new JsonValue(JsonElement.Parse(text.AsSpan(start), Options), file, "$");
            }
            catch (JsonException e)
            {
                string location = e.LineNumber.HasValue && e.BytePositionInLine.HasValue
                    ? $" at line {e.LineNumber.Value + 1}, column {e.BytePositionInLine.Value + 1}"
                    : "";
                throw new ModelFormatException(file, "invalid JSON" + location + ": " + e.Message, e);
            }
            catch (InvalidOperationException e)
            {
                // Duplicate-key detection decodes escaped property names during parsing.
                throw new ModelFormatException(file, "invalid JSON: " + e.Message, e);
            }
        }

        public IReadOnlyList<JsonValue> Items
        {
            get
            {
                Require(JsonValueKind.Array, "an array");
                var items = new List<JsonValue>(value.GetArrayLength());
                foreach (JsonElement item in value.EnumerateArray())
                {
                    string index = items.Count.ToString(CultureInfo.InvariantCulture);
                    items.Add(new JsonValue(item, File, Path + "[" + index + "]"));
                }
                return items;
            }
        }

        public IReadOnlyList<KeyValuePair<string, JsonValue>> Members
        {
            get
            {
                Require(JsonValueKind.Object, "an object");
                var members = new List<KeyValuePair<string, JsonValue>>();
                foreach (JsonProperty member in value.EnumerateObject())
                {
                    string name = member.Name;
                    members.Add(new KeyValuePair<string, JsonValue>(name,
                        new JsonValue(member.Value, File, Path + "." + name)));
                }
                return members;
            }
        }

        public bool HasMember(string name)
        {
            Require(JsonValueKind.Object, "an object");
            return value.TryGetProperty(name, out _);
        }

        public JsonValue Member(string name) =>
            OptionalMember(name) ?? throw Error("missing member \"" + name + "\"");

        /// <summary>A missing member returns null; a present JSON null remains a value.</summary>
        public JsonValue OptionalMember(string name)
        {
            Require(JsonValueKind.Object, "an object");
            return value.TryGetProperty(name, out JsonElement member)
                ? new JsonValue(member, File, Path + "." + name)
                : null;
        }

        public string AsString()
        {
            Require(JsonValueKind.String, "a string");
            try
            {
                return value.GetString();
            }
            catch (InvalidOperationException e)
            {
                // Escaped string values are decoded only when read.
                throw new ModelFormatException(File, Path + ": invalid string: " + e.Message, e);
            }
        }

        public bool AsBool()
        {
            if (Kind != JsonValueKind.True && Kind != JsonValueKind.False)
                throw Error("expected true or false, found " + Describe());
            return value.GetBoolean();
        }

        public long AsLong()
        {
            Require(JsonValueKind.Number, "an integer");
            if (!value.TryGetInt64(out long number))
                throw Error("expected an integer, found " + value.GetRawText());
            return number;
        }

        public int AsInt()
        {
            long number = AsLong();
            if (number < int.MinValue || number > int.MaxValue)
                throw Error("integer " + value.GetRawText() + " is out of range");
            return (int)number;
        }

        public double AsDouble()
        {
            Require(JsonValueKind.Number, "a number");
            return value.GetDouble();
        }

        /// <summary>Float32 is the precision used for the simulator's scales.</summary>
        public float AsFloat() => (float)AsDouble();

        public List<string> AsStringList()
        {
            IReadOnlyList<JsonValue> items = Items;
            var result = new List<string>(items.Count);
            foreach (JsonValue item in items)
                result.Add(item.AsString());
            return result;
        }

        public ModelFormatException Error(string message) => new ModelFormatException(File, Path + ": " + message);

        private void Require(JsonValueKind kind, string expected)
        {
            if (Kind != kind)
                throw Error("expected " + expected + ", found " + Describe());
        }

        private string Describe()
        {
            switch (Kind)
            {
                case JsonValueKind.Null: return "null";
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                case JsonValueKind.Number: return "the number " + value.GetRawText();
                case JsonValueKind.String: return "a string";
                case JsonValueKind.Array: return "an array";
                default: return "an object";
            }
        }
    }
}
