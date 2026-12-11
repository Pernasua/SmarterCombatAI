using System.Collections.Generic;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class ObservationDumpTests
    {
        [Fact]
        public void DumpsRawValuesBesideWrittenColumnsAndTheMasks()
        {
            ObservationSchema schema = TestData.Schema("schema_v4.json");
            var buffers = new FrameBuffers(schema) { Raw = new RawValues(schema) };
            FamilyBinding enemyFields = new SchemaBinding(schema).Claim("enemy");
            FieldSlot pos = enemyFields.RelPos("pos");
            FieldSlot hit = enemyFields.Linear("my_hit_chance");
            var enemies = new FamilySlots<string>(buffers, "enemy");
            RowWriter w = enemies.Writer(enemies.Add("Raider 12"));
            w.RelPos(pos, 3, -4);
            w.Linear(hit, 0.25f);
            buffers.ActionMask[0] = 1;

            string text = ObservationDump.Write(buffers, new[] { new KeyValuePair<string, string>("tick", "600") },
                (family, row) => family.Name + " " + row);
            JsonValue root = JsonValue.Parse(text, "dump");

            Assert.Equal("sca-observation-dump-1", root.Member("format").AsString());
            Assert.Equal("rwsim-obs-schema-4", root.Member("schema").AsString());
            Assert.Equal("600", root.Member("header").Member("tick").AsString());
            JsonValue enemy = null;
            foreach (JsonValue family in root.Member("families").Items)
            {
                if (family.Member("name").AsString() == "enemy")
                {
                    enemy = family;
                }
            }

            JsonValue row0 = enemy.Member("rows").Items[0];
            Assert.Equal("enemy 0", row0.Member("subject").AsString());
            JsonValue posField = row0.Member("fields").Member("pos");
            Assert.Equal(3, posField.Member("raw").Items[0].AsInt());
            Assert.Equal(-4, posField.Member("raw").Items[1].AsInt());
            Assert.Equal(5, posField.Member("written").Items.Count);
            Assert.Equal(0.6f, posField.Member("written").Items[3].AsFloat());
            Assert.Equal(0.25f, row0.Member("fields").Member("my_hit_chance").Member("written").Items[0].AsFloat());
            Assert.True(row0.Member("fields").Member("armor_sharp").Member("raw").IsNull);
            Assert.Single(enemy.Member("rows").Items);
            Assert.Equal(schema.TokenMaskSize, root.Member("token_mask").Items.Count);
            Assert.Equal(1, root.Member("action_mask").Items[0].AsInt());
        }
    }
}
