using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml;
using RimWorld;
using SmarterCombatAI.Brain.Reporting;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Settings
{
    internal static class SubmitLogs
    {
        private static Task upload;

        internal static void Draw(Rect rect)
        {
            if (upload?.IsCompleted == true)
            {
                if (upload.IsCompletedSuccessfully)
                    Messages.Message("SCAReportSent".Translate(), MessageTypeDefOf.TaskCompletion, false);
                else
                    ShowError(upload.Exception?.InnerException);
                upload = null;
            }

            TooltipHandler.TipRegionByKey(rect, "SCASubmitLogsHint");
            string label = upload == null ? "SCASubmitLogs" : "SCAReportSending";
            if (!Widgets.ButtonText(rect, label.Translate(), active: upload == null))
                return;
            if (Event.current.button == 0)
                Send();
            else if (Event.current.button == 1)
                ChooseSave();
        }

        private static void ChooseSave()
        {
            var options = new List<FloatMenuOption>();
            try
            {
                foreach (var file in GenFilePaths.AllSavedGameFiles)
                {
                    string label = "SCAReportWithSave".Translate(file.Name, file.LastWriteTime.ToString("g"));
                    options.Add(new FloatMenuOption(label, () => Send(file))
                    {
                        tooltip = "SCAReportSaveHint".Translate()
                    });
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                ShowError(error);
                return;
            }

            if (options.Count == 0)
                Messages.Message("SCAReportNoSaves".Translate(), MessageTypeDefOf.RejectInput, false);
            else
                Find.WindowStack.Add(new FloatMenu(options));
        }

        private static void Send(FileInfo file = null)
        {
            if (upload != null)
                return;
            try
            {
                string report = CombatReport.Capture();
                var save = file == null ? null : new ReportSave(file);
                upload = Task.Run(() => ReportClient.Inbox.SubmitAsync(report, save));
            }
            catch (Exception error)
            {
                ShowError(error);
            }
        }

        private static void ShowError(Exception error)
        {
            string key = error switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "SCAReportLimit",
                IOException or UnauthorizedAccessException or XmlException => "SCAReportSaveError",
                _ => "SCAReportFailed"
            };
            Messages.Message(key.Translate(), MessageTypeDefOf.RejectInput, false);
        }
    }
}
