using System.Text.Json;
using System.Globalization;

namespace CodexBillingDashboard;

internal sealed record ModelPrice(decimal Input, decimal Cached, decimal? CacheWrite, decimal Output);
internal sealed record PricingEntry(
    string Model,
    BillingTier Tier,
    DateOnly EffectiveDate,
    DateOnly? EndDate,
    DateTime VerifiedAt,
    string Source,
    ModelPrice Price);
internal sealed record PricingHistoryRule(
    BillingTier Tier,
    DateOnly EffectiveDate,
    DateTime VerifiedAt,
    string Source,
    Dictionary<string, ModelPrice> Prices);
internal sealed record PricingRefreshResult(
    IReadOnlyList<PricingEntry> Entries,
    bool Changed,
    DateTime CheckedAt,
    DateTime HistoryUpdatedAt,
    string Source);

internal static class PricingCatalog
{
    private const string OfficialPricingUrl = "https://developers.openai.com/api/docs/pricing.md";
    private static readonly string[] OfficialModels = ["gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.6-luna"];
    private static readonly HttpClient PricingClient = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly object HistoryLock = new();
    private static List<PricingHistoryRule>? _history;
    private static readonly IReadOnlyDictionary<string, ModelPrice> Standard =
        new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase)
        {
            ["gpt-5.6-sol"] = new(5.00m, 0.50m, 6.25m, 30.00m),
            ["gpt-5.6-terra"] = new(2.00m, 0.20m, 2.50m, 12.00m),
            ["gpt-5.6-luna"] = new(0.20m, 0.02m, 0.25m, 1.20m),
            ["gpt-5.5"] = new(5.00m, 0.50m, null, 30.00m)
        };

    private static readonly IReadOnlyDictionary<string, ModelPrice> Fast =
        new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase)
        {
            ["gpt-5.6-sol"] = new(10.00m, 1.00m, 12.50m, 60.00m),
            ["gpt-5.6-terra"] = new(4.00m, 0.40m, 5.00m, 24.00m),
            ["gpt-5.6-luna"] = new(0.40m, 0.04m, 0.50m, 2.40m),
            ["gpt-5.5"] = new(12.50m, 1.25m, null, 75.00m)
        };

    public static IEnumerable<PricingEntry> GetEntries()
    {
        var history = GetHistory();
        foreach (var tierGroup in history.GroupBy(rule => rule.Tier))
        {
            var rules = tierGroup.OrderBy(rule => rule.EffectiveDate).ToArray();
            for (var index = 0; index < rules.Length; index++)
            {
                var rule = rules[index];
                DateOnly? endDate = index + 1 < rules.Length
                    ? rules[index + 1].EffectiveDate.AddDays(-1)
                    : null;
                foreach (var model in rule.Prices.Keys.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
                {
                    yield return new PricingEntry(
                        model,
                        rule.Tier,
                        rule.EffectiveDate,
                        endDate,
                        rule.VerifiedAt,
                        rule.Source,
                        rule.Prices[model]);
                }
            }
        }
    }

    public static async Task<PricingRefreshResult> RefreshFromOfficialAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, OfficialPricingUrl);
        request.Headers.UserAgent.ParseAdd("CodexBillingDashboard/1.0");
        using var response = await PricingClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var markdown = await response.Content.ReadAsStringAsync(cancellationToken);
        var officialPrices = ParseOfficialPrices(markdown);
        var checkedAt = DateTime.Now;
        var changed = false;

        lock (HistoryLock)
        {
            _ = GetHistory();
            var history = _history!;
            foreach (var (tier, prices) in officialPrices)
            {
                var latest = history
                    .Where(item => item.Tier == tier)
                    .OrderByDescending(item => item.EffectiveDate)
                    .First();
                var merged = latest.Prices.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.OrdinalIgnoreCase);
                var tierChanged = false;
                foreach (var (model, price) in prices)
                {
                    if (!merged.TryGetValue(model, out var current) || current != price)
                    {
                        merged[model] = price;
                        tierChanged = true;
                    }
                }

                if (!tierChanged)
                {
                    continue;
                }

                var effectiveDate = DateOnly.FromDateTime(checkedAt);
                history.RemoveAll(item => item.Tier == tier && item.EffectiveDate == effectiveDate);
                history.Add(new PricingHistoryRule(
                    tier,
                    effectiveDate,
                    checkedAt,
                    OfficialPricingUrl,
                    merged));
                changed = true;
            }

            if (changed)
            {
                SaveHistory(history);
            }

            return new PricingRefreshResult(
                GetEntries().ToArray(),
                changed,
                checkedAt,
                history.Max(item => item.VerifiedAt),
                OfficialPricingUrl);
        }
    }

    public static CostAccumulator Calculate(
        IReadOnlyDictionary<string, TokenCounter> modelUsage,
        BillingTier tier,
        DateOnly? atDate = null)
    {
        var result = new CostAccumulator();
        var prices = GetPricesAtDate(tier, atDate ?? DateOnly.FromDateTime(DateTime.Today));

        foreach (var (model, usage) in modelUsage)
        {
            if (!prices.TryGetValue(model, out var price))
            {
                result.Complete = false;
                result.UnknownModels.Add(model);
                continue;
            }

            var uncached = Math.Max(0, usage.Input - usage.Cached);
            result.KnownAmount += uncached * price.Input / 1_000_000m;
            result.KnownAmount += usage.Cached * price.Cached / 1_000_000m;
            result.KnownAmount += usage.Output * price.Output / 1_000_000m;
            if (usage.CacheWrite > 0)
            {
                if (price.CacheWrite is null)
                {
                    result.Complete = false;
                }
                else
                {
                    result.KnownAmount += usage.CacheWrite * price.CacheWrite.Value / 1_000_000m;
                }
            }
        }

        return result;
    }

    private static IReadOnlyDictionary<string, ModelPrice> GetPricesAtDate(BillingTier tier, DateOnly date)
    {
        var rule = GetHistory()
            .Where(item => item.Tier == tier && item.EffectiveDate <= date)
            .OrderByDescending(item => item.EffectiveDate)
            .FirstOrDefault();
        return rule?.Prices ?? new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<PricingHistoryRule> GetHistory()
    {
        lock (HistoryLock)
        {
            if (_history is not null)
            {
                return _history;
            }

            _history = LoadHistory();
            EnsureInitialRule(_history, BillingTier.Standard, new DateOnly(2000, 1, 1), Standard);
            EnsureInitialRule(
                _history,
                BillingTier.Fast,
                DateOnly.FromDateTime(CodexLogReader.FastEffectiveAt),
                Fast);
            SaveHistory(_history);
            return _history;
        }
    }

    private static List<PricingHistoryRule> LoadHistory()
    {
        try
        {
            var path = GetHistoryPath();
            if (!File.Exists(path))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<PricingHistoryRule>>(
                File.ReadAllText(path),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static void EnsureInitialRule(
        List<PricingHistoryRule> history,
        BillingTier tier,
        DateOnly initialEffectiveDate,
        IReadOnlyDictionary<string, ModelPrice> currentPrices)
    {
        if (history.Any(item => item.Tier == tier))
        {
            return;
        }

        history.Add(new PricingHistoryRule(
            tier,
            initialEffectiveDate,
            new DateTime(2026, 8, 7),
            "Watch-CodexTokenUsage embedded",
            currentPrices.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)));
    }

    private static Dictionary<BillingTier, Dictionary<string, ModelPrice>> ParseOfficialPrices(string markdown)
    {
        var flagshipStart = markdown.IndexOf("## Flagship models", StringComparison.Ordinal);
        var flagshipEnd = markdown.IndexOf("## Cyber models", StringComparison.Ordinal);
        if (flagshipStart < 0 || flagshipEnd <= flagshipStart)
        {
            throw new InvalidDataException("OpenAI official pricing page is missing the Flagship models section.");
        }

        var section = markdown[flagshipStart..flagshipEnd];
        return new Dictionary<BillingTier, Dictionary<string, ModelPrice>>
        {
            [BillingTier.Standard] = ParsePriceTable(section, "Standard"),
            [BillingTier.Fast] = ParsePriceTable(section, "Fast mode")
        };
    }

    private static Dictionary<string, ModelPrice> ParsePriceTable(string section, string heading)
    {
        var lines = section.Replace("\r", "").Split('\n');
        var headingIndex = Array.FindIndex(lines, line => line.Trim() == heading);
        if (headingIndex < 0)
        {
            throw new InvalidDataException($"OpenAI official pricing page is missing the {heading} table.");
        }

        var endIndex = Array.FindIndex(lines, headingIndex + 1, line => line.Trim() == "All models");
        if (endIndex < 0)
        {
            throw new InvalidDataException($"OpenAI official pricing page has an incomplete {heading} table.");
        }

        var result = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines[(headingIndex + 1)..endIndex])
        {
            var cells = line.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (cells.Length < 5 || !OfficialModels.Contains(cells[0], StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            result[cells[0]] = new ModelPrice(
                ParsePrice(cells[1]),
                ParsePrice(cells[2]),
                ParsePrice(cells[3]),
                ParsePrice(cells[4]));
        }

        if (result.Count != OfficialModels.Length)
        {
            throw new InvalidDataException($"OpenAI official pricing page does not contain all expected models in the {heading} table.");
        }

        return result;
    }

    private static decimal ParsePrice(string value)
    {
        if (!decimal.TryParse(value.Trim().TrimStart('$'), NumberStyles.Number, CultureInfo.InvariantCulture, out var price))
        {
            throw new InvalidDataException($"OpenAI official pricing page contains an invalid price: {value}");
        }

        return price;
    }

    private static void SaveHistory(List<PricingHistoryRule> history)
    {
        try
        {
            var path = GetHistoryPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(
                path,
                JsonSerializer.Serialize(history.OrderBy(item => item.EffectiveDate),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        }
        catch
        {
        }
    }

    private static string GetHistoryPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CodexBillingDashboard",
        "pricing-history.json");
}
