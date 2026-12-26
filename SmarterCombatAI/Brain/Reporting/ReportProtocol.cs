namespace SmarterCombatAI.Brain.Reporting
{
    internal static class ReportProtocol
    {
        internal const string Host = "sca.genericproject.xyz";
        internal const string Origin = "https://" + Host;
        internal const string UploadPath = "/v1/reports";
        internal const int MaxTextBytes = 64 * 1024;
        internal const int MaxSaveBytes = 100 * 1024 * 1024;
        internal const int MaxRequestBytes = MaxSaveBytes + MaxTextBytes + 16384;
        internal const int RetentionDays = 7;
    }
}
