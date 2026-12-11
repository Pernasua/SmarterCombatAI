using System;
using System.Text;
using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public class WeightFileTests
    {
        private static byte[] TwoTensors()
        {
            return new WeightFileBuilder()
                .Add("a.w", new[] { 2, 3 }, new[] { 1f, 2f, 3f, 4f, 5f, 6f })
                .Add("a.b", new[] { 2 }, new[] { -0.5f, 0.25f })
                .ToArray();
        }

        private static string ErrorOf(byte[] bytes)
        {
            return Assert.Throws<ModelFormatException>(() => WeightFile.Read(bytes, "actor_csharp.bin")).Message;
        }

        [Fact]
        public void ReadsTensorsInFileOrder()
        {
            WeightFile file = WeightFile.Read(TwoTensors(), "actor_csharp.bin");

            Assert.Equal(new[] { "a.w", "a.b" }, new[] { file.Tensors[0].Name, file.Tensors[1].Name });
            Assert.Equal(new[] { 2, 3 }, file.Tensors[0].Shape);
            Assert.Equal(new[] { 1f, 2f, 3f, 4f, 5f, 6f }, file.Tensors[0].Data);
            Assert.True(file.TryGet("a.b", out WeightTensor bias));
            Assert.Equal(new[] { -0.5f, 0.25f }, bias.Data);
            Assert.False(file.TryGet("a.c", out _));
        }

        [Fact]
        public void RefusesAnotherMagic()
        {
            byte[] bytes = TwoTensors();
            Encoding.ASCII.GetBytes("PK\u0003\u0004").CopyTo(bytes, 0);

            Assert.Equal("actor_csharp.bin: not an MLXRLW01 weight file (it starts with \"PK\\x03\\x04LW01\")", ErrorOf(bytes));
        }

        [Fact]
        public void RefusesAnotherVersion()
        {
            Assert.Equal("actor_csharp.bin: unsupported MLXRLW01 version 2 (this build reads version 1)",
                ErrorOf(new WeightFileBuilder(version: 2).ToArray()));
        }

        [Fact]
        public void RefusesAFileShorterThanItsHeader()
        {
            Assert.Equal("actor_csharp.bin: truncated: the MLXRLW01 magic needs 8 bytes at offset 0, but the file ends at 5",
                ErrorOf(Encoding.ASCII.GetBytes("MLXRL")));
            Assert.Equal("actor_csharp.bin: truncated: the tensor count needs 4 bytes at offset 12, but the file ends at 12",
                ErrorOf(Encoding.ASCII.GetBytes("MLXRLW01\u0001\0\0\0")));
        }

        [Fact]
        public void RefusesTruncatedData()
        {
            string message = ErrorOf(new WeightFileBuilder()
                .Add("a.w", new[] { 2, 3 }, new[] { 1f, 2f, 3f, 4f, 5f, 6f })
                .ToArray(dropTrailingBytes: 4));

            Assert.Equal("actor_csharp.bin: truncated: tensor 0 \"a.w\"'s data needs 24 bytes at offset 43, but the file ends at 63",
                message);
        }

        [Fact]
        public void RefusesAMissingTensorBody()
        {
            byte[] bytes = new WeightFileBuilder().Add("a.w", new[] { 1 }, new[] { 1f }).ToArray();
            BitConverter.GetBytes(2u).CopyTo(bytes, 12);

            Assert.StartsWith("actor_csharp.bin: truncated: tensor 1's name length needs 4 bytes", ErrorOf(bytes));
        }

        [Fact]
        public void RefusesAFloatCountTheShapeDoesNotHold()
        {
            string message = ErrorOf(new WeightFileBuilder()
                .Add("a.w", new[] { 2, 3 }, new[] { 1f, 2f, 3f, 4f, 5f }, declaredFloats: 5)
                .ToArray());

            Assert.Equal("actor_csharp.bin: tensor 0 \"a.w\" declares 5 floats but its shape [2, 3] holds 6", message);
        }

        [Fact]
        public void RefusesBytesAfterTheLastTensor()
        {
            byte[] bytes = TwoTensors();
            Array.Resize(ref bytes, bytes.Length + 3);

            Assert.Equal("actor_csharp.bin: 3 bytes follow the last of the 2 tensors", ErrorOf(bytes));
        }

        [Fact]
        public void RefusesATensorNamedTwice()
        {
            string message = ErrorOf(new WeightFileBuilder()
                .Add("a.w", new[] { 1 }, new[] { 1f })
                .Add("a.w", new[] { 1 }, new[] { 2f })
                .ToArray());

            Assert.Equal("actor_csharp.bin: tensor 1 \"a.w\" appears twice", message);
        }

        [Fact]
        public void RefusesANegativeDimension()
        {
            string message = ErrorOf(new WeightFileBuilder().Add("a.w", new[] { -1 }, new float[0], declaredFloats: 0).ToArray());

            Assert.Equal("actor_csharp.bin: tensor 0 \"a.w\" has a negative dimension in [-1]", message);
        }
    }
}
