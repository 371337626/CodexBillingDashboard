namespace CodexBillingDashboard;

internal static class SnapshotPresenter
{
    public static object ToWebModel(BillingSnapshot snapshot)
    {
        return new
        {
            generatedAt = snapshot.GeneratedAt,
            fastEffectiveAt = snapshot.FastEffectiveAt,
            sessionsPath = snapshot.SessionsPath,
            currentTier = new
            {
                tier = snapshot.CurrentTier.Tier,
                label = snapshot.CurrentTier.Label,
                model = snapshot.CurrentTier.Model,
                changedAt = snapshot.CurrentTier.ChangedAt,
                sourceFile = snapshot.CurrentTier.SourceFile
            },
            diagnostics = new
            {
                filesRead = snapshot.FilesRead,
                filesFailed = snapshot.FilesFailed,
                warnings = snapshot.Warnings
            },
            pricing = ToPricingWebModel(PricingCatalog.GetEntries()),
            days = snapshot.Days.Select(day => new
            {
                date = day.Date.ToString("yyyy-MM-dd"),
                requests = day.RequestCount,
                standard = TierModel(day.StandardUsage, day.StandardCost),
                fast = TierModel(day.FastUsage, day.FastCost),
                segments = day.Segments
                    .OrderByDescending(segment => segment.StartedAt)
                    .Select(segment =>
                    {
                        var cost = PricingCatalog.Calculate(segment.Models, segment.Tier, segment.Date);
                        return new
                        {
                            id = segment.Id,
                            tier = segment.Tier == BillingTier.Fast ? "fast" : "standard",
                            tierLabel = segment.Tier == BillingTier.Fast ? "Fast" : "Standard",
                            startedAt = segment.StartedAt,
                            endedAt = segment.EndedAt,
                            sessionId = segment.SessionId,
                            fileName = segment.FileName,
                            summary = segment.Summary,
                            requests = segment.RequestCount,
                            usage = UsageModel(segment.Usage),
                            cost = CostModel(cost),
                            models = segment.Models.Select(pair => new
                            {
                                name = pair.Key,
                                usage = UsageModel(pair.Value)
                            }).OrderByDescending(item => item.usage.total)
                        };
                    })
            })
        };
    }

    public static object ToPricingWebModel(IEnumerable<PricingEntry> entries) => entries.Select(entry => new
    {
        model = entry.Model,
        tier = entry.Tier == BillingTier.Fast ? "fast" : "standard",
        tierLabel = entry.Tier == BillingTier.Fast ? "Fast" : "Standard",
        effectiveDate = entry.EffectiveDate.ToString("yyyy-MM-dd"),
        endDate = entry.EndDate?.ToString("yyyy-MM-dd"),
        verifiedAt = entry.VerifiedAt,
        source = entry.Source,
        input = entry.Price.Input,
        cached = entry.Price.Cached,
        cacheWrite = entry.Price.CacheWrite,
        output = entry.Price.Output
    }).ToArray();

    private static object TierModel(TokenCounter usage, CostAccumulator cost) => new
    {
        usage = UsageModel(usage),
        cost = CostModel(cost)
    };

    private static dynamic UsageModel(TokenCounter usage) => new
    {
        input = usage.Input,
        cached = usage.Cached,
        cacheWrite = usage.CacheWrite,
        output = usage.Output,
        reasoning = usage.Reasoning,
        total = usage.Total
    };

    private static object CostModel(CostAccumulator cost) => new
    {
        knownAmount = decimal.Round(cost.KnownAmount, 6),
        complete = cost.Complete,
        unknownModels = cost.UnknownModels.OrderBy(model => model).ToArray()
    };
}
