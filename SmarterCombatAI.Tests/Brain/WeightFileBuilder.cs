using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SmarterCombatAI.Brain;

namespace SmarterCombatAI.Tests.Brain
{
    /// <summary>Writes MLXRLW01 files matching the binary weight format, for tests.</summary>
    internal sealed class WeightFileBuilder
    {
        private readonly MemoryStream stream = new MemoryStream();
        private readonly BinaryWriter writer;
        private int count;

        public WeightFileBuilder(string magic = WeightFile.Magic, uint version = WeightFile.Version)
        {
            writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes(magic));
            writer.Write(version);
            writer.Write(0u);
        }

        public WeightFileBuilder Add(string name, int[] shape, float[] data, ulong? declaredFloats = null)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            writer.Write((uint)nameBytes.Length);
            writer.Write(nameBytes);
            writer.Write((uint)shape.Length);
            foreach (int dim in shape)
            {
                writer.Write(dim);
            }

            writer.Write(declaredFloats ?? (ulong)data.Length);
            foreach (float value in data)
            {
                writer.Write(value);
            }

            count++;
            return this;
        }

        /// <summary>Every tensor the actor needs for a schema and config, filled with a deterministic pattern.</summary>
        public WeightFileBuilder AddActor(NetworkConfig config, ObservationSchema schema, Func<string, bool> skip = null,
            Func<string, int[], int[]> reshape = null)
        {
            int seed = 1;
            foreach (KeyValuePair<string, int[]> tensor in ActorParameters.ExpectedTensors(config, schema))
            {
                if (skip != null && skip(tensor.Key))
                {
                    continue;
                }

                int[] shape = reshape != null ? reshape(tensor.Key, tensor.Value) : tensor.Value;
                int size = 1;
                foreach (int dim in shape)
                {
                    size *= dim;
                }

                var data = new float[size];
                for (int i = 0; i < size; i++)
                {
                    data[i] = ((seed * 7919 + i * 104729) % 2001 - 1000) / 10000f;
                }

                seed++;
                Add(tensor.Key, shape, data);
            }

            return this;
        }

        public byte[] ToArray(int dropTrailingBytes = 0)
        {
            writer.Flush();
            byte[] bytes = stream.ToArray();
            BitConverter.GetBytes((uint)count).CopyTo(bytes, 12);
            if (dropTrailingBytes > 0)
            {
                Array.Resize(ref bytes, bytes.Length - dropTrailingBytes);
            }

            return bytes;
        }
    }
}
