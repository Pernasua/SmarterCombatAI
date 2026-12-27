using SmarterCombatAI.Brain.Reporting;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Reporting
{
    public class ReportLogTests
    {
        [Fact]
        public void PreservesExceptionAndCallSitesWithoutMessagesNamesPathsOrArguments()
        {
            string message = "[SmarterCombatAI] Failed to decide for Sarah: System.InvalidOperationException: "
                + "C:\\Users\\Sarah\\Private.rws email@example.test 76561198000000001\n"
                + "   at SmarterCombatAI.Control.DecisionScheduler.Run(Int32 tick) in /Users/sarah/Code.cs:line 28";
            string stack = "Verse.Log:Error (string)\n"
                + "Patches.Pirates:Postfix (string privateData)\n"
                + "Discord name (unrelated)";

            string result = ReportLog.Summarize(message, stack);

            Assert.Contains("System.InvalidOperationException", result);
            Assert.Contains("SmarterCombatAI.Control.DecisionScheduler.Run", result);
            Assert.Contains("Patches.Pirates:Postfix", result);
            foreach (string sensitive in new[] { "Sarah", "Users", "Private", "email", "76561198", "tick", "privateData", "Discord" })
                Assert.DoesNotContain(sensitive, result);
        }

        [Fact]
        public void DoesNotCopyArbitraryMessagesEvenWhenTheTextLooksLikeAnIdentifier()
        {
            Assert.Null(ReportLog.Summarize("Connected to 192.0.2.1 as sensitive@example.com", "No stack trace."));
            Assert.Null(ReportLog.Summarize("My unrelated warning", "at SomeMod.Logger.Write(String text)"));
            Assert.DoesNotContain("sensitive", ReportLog.Summarize("[SmarterCombatAI] sensitive", ""));
            Assert.Equal("NullReferenceException", ReportLog.Summarize("NullReferenceException: private", null));
        }

        [Theory]
        [InlineData("vanillaexpanded.factionspiraTES", true)]
        [InlineData("1.7.5041", true)]
        [InlineData("/home/user/Saves", false)]
        [InlineData("mod.76561198000000001", false)]
        [InlineData("name@host.tld", false)]
        [InlineData("a\nb", false)]
        public void TechnicalIdentifiersExcludePathsAndAccountDetails(string value, bool keep)
        {
            Assert.Equal(keep, ReportLog.Identifier(value) == value);
        }
    }
}
