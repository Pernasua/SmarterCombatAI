using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// Writes one observation as JSON for review and for the parity exporter (format
    /// <c>sca-observation-dump-1</c>): a header of caller-given strings, then per family each present row
    /// with its subject (what the row stands for in the game) and per field the raw value the writer took
    /// beside the columns it wrote, then the token mask and the action mask.
    /// </summary>
    /// <remarks>
    /// <code>
    /// {"format": "sca-observation-dump-1", "schema": "rwsim-obs-schema-4", "header": {...},
    ///  "families": [{"name": "enemy", "rows": [{"row": 0, "subject": "...",
    ///    "fields": {"pos": {"raw": [3, -4], "written": [0.075, -0.1, 1.7917595, 0.6, -0.8]}, ...}}]}],
    ///  "token_mask": [1, 0, ...], "action_mask": [1, 1, 0, ...]}
    /// </code>
    /// A raw value is null when the row's writer left the field unwritten. Values are written as integers
    /// when integral, else as the shortest float that reads back the same; the features are float32.
    /// </remarks>
    public static class ObservationDump
    {
        public const string Format = "sca-observation-dump-1";

        public static string Write(FrameBuffers buffers, IList<KeyValuePair<string, string>> header, Func<SchemaFamily, int, string> subject)
        {
            ObservationSchema schema = buffers.Schema;
            var json = new StringBuilder(64 * 1024);
            json.Append("{\"format\": ").Append(Quote(Format));
            json.Append(", \"schema\": ").Append(Quote(schema.Format));
            json.Append(", \"header\": {");
            for (int i = 0; i < header.Count; i++)
            {
                json.Append(i > 0 ? ", " : "").Append(Quote(header[i].Key)).Append(": ").Append(Quote(header[i].Value));
            }

            json.Append("}, \"families\": [");
            bool firstFamily = true;
            foreach (SchemaFamily family in schema.Families)
            {
                if (family.Rows == 0)
                {
                    continue;
                }

                json.Append(firstFamily ? "\n  " : ",\n  ");
                firstFamily = false;
                json.Append("{\"name\": ").Append(Quote(family.Name)).Append(", \"rows\": [");
                bool firstRow = true;
                for (int row = 0; row < family.Rows; row++)
                {
                    if (!buffers.IsPresent(family, row))
                    {
                        continue;
                    }

                    json.Append(firstRow ? "\n    " : ",\n    ");
                    firstRow = false;
                    WriteRow(json, buffers, family, row, subject?.Invoke(family, row));
                }

                json.Append("]}");
            }

            json.Append("],\n  \"token_mask\": ");
            Bytes(json, buffers.TokenMask);
            json.Append(",\n  \"action_mask\": ");
            Bytes(json, buffers.ActionMask);
            json.Append("}\n");
            return json.ToString();
        }

        public static string Quote(string text)
        {
            if (text == null)
            {
                return "null";
            }

            var quoted = new StringBuilder(text.Length + 2);
            quoted.Append('"');
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': quoted.Append("\\\""); break;
                    case '\\': quoted.Append("\\\\"); break;
                    case '\n': quoted.Append("\\n"); break;
                    case '\r': quoted.Append("\\r"); break;
                    case '\t': quoted.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            quoted.Append(c);
                        }

                        break;
                }
            }

            return quoted.Append('"').ToString();
        }

        /// <summary>An integral value as an integer, any other as the shortest float that reads back the same.</summary>
        public static string Number(double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < 1e15)
            {
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            }

            return ((float)value).ToString("R", CultureInfo.InvariantCulture);
        }

        private static void WriteRow(StringBuilder json, FrameBuffers buffers, SchemaFamily family, int row, string subject)
        {
            json.Append("{\"row\": ").Append(row).Append(", \"subject\": ").Append(Quote(subject)).Append(", \"fields\": {");
            int start = family.RowFeatureOffset(row);
            for (int f = 0; f < family.Fields.Count; f++)
            {
                SchemaField field = family.Fields[f];
                json.Append(f > 0 ? ", " : "").Append(Quote(field.Name)).Append(": {\"raw\": ");
                if (buffers.Raw != null && buffers.Raw.TryGet(family, row, f, out double first, out double second))
                {
                    json.Append('[').Append(Number(first));
                    if (field.Transform == FieldTransform.RelPos)
                    {
                        json.Append(", ").Append(Number(second));
                    }

                    json.Append(']');
                }
                else
                {
                    json.Append("null");
                }

                json.Append(", \"written\": [");
                for (int c = 0; c < field.Width; c++)
                {
                    json.Append(c > 0 ? ", " : "").Append(Number(buffers.Features[start + field.Column + c]));
                }

                json.Append("]}");
            }

            json.Append("}}");
        }

        private static void Bytes(StringBuilder json, byte[] bytes)
        {
            json.Append('[');
            for (int i = 0; i < bytes.Length; i++)
            {
                json.Append(i > 0 ? "," : "").Append(bytes[i]);
            }

            json.Append(']');
        }
    }
}
