using System;
using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class JsonValueTests
    {
        [Fact]
        public void ReadsNestedValuesAndTheirDocumentPaths()
        {
            JsonValue root = JsonValue.Parse("\uFEFF{\"items\":[{\"name\":\"A\\n\\u03a9\",\"enabled\":true,\"missing\":null}]}", "model.json");
            JsonValue item = Assert.Single(root.Member("items").Items);

            Assert.Equal("A\nΩ", item.Member("name").AsString());
            Assert.True(item.Member("enabled").AsBool());
            Assert.True(item.OptionalMember("missing").IsNull);
            Assert.Null(item.OptionalMember("absent"));
            Assert.Equal("$.items[0].name", item.Member("name").Path);
            Assert.Equal(3, item.Members.Count);
            Assert.Equal("model.json: $.items[0]: missing member \"absent\"",
                Assert.Throws<ModelFormatException>(() => item.Member("absent")).Message);
        }

        [Theory]
        [InlineData("{\"x\":1,\"x\":2}")]
        [InlineData("{\"nested\":{\"x\":1,\"\\u0078\":2}}")]
        [InlineData("{\"x\":1,}")]
        [InlineData("[1,]")]
        [InlineData("/* comment */ {}")]
        [InlineData("{} false")]
        [InlineData("01")]
        [InlineData("1e")]
        [InlineData("{\"x\":\"raw\nnewline\"}")]
        public void RefusesMalformedDocuments(string text)
        {
            ModelFormatException error = Assert.Throws<ModelFormatException>(
                () => JsonValue.Parse(text, "model.json"));

            Assert.Equal("model.json", error.File);
            Assert.StartsWith("model.json: invalid JSON", error.Message);
        }

        [Fact]
        public void DecodesSurrogatePairsAndReportsThePathOfAnUnpairedSurrogate()
        {
            JsonValue names = JsonValue.Parse("""["\uD83D\uDE80", "\uD83D"]""", "model.json");
            var items = names.Items;

            Assert.Equal("\U0001F680", items[0].AsString());
            var error = Assert.Throws<ModelFormatException>(() => items[1].AsString());
            Assert.StartsWith("model.json: $[1]:", error.Message);
        }

        [Fact]
        public void LimitsDocumentNesting()
        {
            string text = new string('[', 70) + "0" + new string(']', 70);
            Assert.Throws<ModelFormatException>(() => JsonValue.Parse(text, "model.json"));
        }

        [Theory]
        [InlineData("1.0")]
        [InlineData("1e2")]
        [InlineData("2147483648")]
        [InlineData("9223372036854775808")]
        public void RefusesNonIntegralOrOutOfRangeIntegerFields(string number)
        {
            JsonValue field = JsonValue.Parse("{\"size\":" + number + "}", "model.json").Member("size");
            ModelFormatException error = Assert.Throws<ModelFormatException>(() => field.AsInt());
            Assert.StartsWith("model.json: $.size:", error.Message);
        }

        [Fact]
        public void ReadsNumericValuesWithoutLosingIntegerPrecision()
        {
            var values = JsonValue.Parse("[-2147483648,2147483647,9223372036854775807,1.25e-2,false]", "model.json").Items;

            Assert.Equal(int.MinValue, values[0].AsInt());
            Assert.Equal(int.MaxValue, values[1].AsInt());
            Assert.Equal(long.MaxValue, values[2].AsLong());
            Assert.Equal(0.0125, values[3].AsDouble());
            Assert.False(values[4].AsBool());
            Assert.Throws<ModelFormatException>(() => values[4].AsInt());
        }
    }
}
