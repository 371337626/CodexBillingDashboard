using System.Text.Json.Serialization;

namespace CodexBillingDashboard;

internal enum BillingTier
{
    Standard,
    Fast
}

internal sealed class TokenCounter
{
    public long Input { get; set; }
    public long Cached { get; set; }
    public long CacheWrite { get; set; }
    public long Output { get; set; }
    public long Reasoning { get; set; }
    public long Total { get; set; }

    public void Add(TokenCounter other)
    {
        Input += other.Input;
        Cached += other.Cached;
        CacheWrite += other.CacheWrite;
        Output += other.Output;
        Reasoning += other.Reasoning;
        Total += other.Total;
    }
}

internal sealed class CostAccumulator
{
    public decimal KnownAmount { get; set; }
    public bool Complete { get; set; } = true;
    public HashSet<string> UnknownModels { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Add(CostAccumulator other)
    {
        KnownAmount += other.KnownAmount;
        Complete &= other.Complete;
        UnknownModels.UnionWith(other.UnknownModels);
    }
}

internal sealed class BillingSegment
{
    public required string Id { get; init; }
    public required DateOnly Date { get; init; }
    public required BillingTier Tier { get; init; }
    public required DateTime StartedAt { get; init; }
    public DateTime EndedAt { get; set; }
    public required string SessionId { get; init; }
    public required string FileName { get; init; }
    public string Summary { get; set; } = "";
    public int RequestCount { get; set; }
    public TokenCounter Usage { get; } = new();
    public Dictionary<string, TokenCounter> Models { get; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class DayBilling
{
    public required DateOnly Date { get; init; }
    public TokenCounter StandardUsage { get; } = new();
    public TokenCounter FastUsage { get; } = new();
    public CostAccumulator StandardCost { get; } = new();
    public CostAccumulator FastCost { get; } = new();
    public int RequestCount { get; set; }
    public List<BillingSegment> Segments { get; } = [];
}

internal sealed record CurrentTierState(
    string Tier,
    string Label,
    string Model,
    DateTime? ChangedAt,
    string SourceFile);

internal sealed class BillingSnapshot
{
    public required DateTime GeneratedAt { get; init; }
    public required DateTime FastEffectiveAt { get; init; }
    public required string SessionsPath { get; init; }
    public required CurrentTierState CurrentTier { get; init; }
    public required List<DayBilling> Days { get; init; }
    public int FilesRead { get; init; }
    public int FilesFailed { get; init; }
    public List<string> Warnings { get; init; } = [];
}

internal sealed class WebRequest
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("payload")]
    public string? Payload { get; set; }
}
