using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SmarterCombatAI.Brain
{
    /// <summary>One named float32 tensor of a weight file, row-major.</summary>
    public sealed class WeightTensor
    {
        public WeightTensor(string name, int[] shape, float[] data)
        {
            Name = name;
            Shape = shape;
            Data = data;
        }

        public string Name { get; }

        public int[] Shape { get; }

        public float[] Data { get; }

        public string ShapeText => FormatShape(Shape);

        public static string FormatShape(int[] shape)
        {
            var parts = new string[shape.Length];
            for (int i = 0; i < shape.Length; i++)
            {
                parts[i] = shape[i].ToString(CultureInfo.InvariantCulture);
            }

            return "[" + string.Join(", ", parts) + "]";
        }
    }

    /// <summary>
    /// The trainer's exported weights, format MLXRLW01 (exported flat weights). Little-endian:
    /// the 8 ASCII bytes <c>MLXRLW01</c>, uint32 version (1), uint32 tensor count, then per tensor a
    /// uint32 name length and the name's bytes, a uint32 rank and that many int32 dimensions, a uint64
    /// float count and the row-major float32 data.
    /// </summary>
    /// <remarks>
    /// Everything under SmarterCombatAI/Brain is game-free: SmarterCombatAI.Tests compiles these files
    /// without any game assembly, so Verse, RimWorld, UnityEngine and Harmony are unavailable here.
    /// </remarks>
    public sealed class WeightFile
    {
        public const string Magic = "MLXRLW01";
        public const uint Version = 1;

        // Bounds far above any actor, so a corrupt length is refused before it is allocated.
        private const int MaxTensors = 100000;
        private const int MaxNameBytes = 4096;
        private const int MaxRank = 8;

        private readonly Dictionary<string, WeightTensor> byName;

        private WeightFile(string file, List<WeightTensor> tensors)
        {
            File = file;
            Tensors = tensors;
            byName = new Dictionary<string, WeightTensor>(tensors.Count, StringComparer.Ordinal);
            foreach (WeightTensor tensor in tensors)
            {
                byName.Add(tensor.Name, tensor);
            }
        }

        /// <summary>The name the file was read under, for error messages.</summary>
        public string File { get; }

        /// <summary>The tensors in file order (the trainer's parameter order).</summary>
        public IReadOnlyList<WeightTensor> Tensors { get; }

        public bool TryGet(string name, out WeightTensor tensor)
        {
            return byName.TryGetValue(name, out tensor);
        }

        public static WeightFile ReadFile(string path)
        {
            byte[] bytes;
            try
            {
                bytes = System.IO.File.ReadAllBytes(path);
            }
            catch (IOException e)
            {
                throw new ModelFormatException(path, "cannot read the weight file: " + e.Message, e);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new ModelFormatException(path, "cannot read the weight file: " + e.Message, e);
            }

            return Read(bytes, path);
        }

        public static WeightFile Read(byte[] bytes, string file)
        {
            var reader = new Reader(bytes, file);
            reader.ExpectMagic();
            uint version = reader.UInt32("the format version");
            if (version != Version)
            {
                throw new ModelFormatException(file, "unsupported MLXRLW01 version " + version + " (this build reads version " + Version + ")");
            }

            uint count = reader.UInt32("the tensor count");
            if (count > MaxTensors)
            {
                throw new ModelFormatException(file, "tensor count " + count + " is implausible (more than " + MaxTensors + ")");
            }

            var tensors = new List<WeightTensor>((int)count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string what = "tensor " + i;
                uint nameLength = reader.UInt32(what + "'s name length");
                if (nameLength == 0 || nameLength > MaxNameBytes)
                {
                    throw new ModelFormatException(file, what + " has a name length of " + nameLength + " bytes");
                }

                string name = reader.Utf8(checked((int)nameLength), what + "'s name");
                what = "tensor " + i + " \"" + name + "\"";
                if (!seen.Add(name))
                {
                    throw new ModelFormatException(file, what + " appears twice");
                }

                uint rank = reader.UInt32(what + "'s rank");
                if (rank > MaxRank)
                {
                    throw new ModelFormatException(file, what + " has rank " + rank + " (at most " + MaxRank + ")");
                }

                var shape = new int[rank];
                long elements = 1;
                for (int d = 0; d < rank; d++)
                {
                    shape[d] = reader.Int32(what + "'s shape");
                    if (shape[d] < 0)
                    {
                        throw new ModelFormatException(file, what + " has a negative dimension in " + WeightTensor.FormatShape(shape));
                    }

                    elements *= shape[d];
                    if (elements > int.MaxValue)
                    {
                        throw new ModelFormatException(file, what + " is too large");
                    }
                }

                ulong floatCount = reader.UInt64(what + "'s float count");
                if (floatCount != (ulong)elements)
                {
                    throw new ModelFormatException(file, what + " declares " + floatCount + " floats but its shape "
                        + WeightTensor.FormatShape(shape) + " holds " + elements);
                }

                float[] data = reader.Floats((int)elements, what + "'s data");
                tensors.Add(new WeightTensor(name, shape, data));
            }

            if (reader.Remaining != 0)
            {
                throw new ModelFormatException(file, reader.Remaining + " bytes follow the last of the " + count + " tensors");
            }

            return new WeightFile(file, tensors);
        }

        private sealed class Reader
        {
            private readonly byte[] bytes;
            private readonly string file;
            private int position;

            public Reader(byte[] bytes, string file)
            {
                this.bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
                this.file = file;
            }

            public int Remaining => bytes.Length - position;

            public void ExpectMagic()
            {
                Need(Magic.Length, "the MLXRLW01 magic");
                for (int i = 0; i < Magic.Length; i++)
                {
                    if (bytes[i] != (byte)Magic[i])
                    {
                        throw new ModelFormatException(file, "not an MLXRLW01 weight file (it starts with "
                            + Printable(bytes, 0, Magic.Length) + ")");
                    }
                }

                position = Magic.Length;
            }

            public uint UInt32(string what)
            {
                Need(4, what);
                uint value = bytes[position] | (uint)bytes[position + 1] << 8 | (uint)bytes[position + 2] << 16 | (uint)bytes[position + 3] << 24;
                position += 4;
                return value;
            }

            public int Int32(string what)
            {
                return unchecked((int)UInt32(what));
            }

            public ulong UInt64(string what)
            {
                Need(8, what);
                ulong low = UInt32(what);
                ulong high = UInt32(what);
                return low | high << 32;
            }

            public string Utf8(int length, string what)
            {
                Need(length, what);
                string value = Encoding.UTF8.GetString(bytes, position, length);
                position += length;
                return value;
            }

            public float[] Floats(int count, string what)
            {
                long length = (long)count * sizeof(float);
                Need(length, what);
                // A raw copy: the file is little-endian, as is every host RimWorld runs on.
                var data = new float[count];
                Buffer.BlockCopy(bytes, position, data, 0, (int)length);
                position += (int)length;
                return data;
            }

            private void Need(long length, string what)
            {
                if (bytes.Length - position < length)
                {
                    throw new ModelFormatException(file, "truncated: " + what + " needs " + length + " bytes at offset "
                        + position + ", but the file ends at " + bytes.Length);
                }
            }

            private static string Printable(byte[] data, int start, int length)
            {
                var builder = new StringBuilder();
                for (int i = start; i < start + length && i < data.Length; i++)
                {
                    byte b = data[i];
                    builder.Append(b >= 0x20 && b < 0x7f ? ((char)b).ToString() : "\\x" + b.ToString("x2", CultureInfo.InvariantCulture));
                }

                return "\"" + builder + "\"";
            }
        }
    }
}
