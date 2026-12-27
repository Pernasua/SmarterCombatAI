using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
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

            bool includeSave = CanSave();
            TooltipHandler.TipRegionByKey(rect, includeSave ? "SCAReportSaveHint" : "SCASubmitLogsHint");
            string label = includeSave ? "SCAReportWithSave" : "SCASubmitLogs";
            if (upload != null)
                label = "SCAReportSending";
            bool ready = upload == null && !LongEventHandler.AnyEventNowOrWaiting;
            if (!Widgets.ButtonText(rect, label.Translate(), active: ready) || Event.current.button != 0)
                return;

            if (includeSave)
            {
                var game = Current.Game;
                LongEventHandler.QueueLongEvent(() => Send(game), "SavingLongEvent", doAsynchronously: false, ShowError);
            }
            else
                Send(null);
        }

        private static bool CanSave() => Current.ProgramState == ProgramState.Playing && Current.Game != null
            && Scribe.mode == LoadSaveMode.Inactive && !GameDataSaveLoader.SavingIsTemporarilyDisabled;

        private static void Send(Game game)
        {
            if (game != null && (game != Current.Game || !CanSave()))
            {
                Messages.Message("SCAReportSaveError".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            try
            {
                upload = ReportClient.Inbox.SubmitAsync(CombatReport.Capture(), game == null ? null : WriteSave);
            }
            catch (Exception error)
            {
                ShowError(error);
            }

            // GameDataSaveLoader.SaveGame would mark the player's progress as saved.
            void WriteSave(string path)
            {
                SafeSaver.Save(path, GameDataSaveLoader.SavedGameParentNodeName, () =>
                {
                    ScribeMetaHeaderUtility.WriteMetaHeader();
                    Scribe_Deep.Look(ref game, GameDataSaveLoader.GameNodeName);
                });
            }
        }

        private static void ShowError(Exception error)
        {
            string key = error switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "SCAReportLimit",
                IOException or UnauthorizedAccessException => "SCAReportSaveError",
                _ => "SCAReportFailed"
            };
            Messages.Message(key.Translate(), MessageTypeDefOf.RejectInput, false);
        }
    }
}
