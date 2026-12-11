using System;
using System.IO;
using System.Text.Json;

namespace SmarterCombatAI.Brain.Replay
{
    /// <summary>Writes a header immediately and publishes the archive atomically after its outcome is known.</summary>
    internal sealed class ReplayArchive : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        private readonly string path;
        private readonly string partialPath;
        private readonly string observationsPath;
        private FileStream stream;
        private FileStream observations;
        private bool hasCommands;
        private bool hasObservations;

        public ReplayArchive(string directory, string caseId, object header)
        {
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, caseId + ".json");
            partialPath = Path.Combine(directory, caseId + ".partial");
            observationsPath = Path.Combine(directory, caseId + ".observations.partial");
            stream = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            try
            {
                stream.Write("{\"header\":"u8);
                JsonSerializer.Serialize(stream, header, Json);
                stream.Flush();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Begin(object initial)
        {
            stream.Write(",\"initial\":"u8);
            JsonSerializer.Serialize(stream, initial, Json);
            stream.Write(",\"commands\":["u8);
            observations = new FileStream(observationsPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        }

        public void Append(object[] commands, object[] snapshots)
        {
            foreach (object command in commands)
            {
                if (hasCommands) stream.WriteByte((byte)',');
                JsonSerializer.Serialize(stream, command, Json);
                hasCommands = true;
            }

            foreach (object snapshot in snapshots)
            {
                if (hasObservations) observations.WriteByte((byte)',');
                JsonSerializer.Serialize(observations, snapshot, Json);
                hasObservations = true;
            }
        }

        public string Complete(object outcome)
        {
            stream.Write("],\"observations\":["u8);
            observations.Position = 0;
            observations.CopyTo(stream);
            stream.Write("],\"outcome\":"u8);
            JsonSerializer.Serialize(stream, outcome, Json);
            stream.Write("}\n"u8);
            stream.Dispose();
            stream = null;
            observations.Dispose();
            observations = null;
            File.Delete(observationsPath);
            File.Move(partialPath, path);
            return path;
        }

        public void Dispose()
        {
            stream?.Dispose();
            stream = null;
            observations?.Dispose();
            observations = null;
            File.Delete(partialPath);
            File.Delete(observationsPath);
        }
    }
}
