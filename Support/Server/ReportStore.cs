using SmarterCombatAI.Brain.Reporting;

namespace Support;

public sealed class ReportStore(IConfiguration config) : BackgroundService
{
    private const long MaxBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxReports = 256;
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(10);
    private readonly Lock gate = new();
    private readonly DirectoryInfo inbox = Directory.CreateDirectory(config["STATE_DIRECTORY"]
        ?? throw new InvalidOperationException("A private STATE_DIRECTORY is required."));

    public DirectoryInfo Begin() => inbox.CreateSubdirectory(".pending-" + Guid.NewGuid().ToString("N"));

    public bool Publish(DirectoryInfo pending)
    {
        // Check capacity and publish as one operation, even when two uploads finish together.
        lock (gate)
        {
            var reports = Reports().ToArray();
            long used = reports.Sum(dir => dir.GetFiles().Sum(file => file.Length));
            if (reports.Length >= MaxReports || used + pending.GetFiles().Sum(f => f.Length) > MaxBytes)
                return false;

            Directory.Move(pending.FullName, Path.Combine(inbox.FullName, Guid.NewGuid().ToString("N")));
            return true;
        }
    }

    private IEnumerable<DirectoryInfo> Reports() =>
        inbox.EnumerateDirectories().Where(d => Guid.TryParseExact(d.Name, "N", out _));

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var pending in inbox.EnumerateDirectories(".pending-*"))
            pending.Delete(true);
        PurgeExpired();
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SweepInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            PurgeExpired();
    }

    private void PurgeExpired()
    {
        lock (gate)
        {
            DateTime cutoff = DateTime.UtcNow.AddDays(-ReportProtocol.RetentionDays) + SweepInterval;
            foreach (var report in Reports().Where(dir => dir.LastWriteTimeUtc <= cutoff))
                report.Delete(true);
        }
    }
}
