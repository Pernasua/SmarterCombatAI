using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using SmarterCombatAI.Brain;

namespace SmarterCombatAI.Tests.Brain
{
    /// <summary>Resolves bundled Models/ folders and optional external parity fixtures.</summary>
    internal static class ModelStore
    {
        public static string Root
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable("SCA_MODEL_STORE");
                if (!string.IsNullOrEmpty(configured))
                {
                    return configured;
                }

                string bundled = FindBundledModelsRoot();
                if (bundled != null)
                {
                    return bundled;
                }

                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sca-models");
            }
        }

        public static string ModelFolder(string name)
        {
            return Require(Path.Combine(Root, name), true);
        }

        public static bool TryGetFixture(string name, out string path)
        {
            path = Path.Combine(Root, "parity", name + ".fixture.gz");
            return File.Exists(path);
        }

        public static string Fixture(string name)
        {
            return Require(Path.Combine(Root, "parity", name + ".fixture.gz"), false);
        }

        private static string FindBundledModelsRoot()
        {
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "Models");
                if (Directory.Exists(Path.Combine(candidate, "brain_vanilla_v4")))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }

            return null;
        }

        private static string Require(string path, bool folder)
        {
            if (folder ? !Directory.Exists(path) : !File.Exists(path))
            {
                throw new InvalidOperationException("missing " + path + "; set SCA_MODEL_STORE or keep Models/ intact");
            }

            return path;
        }
    }

    /// <summary>One decision sca_parity recorded: the observation and the trainer's outputs for it.</summary>
    internal sealed class FixtureDecision
    {
        public int Scenario;
        public int Seed;
        public int Tick;
        public int Pawn;
        public float[] Features;
        public byte[] TokenMask;
        public byte[] ActionMask;
        public float[] Kind;
        public float[] Move;
        public float[] Attack;
        public float[] Ability;
        public float[] Target1;
        public int Target2Ability;
        public int Target2Target;
        public float[] Target2;
        public int RandomAbility;
        public int RandomTarget;
        public float[] Target2Random;
        public int[] Greedy;
        public int[] Bf16Gpu;
        public int[] Bf16Cpu;
    }

    /// <summary>sca_parity's fixture file, SCAPAR01, gzipped.</summary>
    internal sealed class ParityFixture
    {
        public string Metadata;
        public List<string> Scenarios = new List<string>();
        public List<FixtureDecision> Decisions = new List<FixtureDecision>();

        public static ParityFixture Read(string path)
        {
            using (var file = File.OpenRead(path))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new BinaryReader(gzip))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "SCAPAR01" || reader.ReadUInt32() != 1)
                {
                    throw new InvalidDataException(path + " is not an SCAPAR01 version 1 fixture");
                }

                var fixture = new ParityFixture { Metadata = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32())) };
                int features = reader.ReadInt32(), tokens = reader.ReadInt32(), actions = reader.ReadInt32();
                int kinds = reader.ReadInt32(), moves = reader.ReadInt32(), attacks = reader.ReadInt32();
                int abilities = reader.ReadInt32(), target1 = reader.ReadInt32(), target2 = reader.ReadInt32();
                int scenarios = reader.ReadInt32();
                for (int i = 0; i < scenarios; i++)
                {
                    fixture.Scenarios.Add(Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32())));
                }

                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var d = new FixtureDecision
                    {
                        Scenario = reader.ReadInt32(),
                        Seed = reader.ReadInt32(),
                        Tick = reader.ReadInt32(),
                        Pawn = reader.ReadInt32(),
                        Features = Floats(reader, features),
                        TokenMask = reader.ReadBytes(tokens),
                        ActionMask = reader.ReadBytes(actions),
                        Kind = Floats(reader, kinds),
                        Move = Floats(reader, moves),
                        Attack = Floats(reader, attacks),
                        Ability = Floats(reader, abilities),
                        Target1 = Floats(reader, abilities * target1),
                        Target2Ability = reader.ReadInt32(),
                        Target2Target = reader.ReadInt32(),
                        Target2 = Floats(reader, target2),
                        RandomAbility = reader.ReadInt32(),
                        RandomTarget = reader.ReadInt32(),
                        Target2Random = Floats(reader, target2),
                        Greedy = Ints(reader, 4),
                        Bf16Gpu = Ints(reader, 4),
                        Bf16Cpu = Ints(reader, 4),
                    };
                    fixture.Decisions.Add(d);
                }

                if (gzip.ReadByte() != -1)
                {
                    throw new InvalidDataException(path + " has bytes after its " + count + " decisions");
                }

                return fixture;
            }
        }

        private static float[] Floats(BinaryReader reader, int count)
        {
            byte[] bytes = reader.ReadBytes(count * 4);
            if (bytes.Length != count * 4)
            {
                throw new EndOfStreamException("the fixture is truncated");
            }

            var values = new float[count];
            Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
            return values;
        }

        private static int[] Ints(BinaryReader reader, int count)
        {
            var values = new int[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = reader.ReadInt32();
            }

            return values;
        }
    }
}
