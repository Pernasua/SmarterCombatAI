using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using SmarterCombatAI.Brain.Reporting;
using Support;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration["AllowedHosts"] = ReportProtocol.Host;
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(IPAddress.Loopback, 8755);
    options.AddServerHeader = false;
    options.Limits.MaxConcurrentConnections = 64;
    options.Limits.MaxRequestBodySize = ReportProtocol.MaxRequestBytes;
    options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddSingleton<ReportStore>();
builder.Services.AddHostedService(services => services.GetRequiredService<ReportStore>());
builder.Services.AddRequestTimeouts();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Only the loopback proxy supplies this address. The Steam ID in the report is unverified.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, IPAddress>(context =>
    {
        if (!HttpMethods.IsPost(context.Request.Method))
            return RateLimitPartition.GetNoLimiter(IPAddress.None);
        var address = context.Connection.RemoteIpAddress ?? IPAddress.Loopback;
        return RateLimitPartition.GetSlidingWindowLimiter(address, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = 3, Window = TimeSpan.FromMinutes(10), SegmentsPerWindow = 10
        });
    });
    options.AddConcurrencyLimiter("uploads", limit => limit.PermitLimit = 4);
});

var app = builder.Build();
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1
});
app.UseRouting();
app.UseRequestTimeouts();
app.UseRateLimiter();
app.MapGet("/", () => Results.Text($"""
    Smarter Combat AI bug reports

    Submit Logs + Save sends a copy of your current game with diagnostic details.
    When saving is unavailable, Submit Logs sends diagnostics alone.
    Reports include your Steam ID when available.
    Saves can contain names, custom text and other mods' data.
    Do not send anyone else's private information.

    Pernasua uses these reports to investigate bugs. They stay private on a US
    server for up to {ReportProtocol.RetentionDays} days. Network addresses are used temporarily to limit uploads.
    """));
app.MapPost(ReportProtocol.UploadPath, ReportUpload.Receive)
    .RequireRateLimiting("uploads")
    .WithRequestTimeout(TimeSpan.FromMinutes(3));
app.Run();

public partial class Program { }
