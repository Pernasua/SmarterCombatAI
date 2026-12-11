using System;
using System.IO;
using System.Text.Json;
using SmarterCombatAI.Brain.Replay;
using Xunit;

namespace SmarterCombatAI.Tests.Replay
{
    public sealed class ReplayArchiveTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "sca-replay-" + Guid.NewGuid());

        [Fact]
        public void WritesTheHeaderBeforeCaptureAndPublishesOnlyTheCompleteFight()
        {
            using var archive = new ReplayArchive(directory, "test", new { Case = "test", Ruleset = "vanilla" });
            Assert.Empty(Directory.GetFiles(directory, "*.json"));
            string partial = Assert.Single(Directory.GetFiles(directory, "*.partial"));
            using (var reader = new StreamReader(new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            {
                Assert.StartsWith("{\"header\":{\"case\":\"test\",\"ruleset\":\"vanilla\"}", reader.ReadToEnd());
            }

            archive.Begin(new { Tick = 600 });
            archive.Append(new object[] { new { Tick = 601, PawnId = 12, Kind = "Move" } }, Array.Empty<object>());
            archive.Append(new object[] { new { Tick = 604, PawnId = 12, Kind = "Attack" } },
                new object[] { new { Tick = 630, Pawns = new[] { new { Id = 12, X = 6, Z = 3 } } } });
            Assert.Empty(Directory.GetFiles(directory, "*.json"));
            string path = archive.Complete(new { Tick = 630, Reason = "combat_ended", WinnerSide = (int?)0 });

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement fight = document.RootElement;
            Assert.Equal(600, fight.GetProperty("initial").GetProperty("tick").GetInt32());
            Assert.Equal(601, fight.GetProperty("commands")[0].GetProperty("tick").GetInt32());
            Assert.Equal(604, fight.GetProperty("commands")[1].GetProperty("tick").GetInt32());
            Assert.Equal(12, fight.GetProperty("observations")[0].GetProperty("pawns")[0].GetProperty("id").GetInt32());
            Assert.Equal(0, fight.GetProperty("outcome").GetProperty("winnerSide").GetInt32());
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory)));
        }

        [Fact]
        public void DiscardingAFailedCaptureLeavesNoReadableArchive()
        {
            using (new ReplayArchive(directory, "test", new { Case = "test" }))
            {
            }

            Assert.Empty(Directory.GetFiles(directory));
        }

        public void Dispose() => Directory.Delete(directory, true);
    }
}
