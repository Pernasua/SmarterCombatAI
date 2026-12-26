using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace SmarterCombatAI.Brain.Reporting
{
    internal sealed class ReportClient
    {
        internal static readonly ReportClient Inbox = new ReportClient(new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            BaseAddress = new Uri(ReportProtocol.Origin),
            Timeout = TimeSpan.FromMinutes(3)
        });

        private readonly HttpClient http;

        internal ReportClient(HttpClient http)
        {
            this.http = http;
        }

        internal async Task SubmitAsync(string report, ReportSave save = null)
        {
            if (Encoding.UTF8.GetByteCount(report) > ReportProtocol.MaxTextBytes)
                throw new ArgumentException("The diagnostic report is too large.", nameof(report));

            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(report, Encoding.UTF8), "report", "report.txt");
            if (save != null)
                form.Add(new StreamContent(save.Open()), "save", "save.rws");

            using var request = new HttpRequestMessage(HttpMethod.Post, ReportProtocol.UploadPath) { Content = form };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Created)
                throw new HttpRequestException("Report upload failed.", null, response.StatusCode);
        }
    }
}
