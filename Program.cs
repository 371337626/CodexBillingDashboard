using System.Text;
using System.Text.Json;

namespace CodexBillingDashboard;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 &&
            string.Equals(args[0], "--snapshot-json", StringComparison.OrdinalIgnoreCase))
        {
            return ExportSnapshotAsync(args[1]).GetAwaiter().GetResult();
        }

        if (args.Length == 2 &&
            string.Equals(args[0], "--export-csv", StringComparison.OrdinalIgnoreCase))
        {
            return ExportCsvAsync(args[1]).GetAwaiter().GetResult();
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    private static async Task<int> ExportSnapshotAsync(string outputPath)
    {
        try
        {
            var sessionsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex",
                "sessions");
            var snapshot = await new CodexLogReader(sessionsPath).ReadAsync(CancellationToken.None);
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true
            };
            var json = JsonSerializer.Serialize(SnapshotPresenter.ToWebModel(snapshot), options);
            await File.WriteAllTextAsync(outputPath, json, new UTF8Encoding(false));
            return 0;
        }
        catch (Exception exception)
        {
            try
            {
                var error = JsonSerializer.Serialize(new { error = exception.Message });
                await File.WriteAllTextAsync(outputPath, error, new UTF8Encoding(false));
            }
            catch
            {
            }

            return 1;
        }
    }

    private static async Task<int> ExportCsvAsync(string outputPath)
    {
        try
        {
            var sessionsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex",
                "sessions");
            var snapshot = await new CodexLogReader(sessionsPath).ReadAsync(CancellationToken.None);
            CsvExporter.Write(outputPath, snapshot);
            return 0;
        }
        catch
        {
            return 1;
        }
    }
}
