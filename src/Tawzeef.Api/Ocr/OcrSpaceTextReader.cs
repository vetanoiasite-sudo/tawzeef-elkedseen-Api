using System.Net.Http.Headers;
using System.Text.Json;
using Tawzeef.Application.Features.CvReading;

namespace Tawzeef.Api.Ocr;

/// <summary>OCR.space (confirmed 2026-12-16, product owner's free key — a few CVs an hour is
/// fine). Engine 3 is the one that reads Arabic well (engines 1/2 refused "ara" in the trial).
/// Settings: Ocr:ApiKey (empty = reading switched off), Ocr:Endpoint, Ocr:Engine.</summary>
public class OcrSpaceTextReader(HttpClient http, IConfiguration configuration, ILogger<OcrSpaceTextReader> logger) : ICvTextReader
{
    private const string Unavailable = "قراية الـ CV مش متاحة دلوقتي — كمّل البيانات بإيدك.";

    public async Task<(string? Text, string? Error)> ReadTextAsync(Stream file, string fileName, string contentType, CancellationToken ct)
    {
        var key = configuration["Ocr:ApiKey"];
        if (string.IsNullOrWhiteSpace(key)) return (null, Unavailable);

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(key), "apikey");
        form.Add(new StringContent(configuration["Ocr:Engine"] ?? "3"), "OCREngine");
        form.Add(new StringContent("true"), "scale");
        form.Add(new StringContent("true"), "detectOrientation");
        var filePart = new StreamContent(file);
        filePart.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        // OCR.space decides the file type from the name's extension.
        var ext = contentType switch { "application/pdf" => ".pdf", "image/png" => ".png", "image/webp" => ".webp", _ => ".jpg" };
        form.Add(filePart, "file", "cv" + ext);

        try
        {
            using var response = await http.PostAsync(configuration["Ocr:Endpoint"] ?? "https://api.ocr.space/parse/image", form, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("OCR.space answered {Status}: {Body}", (int)response.StatusCode, body.Length > 300 ? body[..300] : body);
                return (null, Unavailable);
            }

            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.TryGetProperty("IsErroredOnProcessing", out var errored) && errored.ValueKind == JsonValueKind.True)
            {
                logger.LogWarning("OCR.space could not read a CV: {Error}", root.TryGetProperty("ErrorMessage", out var m) ? m.ToString() : "?");
                return (null, "مقدرناش نقرا الملف ده — جرّب صورة أوضح، أو كمّل البيانات بإيدك.");
            }

            var pages = root.TryGetProperty("ParsedResults", out var results) && results.ValueKind == JsonValueKind.Array
                ? results.EnumerateArray()
                    .Select(r => r.TryGetProperty("ParsedText", out var t) ? t.GetString() : null)
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .ToList()
                : [];
            return (string.Join("\n\n", pages!), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            if (ct.IsCancellationRequested) throw;
            logger.LogWarning(ex, "OCR.space call failed");
            return (null, Unavailable);
        }
    }
}
