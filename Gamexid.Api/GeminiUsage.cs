using System.Text.Json.Nodes;

namespace Gamexid.Api;

public class GeminiUsage(IConfiguration config, ILogger<GeminiUsage> logger)
{
    public void Record(string model, JsonNode? usage)
    {
        if (usage == null) return;
        var rates = config.GetSection($"Gemini:Rates:{model}");
        var input = usage["promptTokenCount"]?.GetValue<int>() ?? 0;
        var output = (usage["candidatesTokenCount"]?.GetValue<int>() ?? 0)
            + (usage["thoughtsTokenCount"]?.GetValue<int>() ?? 0);
        var inputRate = rates.GetValue<decimal?>("Input");
        var outputRate = rates.GetValue<decimal?>("Output");
        var cost = (input * inputRate + output * outputRate) / 1_000_000m;
        logger.LogInformation("Gemini {Model} entrada {Input} salida {Output} costo estimado USD {Cost}",
            model, input, output, cost);
    }
}
