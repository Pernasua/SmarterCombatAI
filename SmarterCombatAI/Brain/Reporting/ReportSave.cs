using System;
using System.IO;
using System.Xml;

namespace SmarterCombatAI.Brain.Reporting
{
    internal sealed class ReportSave
    {
        private readonly FileInfo file;
        private readonly DateTime modified;
        private readonly long size;

        internal ReportSave(FileInfo selection)
        {
            file = selection;
            CheckFile();
            modified = file.LastWriteTimeUtc;
            size = file.Length;
        }

        private void CheckFile()
        {
            file.Refresh();
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || !file.Extension.Equals(".rws", StringComparison.OrdinalIgnoreCase)
                || file.Length <= 0 || file.Length > ReportProtocol.MaxSaveBytes)
                throw new IOException("Select a regular RimWorld save within the size limit.");
        }

        internal FileStream Open()
        {
            CheckFile();
            if (file.LastWriteTimeUtc != modified || file.Length != size)
                throw new IOException("The selected save changed.");

            var stream = file.OpenRead();
            try
            {
                using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                if (xml.MoveToContent() != XmlNodeType.Element || xml.Name != "savegame")
                    throw new IOException("The selected file is not a RimWorld save.");
                stream.Position = 0;
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }
}
