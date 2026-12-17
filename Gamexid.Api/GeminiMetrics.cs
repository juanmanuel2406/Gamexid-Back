using System.Diagnostics;

namespace Gamexid.Api;

public class GeminiMetrics(ILogger<GeminiMetrics> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        int status = 0;
        try
        {
            var response = await base.SendAsync(request, ct);
            status = (int)response.StatusCode;
            return response;
        }
        finally
        {
            var level = status is >= 200 and < 300 ? LogLevel.Information : LogLevel.Warning;
            logger.Log(level, "Gemini HTTP {Status} en {ElapsedMs} ms", status, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
}
