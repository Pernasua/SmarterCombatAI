using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SmarterCombatAI.Brain
{
    internal enum JsonKind
    {
        Null,
        Bool,
        Number,
        String,
        Array,
        Object,
    }

    /// <summary>
    /// A parsed JSON value that knows its file and its path in the document, so a reader's error names
    /// the member at fault (<c>schema.json: $.families[3].fields[2].width: expected an integer</c>).
    /// </summary>
    /// <remarks>
    /// The mod reads its model folder with this strict RFC 8259 parser rather than a library: RimWorld's
    /// Mono ships no JSON reader the Brain code could rely on. Numbers keep their literal text and are
    /// converted on access, so an integer member must be written as one.
    /// </remarks>
    internal sealed class JsonValue
    {
        private readonly string scalar;
        private readonly List<JsonValue> items;
        private readonly List<KeyValuePair<string, JsonValue>> members;
        private readonly Dictionary<string, JsonValue> memberIndex;

        private JsonValue(JsonKind kind, string file, string path, string scalar,
            List<JsonValue> items, List<KeyValuePair<string, JsonValue>> members)
        {
            Kind = kind;
            File = file;
            Path = path;
            this.scalar = scalar;
            this.items = items;
            this.members = members;
            if (members != null)
            {
                memberIndex = new Dictionary<string, JsonValue>(members.Count, StringComparer.Ordinal);
                foreach (KeyValuePair<string, JsonValue> member in members)
                {
                    memberIndex.Add(member.Key, member.Value);
                }
            }
        }

        public JsonKind Kind { get; }

        public string File { get; }

        public string Path { get; }

        public bool IsNull => Kind == JsonKind.Null;

        public static JsonValue Parse(string text, string file)
        {
            return new Parser(text, file).ParseDocument();
        }

        public IReadOnlyList<JsonValue> Items
        {
            get
            {
                Require(JsonKind.Array, "an array");
                return items;
            }
        }

        public IReadOnlyList<KeyValuePair<string, JsonValue>> Members
        {
            get
            {
                Require(JsonKind.Object, "an object");
                return members;
            }
        }

        public bool HasMember(string name)
        {
            Require(JsonKind.Object, "an object");
            return memberIndex.ContainsKey(name);
        }

        public JsonValue Member(string name)
        {
            Require(JsonKind.Object, "an object");
            if (!memberIndex.TryGetValue(name, out JsonValue value))
            {
                throw Error("missing member \"" + name + "\"");
            }

            return value;
        }

        /// <summary>The member, or null when the object lacks it (a present JSON null is returned as is).</summary>
        public JsonValue OptionalMember(string name)
        {
            Require(JsonKind.Object, "an object");
            memberIndex.TryGetValue(name, out JsonValue value);
            return value;
        }

        public string AsString()
        {
            Require(JsonKind.String, "a string");
            return scalar;
        }

        public bool AsBool()
        {
            Require(JsonKind.Bool, "true or false");
            return scalar == "true";
        }

        public long AsLong()
        {
            Require(JsonKind.Number, "an integer");
            if (!long.TryParse(scalar, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
            {
                throw Error("expected an integer, found " + scalar);
            }

            return value;
        }

        public int AsInt()
        {
            long value = AsLong();
            if (value < int.MinValue || value > int.MaxValue)
            {
                throw Error("integer " + scalar + " is out of range");
            }

            return (int)value;
        }

        public double AsDouble()
        {
            Require(JsonKind.Number, "a number");
            return double.Parse(scalar, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>The number as float32, the precision the simulator writes its scales in.</summary>
        public float AsFloat()
        {
            return (float)AsDouble();
        }

        public List<string> AsStringList()
        {
            IReadOnlyList<JsonValue> list = Items;
            var result = new List<string>(list.Count);
            foreach (JsonValue item in list)
            {
                result.Add(item.AsString());
            }

            return result;
        }

        public ModelFormatException Error(string message)
        {
            return new ModelFormatException(File, Path + ": " + message);
        }

        private void Require(JsonKind kind, string expected)
        {
            if (Kind != kind)
            {
                throw Error("expected " + expected + ", found " + Describe());
            }
        }

        private string Describe()
        {
            switch (Kind)
            {
                case JsonKind.Null: return "null";
                case JsonKind.Bool: return scalar;
                case JsonKind.Number: return "the number " + scalar;
                case JsonKind.String: return "a string";
                case JsonKind.Array: return "an array";
                default: return "an object";
            }
        }

        private sealed class Parser
        {
            private const int MaxDepth = 64;

            private readonly string text;
            private readonly string file;
            private int position;

            public Parser(string text, string file)
            {
                this.text = text ?? throw new ArgumentNullException(nameof(text));
                this.file = file;
                // A UTF-8 byte order mark decoded as text.
                if (this.text.Length > 0 && this.text[0] == '﻿')
                {
                    position = 1;
                }
            }

            public JsonValue ParseDocument()
            {
                JsonValue root = ParseValue("$", 0);
                SkipWhitespace();
                if (position != text.Length)
                {
                    throw Fail("unexpected text after the document");
                }

                return root;
            }

            private JsonValue ParseValue(string path, int depth)
            {
                if (depth > MaxDepth)
                {
                    throw Fail("nested deeper than " + MaxDepth + " levels");
                }

                SkipWhitespace();
                if (position >= text.Length)
                {
                    throw Fail("unexpected end of the document");
                }

                char c = text[position];
                switch (c)
                {
                    case '{': return ParseObject(path, depth);
                    case '[': return ParseArray(path, depth);
                    case '"': return new JsonValue(JsonKind.String, file, path, ParseString(), null, null);
                    case 't': return ParseLiteral("true", JsonKind.Bool, path);
                    case 'f': return ParseLiteral("false", JsonKind.Bool, path);
                    case 'n': return ParseLiteral("null", JsonKind.Null, path);
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return new JsonValue(JsonKind.Number, file, path, ParseNumber(), null, null);
                        }

                        throw Fail("unexpected character '" + c + "'");
                }
            }

            private JsonValue ParseObject(string path, int depth)
            {
                position++;
                var members = new List<KeyValuePair<string, JsonValue>>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                SkipWhitespace();
                if (Peek() == '}')
                {
                    position++;
                    return new JsonValue(JsonKind.Object, file, path, null, null, members);
                }

                while (true)
                {
                    SkipWhitespace();
                    if (Peek() != '"')
                    {
                        throw Fail("expected a member name");
                    }

                    string name = ParseString();
                    if (!seen.Add(name))
                    {
                        throw Fail("duplicate member \"" + name + "\" in " + path);
                    }

                    SkipWhitespace();
                    Expect(':');
                    members.Add(new KeyValuePair<string, JsonValue>(name, ParseValue(path + "." + name, depth + 1)));
                    SkipWhitespace();
                    char c = Next();
                    if (c == '}')
                    {
                        return new JsonValue(JsonKind.Object, file, path, null, null, members);
                    }

                    if (c != ',')
                    {
                        position--;
                        throw Fail("expected ',' or '}'");
                    }
                }
            }

            private JsonValue ParseArray(string path, int depth)
            {
                position++;
                var items = new List<JsonValue>();
                SkipWhitespace();
                if (Peek() == ']')
                {
                    position++;
                    return new JsonValue(JsonKind.Array, file, path, null, items, null);
                }

                while (true)
                {
                    items.Add(ParseValue(path + "[" + items.Count.ToString(CultureInfo.InvariantCulture) + "]", depth + 1));
                    SkipWhitespace();
                    char c = Next();
                    if (c == ']')
                    {
                        return new JsonValue(JsonKind.Array, file, path, null, items, null);
                    }

                    if (c != ',')
                    {
                        position--;
                        throw Fail("expected ',' or ']'");
                    }
                }
            }

            private JsonValue ParseLiteral(string literal, JsonKind kind, string path)
            {
                if (string.CompareOrdinal(text, position, literal, 0, literal.Length) != 0)
                {
                    throw Fail("unexpected character '" + text[position] + "'");
                }

                position += literal.Length;
                return new JsonValue(kind, file, path, literal, null, null);
            }

            private string ParseString()
            {
                position++;
                var builder = new StringBuilder();
                while (true)
                {
                    if (position >= text.Length)
                    {
                        throw Fail("unterminated string");
                    }

                    char c = text[position++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }

                    if (c < ' ')
                    {
                        position--;
                        throw Fail("control character in a string");
                    }

                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }

                    char escape = Next();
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
                            if (position + 4 > text.Length || !int.TryParse(text.Substring(position, 4),
                                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
                            {
                                throw Fail("bad \\u escape");
                            }

                            builder.Append((char)code);
                            position += 4;
                            break;
                        default:
                            position--;
                            throw Fail("bad escape '\\" + escape + "'");
                    }
                }
            }

            private string ParseNumber()
            {
                int start = position;
                if (Peek() == '-')
                {
                    position++;
                }

                if (Peek() == '0')
                {
                    position++;
                }
                else if (!SkipDigits())
                {
                    throw Fail("bad number");
                }

                if (Peek() == '.')
                {
                    position++;
                    if (!SkipDigits())
                    {
                        throw Fail("bad number");
                    }
                }

                if (Peek() == 'e' || Peek() == 'E')
                {
                    position++;
                    if (Peek() == '+' || Peek() == '-')
                    {
                        position++;
                    }

                    if (!SkipDigits())
                    {
                        throw Fail("bad number");
                    }
                }

                return text.Substring(start, position - start);
            }

            private bool SkipDigits()
            {
                int start = position;
                while (position < text.Length && text[position] >= '0' && text[position] <= '9')
                {
                    position++;
                }

                return position > start;
            }

            private void SkipWhitespace()
            {
                while (position < text.Length)
                {
                    char c = text[position];
                    if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
                    {
                        return;
                    }

                    position++;
                }
            }

            private char Peek()
            {
                return position < text.Length ? text[position] : '\0';
            }

            private char Next()
            {
                if (position >= text.Length)
                {
                    throw Fail("unexpected end of the document");
                }

                return text[position++];
            }

            private void Expect(char c)
            {
                if (Next() != c)
                {
                    position--;
                    throw Fail("expected '" + c + "'");
                }
            }

            private ModelFormatException Fail(string message)
            {
                int line = 1;
                int column = 1;
                for (int i = 0; i < position && i < text.Length; i++)
                {
                    if (text[i] == '\n')
                    {
                        line++;
                        column = 1;
                    }
                    else
                    {
                        column++;
                    }
                }

                return new ModelFormatException(file, "invalid JSON at line " + line + ", column " + column + ": " + message);
            }
        }
    }
}
