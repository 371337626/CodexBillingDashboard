using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CodexBillingDashboard;

internal sealed class CodexLogReader
{
    public static readonly DateTime FastEffectiveAt = new(2026, 7, 30, 8, 16, 8, DateTimeKind.Local);

    private readonly string _sessionsPath;

    public CodexLogReader(string sessionsPath)
    {
        _sessionsPath = sessionsPath;
    }

    public async Task<BillingSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var days = new Dictionary<DateOnly, DayBilling>();
        var warnings = new List<string>();
        var filesRead = 0;
        var filesFailed = 0;
        TierEvent? latestTier = null;

        if (!Directory.Exists(_sessionsPath))
        {
            throw new DirectoryNotFoundException($"Codex sessions directory was not found: {_sessionsPath}");
        }

        var files = Directory.EnumerateFiles(_sessionsPath, "*.jsonl", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await ReadFileAsync(file, cancellationToken);
                filesRead++;
                if (result.LatestTier is not null &&
                    (latestTier is null || result.LatestTier.Timestamp > latestTier.Timestamp))
                {
                    latestTier = result.LatestTier;
                }

                foreach (var segment in result.Segments)
                {
                    if (!days.TryGetValue(segment.Date, out var day))
                    {
                        day = new DayBilling { Date = segment.Date };
                        days.Add(segment.Date, day);
                    }

                    day.RequestCount += segment.RequestCount;
                    day.Segments.Add(segment);
                    var segmentCost = PricingCatalog.Calculate(segment.Models, segment.Tier, segment.Date);
                    if (segment.Tier == BillingTier.Fast)
                    {
                        day.FastUsage.Add(segment.Usage);
                        day.FastCost.Add(segmentCost);
                    }
                    else
                    {
                        day.StandardUsage.Add(segment.Usage);
                        day.StandardCost.Add(segmentCost);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                filesFailed++;
                if (warnings.Count < 20)
                {
                    warnings.Add($"{Path.GetFileName(file)}: {exception.Message}");
                }
            }
        }

        var currentTier = latestTier is null
            ? new CurrentTierState("unknown", "未知", "--", null, "")
            : new CurrentTierState(
                latestTier.Tier == BillingTier.Fast ? "fast" : "standard",
                latestTier.Tier == BillingTier.Fast ? "Fast" : "Standard",
                string.IsNullOrWhiteSpace(latestTier.Model) ? "--" : latestTier.Model,
                latestTier.Timestamp,
                latestTier.FileName);

        return new BillingSnapshot
        {
            GeneratedAt = DateTime.Now,
            FastEffectiveAt = FastEffectiveAt,
            SessionsPath = _sessionsPath,
            CurrentTier = currentTier,
            Days = days.Values.OrderByDescending(day => day.Date).ToList(),
            FilesRead = filesRead,
            FilesFailed = filesFailed,
            Warnings = warnings
        };
    }

    private static async Task<FileResult> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        var segments = new List<BillingSegment>();
        var activeSegments = new Dictionary<string, BillingSegment>(StringComparer.Ordinal);
        var previous = (TokenCounter?)null;
        var currentTier = BillingTier.Standard;
        var currentModel = "unknown";
        var sessionId = Path.GetFileNameWithoutExtension(path);
        var summary = "";
        var usageStarted = true;
        var sessionMetaRead = false;
        var isSubagentSession = false;
        var tierSequence = 0;
        TierEvent? latestTier = null;

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 64 * 1024);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0 ||
                (!line.Contains("session_meta", StringComparison.Ordinal) &&
                 !line.Contains("turn_context", StringComparison.Ordinal) &&
                 !line.Contains("thread_settings_applied", StringComparison.Ordinal) &&
                 !line.Contains("token_count", StringComparison.Ordinal) &&
                 !line.Contains("user_message", StringComparison.Ordinal)))
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = GetString(root, "type");
            if (!root.TryGetProperty("payload", out var payload) ||
                payload.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (type == "session_meta" && !sessionMetaRead)
            {
                sessionMetaRead = true;
                sessionId = GetString(payload, "id") ?? sessionId;
                usageStarted = !HasNonEmptyValue(payload, "forked_from_id");
                isSubagentSession = payload.TryGetProperty("source", out var source) &&
                    source.ValueKind == JsonValueKind.Object &&
                    source.TryGetProperty("subagent", out _);
                continue;
            }

            var payloadModel = GetString(payload, "model");
            if (!string.IsNullOrWhiteSpace(payloadModel))
            {
                currentModel = payloadModel.ToLowerInvariant();
            }

            var payloadType = GetString(payload, "type");
            if (type == "event_msg" && payloadType == "thread_settings_applied")
            {
                var settings = payload.TryGetProperty("thread_settings", out var value) ? value : default;
                var serviceTier = settings.ValueKind == JsonValueKind.Object
                    ? GetString(settings, "service_tier")
                    : null;
                var settingsModel = settings.ValueKind == JsonValueKind.Object
                    ? GetString(settings, "model")
                    : null;
                if (!string.IsNullOrWhiteSpace(settingsModel))
                {
                    currentModel = settingsModel.ToLowerInvariant();
                }

                var nextTier = IsFast(serviceTier) ? BillingTier.Fast : BillingTier.Standard;
                if (nextTier != currentTier)
                {
                    currentTier = nextTier;
                    tierSequence++;
                }

                var tierTimestamp = ParseTimestamp(root);
                if (tierTimestamp is not null && !isSubagentSession)
                {
                    latestTier = new TierEvent(
                        tierTimestamp.Value,
                        currentTier,
                        currentModel,
                        Path.GetFileName(path));
                }
                continue;
            }

            if (type == "turn_context")
            {
                usageStarted = true;
                continue;
            }

            if (type == "event_msg" && payloadType == "user_message" && summary.Length == 0)
            {
                summary = NormalizeSummary(GetString(payload, "message"));
                continue;
            }

            if (type != "event_msg" || payloadType != "token_count" ||
                !payload.TryGetProperty("info", out var info) ||
                info.ValueKind != JsonValueKind.Object ||
                !info.TryGetProperty("total_token_usage", out var usageElement))
            {
                continue;
            }

            var timestampValue = ParseTimestamp(root);
            if (timestampValue is null)
            {
                continue;
            }

            var current = ReadCounter(usageElement);
            var delta = GetDelta(current, previous);
            previous = current;
            if (!usageStarted || delta.Total <= 0)
            {
                continue;
            }

            var timestamp = timestampValue.Value;
            var billedTier = currentTier == BillingTier.Fast && timestamp >= FastEffectiveAt
                ? BillingTier.Fast
                : BillingTier.Standard;
            var date = DateOnly.FromDateTime(timestamp);
            var segmentKey = $"{date:yyyy-MM-dd}|{tierSequence}|{billedTier}";
            if (!activeSegments.TryGetValue(segmentKey, out var segment))
            {
                segment = new BillingSegment
                {
                    Id = $"{sessionId}:{date:yyyyMMdd}:{tierSequence}:{billedTier}",
                    Date = date,
                    Tier = billedTier,
                    StartedAt = timestamp,
                    EndedAt = timestamp,
                    SessionId = sessionId,
                    FileName = Path.GetFileName(path),
                    Summary = summary
                };
                activeSegments.Add(segmentKey, segment);
                segments.Add(segment);
            }

            segment.RequestCount++;
            segment.EndedAt = timestamp;
            if (segment.Summary.Length == 0 && summary.Length > 0)
            {
                segment.Summary = summary;
            }
            segment.Usage.Add(delta);
            if (!segment.Models.TryGetValue(currentModel, out var modelCounter))
            {
                modelCounter = new TokenCounter();
                segment.Models.Add(currentModel, modelCounter);
            }
            modelCounter.Add(delta);
        }

        return new FileResult(segments, latestTier);
    }


    private static bool IsFast(string? tier) =>
        string.Equals(tier, "fast", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(tier, "priority", StringComparison.OrdinalIgnoreCase);

    private static DateTime? ParseTimestamp(JsonElement root)
    {
        var raw = GetString(root, "timestamp");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var timestamp)
            ? timestamp.LocalDateTime
            : null;
    }

    private static TokenCounter ReadCounter(JsonElement usage) => new()
    {
        Input = GetLong(usage, "input_tokens"),
        Cached = GetLong(usage, "cached_input_tokens"),
        CacheWrite = GetLong(usage, "cache_write_input_tokens"),
        Output = GetLong(usage, "output_tokens"),
        Reasoning = GetLong(usage, "reasoning_output_tokens"),
        Total = GetLong(usage, "total_tokens")
    };

    private static TokenCounter GetDelta(TokenCounter current, TokenCounter? previous)
    {
        if (previous is null)
        {
            return current;
        }

        return new TokenCounter
        {
            Input = Delta(current.Input, previous.Input),
            Cached = Delta(current.Cached, previous.Cached),
            CacheWrite = Delta(current.CacheWrite, previous.CacheWrite),
            Output = Delta(current.Output, previous.Output),
            Reasoning = Delta(current.Reasoning, previous.Reasoning),
            Total = Delta(current.Total, previous.Total)
        };
    }

    private static long Delta(long current, long previous)
    {
        var delta = current - previous;
        return delta < 0 ? current : delta;
    }

    private static long GetLong(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.TryGetInt64(out var result)
            ? result
            : 0;

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool HasNonEmptyValue(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(name, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => false,
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            _ => true
        };
    }

    private static string NormalizeSummary(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var normalized = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length > 120 ? normalized[..117] + "..." : normalized;
    }

    private sealed record TierEvent(DateTime Timestamp, BillingTier Tier, string Model, string FileName);
    private sealed record FileResult(List<BillingSegment> Segments, TierEvent? LatestTier);
}
