using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using SmarterCombatAI.Brain.Reporting;
using Xunit;

namespace Support.Tests;

public sealed class ReportTests : IDisposable
{
    private const string Report = "RimWorld 1.7\nSmarter Combat AI test\nSteam ID (reported) 76561198000000001\n";
    private const string Save = "<savegame><meta><gameVersion>1.7</gameVersion></meta><game><tickManager/></game></savegame>";
    private readonly DirectoryInfo inbox = Directory.CreateTempSubdirectory();
    private readonly WebApplicationFactory<Program> server;
    private readonly HttpClient http;

    public ReportTests()
    {
        server = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("STATE_DIRECTORY", inbox.FullName));
        http = server.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(ReportProtocol.Origin),
            AllowAutoRedirect = false
        });
    }

    public void Dispose()
    {
        http.Dispose();
        server.Dispose();
        inbox.Delete(true);
    }

    [Fact]
    public async Task WithNoGameLoadedOnlyTheLogIsSent()
    {
        await new ReportClient(http).SubmitAsync(Report);
        var folder = Assert.Single(inbox.GetDirectories());
        var log = Assert.Single(folder.GetFiles());
        Assert.Equal("report.txt", log.Name);
        Assert.Equal(Report, File.ReadAllText(log.FullName));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/{folder.Name}/report.txt")).StatusCode);
    }

    [Fact]
    public async Task OneSubmissionSendsTheCurrentGameWithItsLogAndRemovesTheTemporarySave()
    {
        string snapshot = null;
        await new ReportClient(http).SubmitAsync(Report, path =>
        {
            snapshot = path;
            File.WriteAllText(path, Save);
        });
        Assert.NotNull(snapshot);
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshot)));
        var folder = Assert.Single(inbox.GetDirectories());
        Assert.Equal(2, folder.GetFiles().Length);
        Assert.Equal(Save, File.ReadAllText(Path.Combine(folder.FullName, "save.rws")));
        Assert.Equal(Report, File.ReadAllText(Path.Combine(folder.FullName, "report.txt")));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/{folder.Name}/save.rws")).StatusCode);
    }

    [Fact]
    public async Task AFailedSnapshotLeavesNoCopyAndSendsNoPartialReport()
    {
        string snapshot = null;
        await Assert.ThrowsAsync<IOException>(() => new ReportClient(http).SubmitAsync(Report, path =>
        {
            snapshot = path;
            File.WriteAllText(path, "<savegame>");
            throw new IOException("Saving interrupted");
        }));
        Assert.NotNull(snapshot);
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshot)));
        Assert.Empty(inbox.GetFileSystemInfos());
    }

    [Fact]
    public async Task AnOversizedGameIsRemovedBeforeUploading()
    {
        string snapshot = null;
        await Assert.ThrowsAsync<IOException>(() => new ReportClient(http).SubmitAsync(Report, path =>
        {
            snapshot = path;
            using var save = File.Create(path);
            save.SetLength(ReportProtocol.MaxSaveBytes + 1L);
        }));
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshot)));
        Assert.Empty(inbox.GetFileSystemInfos());
    }

    [Fact]
    public async Task ARejectedUploadStillRemovesTheSnapshot()
    {
        string snapshot = null;
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new ReportClient(http).SubmitAsync(Report, path =>
        {
            snapshot = path;
            File.WriteAllText(path, "<savegame/>");
        }));
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshot)));
        Assert.Empty(inbox.GetFileSystemInfos());
    }

    [Fact]
    public async Task TheRateLimitDoesNotTrustTheReportedSteamID()
    {
        for (int i = 0; i < 4; i++)
        {
            using var request = Payload(Report.Replace("00001", $"0000{i}"));
            using var response = await http.SendAsync(request);
            Assert.Equal(i < 3 ? HttpStatusCode.Created : HttpStatusCode.TooManyRequests, response.StatusCode);
        }
        Assert.Equal(3, inbox.GetDirectories().Length);
    }

    [Theory]
    [InlineData("not a report", null)]
    [InlineData(Report + "\0", null)]
    [InlineData(Report, "<other/>")]
    [InlineData(Report, "<savegame><meta/></savegame>")]
    [InlineData(Report, "<!DOCTYPE savegame>" + Save)]
    [InlineData(Report, Save + "<extra/>")]
    public async Task InvalidContentLeavesNoPartialReport(string report, string save)
    {
        using var request = Payload(report, save);
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(inbox.GetFileSystemInfos());
    }

    [Fact]
    public async Task RejectsOversizeReportsAndUnexpectedParts()
    {
        using var large = Payload(Report + new string('x', ReportProtocol.MaxTextBytes));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await http.SendAsync(large)).StatusCode);
        using var extra = Payload(Report, Save);
        ((MultipartFormDataContent)extra.Content).Add(new StringContent("extra"), "file", "extra.txt");
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(extra)).StatusCode);
        Assert.Empty(inbox.GetFileSystemInfos());
    }

    [Fact]
    public async Task AnInterruptedRequestDoesNotLeaveAPartialSave()
    {
        using var request = Payload(Report, Save);
        var form = request.Content;
        var bytes = await form.ReadAsByteArrayAsync();
        request.Content = new ByteArrayContent(bytes, 0, bytes.Length - 60);
        request.Content.Headers.ContentType = form.Headers.ContentType;
        form.Dispose();
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(inbox.GetFileSystemInfos());
    }

    [Fact]
    public async Task AFullInboxRefusesUploadsWithoutRemovingOtherReports()
    {
        for (int i = 0; i < 256; i++)
            inbox.CreateSubdirectory(Guid.NewGuid().ToString("N"));
        using var request = Payload(Report);
        Assert.Equal(HttpStatusCode.InsufficientStorage, (await http.SendAsync(request)).StatusCode);
        Assert.Equal(256, inbox.GetDirectories().Length);
    }

    [Fact]
    public async Task StartupRemovesExpiredAndInterruptedReports()
    {
        var old = inbox.CreateSubdirectory(Guid.NewGuid().ToString("N"));
        var recent = inbox.CreateSubdirectory(Guid.NewGuid().ToString("N"));
        var pending = inbox.CreateSubdirectory(".pending-test");
        File.WriteAllText(Path.Combine(old.FullName, "report.txt"), "old");
        old.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-ReportProtocol.RetentionDays);

        await using var restart = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("STATE_DIRECTORY", inbox.FullName));
        using var web = restart.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(ReportProtocol.Origin) });
        string info = await web.GetStringAsync("/");
        Assert.Contains("Steam ID", info);
        Assert.DoesNotContain("Sign in", info);
        Assert.False(Directory.Exists(pending.FullName));
        Assert.Equal(recent.Name, Assert.Single(inbox.GetDirectories()).Name);
    }

    private static HttpRequestMessage Payload(string report, string save = null)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(report, Encoding.UTF8), "report", "user-provided.txt");
        if (save != null)
            form.Add(new StringContent(save), "save", "Colony name.rws");
        return new HttpRequestMessage(HttpMethod.Post, ReportProtocol.UploadPath) { Content = form };
    }
}
