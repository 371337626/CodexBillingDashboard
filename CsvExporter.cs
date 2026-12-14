using System.Globalization;
using System.Text;

namespace CodexBillingDashboard;

internal static class CsvExporter
{
    public static void Write(
        string path,
        BillingSnapshot snapshot,
        DateOnly? startDate = null,
        DateOnly? endDate = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("日期,模式,开始时间,结束时间,会话,模型,总Token,输入Token,缓存Token,输出Token,已知费用,费用完整,未知模型,摘要");
        foreach (var day in snapshot.Days
                     .Where(item => startDate is null || item.Date >= startDate)
                     .Where(item => endDate is null || item.Date <= endDate)
                     .OrderByDescending(item => item.Date))
        {
            foreach (var segment in day.Segments.OrderBy(item => item.StartedAt))
            {
                var cost = PricingCatalog.Calculate(segment.Models, segment.Tier, segment.Date);
                builder.Append(Csv(day.Date.ToString("yyyy-MM-dd"))).Append(',');
                builder.Append(Csv(segment.Tier == BillingTier.Fast ? "Fast" : "Standard")).Append(',');
                builder.Append(Csv(segment.StartedAt.ToString("HH:mm:ss"))).Append(',');
                builder.Append(Csv(segment.EndedAt.ToString("HH:mm:ss"))).Append(',');
                builder.Append(Csv(segment.SessionId)).Append(',');
                builder.Append(Csv(string.Join(" / ", segment.Models.Keys.OrderBy(item => item)))).Append(',');
                builder.Append(segment.Usage.Total).Append(',');
                builder.Append(segment.Usage.Input).Append(',');
                builder.Append(segment.Usage.Cached).Append(',');
                builder.Append(segment.Usage.Output).Append(',');
                builder.Append(cost.KnownAmount.ToString("0.000000", CultureInfo.InvariantCulture)).Append(',');
                builder.Append(cost.Complete ? "是" : "否").Append(',');
                builder.Append(Csv(string.Join(" / ", cost.UnknownModels.OrderBy(item => item)))).Append(',');
                builder.AppendLine(Csv(segment.Summary));
            }
        }

        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(true));
    }

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
}
