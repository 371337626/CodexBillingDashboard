using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CodexBillingDashboard;

internal sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };
    private readonly string _sessionsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".codex",
        "sessions");
    private CancellationTokenSource? _refreshCancellation;
    private CancellationTokenSource? _pricingRefreshCancellation;
    private BillingSnapshot? _snapshot;

    public MainForm()
    {
        Text = "Codex 计费看板";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1280, 720);
        ClientSize = new Size(1360, 860);
        BackColor = Color.FromArgb(9, 11, 16);
        Controls.Add(_webView);
        Shown += OnShown;
        FormClosed += (_, _) =>
        {
            _refreshCancellation?.Cancel();
            _pricingRefreshCancellation?.Cancel();
        };
    }

    private async void OnShown(object? sender, EventArgs eventArgs)
    {
        Shown -= OnShown;
        try
        {
            var webRoot = Path.Combine(AppContext.BaseDirectory, "web");
            if (!Directory.Exists(webRoot))
            {
                throw new DirectoryNotFoundException($"Web assets were not found: {webRoot}");
            }

            await _webView.EnsureCoreWebView2Async();
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "appassets.local",
                webRoot,
                CoreWebView2HostResourceAccessKind.DenyCors);
            _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            _webView.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                if (args.IsSuccess)
                {
                    await InitializeDashboardAsync();
                }
            };
            _webView.Source = new Uri("https://appassets.local/index.html");
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                this,
                exception.Message,
                "Codex 计费看板启动失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            Close();
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs eventArgs)
    {
        try
        {
            var request = JsonSerializer.Deserialize<WebRequest>(eventArgs.WebMessageAsJson, JsonOptions);
            switch (request?.Type)
            {
                case "refresh":
                    await RefreshAsync();
                    break;
                case "refreshPricing":
                    await RefreshPricingAndUsageAsync(request.Payload ?? "manual");
                    break;
                case "exportCsv":
                    ExportCsv(request.Payload);
                    break;
                case "openSessions":
                    OpenSessionsFolder();
                    break;
            }
        }
        catch (Exception exception)
        {
            PostMessage(new { type = "error", message = exception.Message });
        }
    }

    private async Task InitializeDashboardAsync()
    {
        await RefreshAsync();
        if (await RefreshPricingAsync("startup"))
        {
            await RefreshAsync();
        }
    }

    private async Task RefreshPricingAndUsageAsync(string trigger)
    {
        var changed = await RefreshPricingAsync(trigger);
        if (changed || !string.Equals(trigger, "startup", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshAsync();
        }
    }

    private async Task<bool> RefreshPricingAsync(string trigger)
    {
        _pricingRefreshCancellation?.Cancel();
        _pricingRefreshCancellation?.Dispose();
        _pricingRefreshCancellation = new CancellationTokenSource();
        PostMessage(new { type = "pricingLoading" });
        try
        {
            var result = await PricingCatalog.RefreshFromOfficialAsync(_pricingRefreshCancellation.Token);
            PostMessage(new
            {
                type = "pricing",
                payload = new
                {
                    items = SnapshotPresenter.ToPricingWebModel(result.Entries),
                    changed = result.Changed,
                    checkedAt = result.CheckedAt,
                    historyUpdatedAt = result.HistoryUpdatedAt,
                    source = result.Source,
                    trigger
                }
            });
            return result.Changed;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception)
        {
            PostMessage(new { type = "pricingError", message = exception.Message, trigger });
            return false;
        }
    }

    private async Task RefreshAsync()
    {
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _refreshCancellation = new CancellationTokenSource();
        var cancellationToken = _refreshCancellation.Token;
        PostMessage(new { type = "loading" });

        try
        {
            var reader = new CodexLogReader(_sessionsPath);
            var snapshot = await Task.Run(() => reader.ReadAsync(cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _snapshot = snapshot;
            PostMessage(new { type = "snapshot", payload = SnapshotPresenter.ToWebModel(snapshot) });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            PostMessage(new { type = "refreshError", message = exception.Message });
        }
    }

    private void ExportCsv(string? requestedRange)
    {
        if (_snapshot is null)
        {
            return;
        }

        var (rangeLabel, startDate, endDate) = ExportRange(requestedRange);
        using var dialog = new SaveFileDialog
        {
            Title = "导出 Codex 计费明细",
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"Codex计费明细-{rangeLabel}-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            AddExtension = true,
            DefaultExt = "csv"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        CsvExporter.Write(dialog.FileName, _snapshot, startDate, endDate);
        PostMessage(new
        {
            type = "exported",
            path = dialog.FileName,
            range = rangeLabel,
            startDate = startDate?.ToString("yyyy-MM-dd") ?? _snapshot.Days.MinBy(day => day.Date)?.Date.ToString("yyyy-MM-dd"),
            endDate = endDate?.ToString("yyyy-MM-dd") ?? _snapshot.Days.MaxBy(day => day.Date)?.Date.ToString("yyyy-MM-dd")
        });
    }

    private static (string Label, DateOnly? StartDate, DateOnly? EndDate) ExportRange(string? requestedRange)
    {
        var endDate = DateOnly.FromDateTime(DateTime.Today);
        var parts = (requestedRange ?? "day:7").Split(':', 2);
        var mode = parts.Length == 2 ? parts[0].ToLowerInvariant() : "day";
        var countText = parts.Length == 2 ? parts[1] : parts[0];
        var count = int.TryParse(countText, out var parsedCount) ? parsedCount : 7;

        return mode switch
        {
            "week" when count is 4 or 12 or 26 =>
                ($"近{count}周", StartOfWeek(endDate).AddDays(-(count - 1) * 7), endDate),
            "month" when count is 3 or 6 or 12 =>
                ($"近{count}月", new DateOnly(endDate.Year, endDate.Month, 1).AddMonths(-count + 1), endDate),
            _ => ($"近{NormalizeDayCount(count)}天", endDate.AddDays(-NormalizeDayCount(count) + 1), endDate)
        };
    }

    private static int NormalizeDayCount(int count) => count is 7 or 30 or 90 ? count : 7;

    private static DateOnly StartOfWeek(DateOnly date)
    {
        var daysSinceMonday = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-daysSinceMonday);
    }

    private void OpenSessionsFolder()
    {
        if (!Directory.Exists(_sessionsPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", _sessionsPath) { UseShellExecute = true });
    }

    private void PostMessage(object message)
    {
        if (_webView.CoreWebView2 is null || IsDisposed)
        {
            return;
        }

        _webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, JsonOptions));
    }
}
