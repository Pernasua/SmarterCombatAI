using System.Text;
using System.Xml;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using SmarterCombatAI.Brain.Reporting;

namespace Support;

internal static class ReportUpload
{
    public static async Task<IResult> Receive(HttpRequest request, ReportStore store, ILogger<ReportStore> logger, CancellationToken cancel)
    {
        if (request.ContentLength == null)
            return Results.StatusCode(StatusCodes.Status411LengthRequired);
        if (request.ContentLength > ReportProtocol.MaxRequestBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var media)
            || !media.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        string? boundary = HeaderUtilities.RemoveQuotes(media.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 128)
            return Results.BadRequest();

        // The client sends a short log first. Stream the optional save straight to private storage.
        var reader = new MultipartReader(boundary, request.Body) { HeadersLengthLimit = 2048 };
        var pending = store.Begin();
        try
        {
            var log = await reader.ReadNextSectionAsync(cancel);
            if (log?.AsFileSection()?.Name != "report")
                return Results.BadRequest();

            var buffer = new byte[ReportProtocol.MaxTextBytes + 1];
            int count = await log.Body.ReadAtLeastAsync(buffer, buffer.Length, false, cancel);
            if (count > ReportProtocol.MaxTextBytes)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            string body = new UTF8Encoding(false, true).GetString(buffer, 0, count);
            if (!body.StartsWith("RimWorld ", StringComparison.Ordinal)
                || !body.Contains("\nSmarter Combat AI ", StringComparison.Ordinal)
                || body.Any(c => char.IsControl(c) && c != '\r' && c != '\n' && c != '\t'))
                return Results.BadRequest();
            await File.WriteAllTextAsync(Path.Combine(pending.FullName, "report.txt"), body, cancel);

            var save = await reader.ReadNextSectionAsync(cancel);
            if (save != null)
            {
                if (save.AsFileSection()?.Name != "save")
                    return Results.BadRequest();
                await using var file = File.Create(Path.Combine(pending.FullName, "save.rws"));
                await save.Body.CopyToAsync(file, cancel);
                if (file.Length > ReportProtocol.MaxSaveBytes)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                if (await reader.ReadNextSectionAsync(cancel) != null || !await IsSave(file, cancel))
                    return Results.BadRequest();
            }

            cancel.ThrowIfCancellationRequested();
            return store.Publish(pending)
                ? Results.StatusCode(StatusCodes.Status201Created)
                : Results.StatusCode(StatusCodes.Status507InsufficientStorage);
        }
        catch (Exception error) when (error is InvalidDataException or XmlException or DecoderFallbackException)
        {
            return Results.BadRequest();
        }
        catch (IOException error) when (error is not BadHttpRequestException)
        {
            // MultipartReader signals an incomplete part with IOException.
            logger.LogWarning(error, "Report transfer interrupted");
            return Results.BadRequest();
        }
        finally
        {
            if (Directory.Exists(pending.FullName))
                pending.Delete(true);
        }
    }

    private static async Task<bool> IsSave(Stream stream, CancellationToken cancel)
    {
        stream.Position = 0;
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = ReportProtocol.MaxSaveBytes
        });

        string section = "";
        bool hasVersion = false;
        bool hasClock = false;
        while (await xml.ReadAsync())
        {
            cancel.ThrowIfCancellationRequested();
            if (xml.NodeType != XmlNodeType.Element)
                continue;
            if (xml.Depth > 256 || (xml.Depth == 0 && xml.Name != "savegame"))
                return false;
            if (xml.Depth == 1)
                section = xml.Name;
            if (xml.Depth == 2 && section == "meta" && xml.Name == "gameVersion" && !xml.IsEmptyElement)
                hasVersion = true;
            if (xml.Depth == 2 && section == "game" && xml.Name == "tickManager")
                hasClock = true;
        }
        return hasVersion && hasClock;
    }
}
