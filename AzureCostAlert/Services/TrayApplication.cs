using System.Drawing;
using System.Net.Http;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using AzureCostAlert.Models;
using Forms = System.Windows.Forms;

namespace AzureCostAlert.Services;

public sealed class TrayApplication : IDisposable
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore = new();
    private AzureAuthenticator _authenticator;
    private readonly Forms.NotifyIcon _icon;
    private readonly DispatcherTimer _timer = new();
    private readonly EventHandler _timerHandler;
    private Forms.ToolStripMenuItem? _authenticationMenuItem;
    private bool _signedIn;
    private CostSummary? _lastSummary;
    private bool _polling;

    public TrayApplication(AppSettings settings)
    {
        _settings = settings;
        _authenticator = new AzureAuthenticator();
        _timerHandler = async (_, _) => await PollAsync();
        AppLogger.Info($"Application starting. Resource group configured: {!string.IsNullOrWhiteSpace(settings.ResourceGroupName)}; poll period: {settings.PollPeriodSeconds}s.");
        _icon = new Forms.NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application,
            Visible = true
        };
        _icon.MouseClick += Icon_MouseClick;
        _icon.ContextMenuStrip = CreateContextMenu();
    }

    private void Icon_MouseClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button != Forms.MouseButtons.Left ||
            string.IsNullOrWhiteSpace(_settings.TenantId) ||
            string.IsNullOrWhiteSpace(_settings.SubscriptionId) ||
            string.IsNullOrWhiteSpace(_settings.ResourceGroupName))
            return;

        var url = $"https://portal.azure.com/#@{Uri.EscapeDataString(_settings.TenantId)}/resource/subscriptions/{Uri.EscapeDataString(_settings.SubscriptionId)}/resourceGroups/{Uri.EscapeDataString(_settings.ResourceGroupName)}/costAnalysis";
        AppLogger.Info($"Opening Azure Portal Cost Analysis for tenant '{_settings.TenantId}', subscription '{_settings.SubscriptionId}', resource group '{_settings.ResourceGroupName}'.");
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    public void Start()
    {
        UpdateTooltip("Azure Cost Alert - configure a resource group");
        System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(ShowSettings));
    }

    private Forms.ContextMenuStrip CreateContextMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Refresh now", null, async (_, _) => await PollAsync());
        menu.Items.Add("Settings", null, (_, _) => ShowSettings());
        _authenticationMenuItem = new Forms.ToolStripMenuItem("Sign in");
        _authenticationMenuItem.Click += (_, _) => ShowSettings();
        menu.Items.Add(_authenticationMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Open logs", null, (_, _) => AppLogger.OpenLogDirectory());
        menu.Items.Add("Exit", null, (_, _) => System.Windows.Application.Current.Shutdown());
        return menu;
    }

    private void UpdateAuthenticationMenu()
    {
        if (_authenticationMenuItem is not null)
            _authenticationMenuItem.Text = _signedIn ? "Sign out" : "Sign in";
    }

    private async Task PollAsync()
    {
        if (_polling || string.IsNullOrWhiteSpace(_settings.ResourceGroupName))
            return;
        AppLogger.Info("Polling cycle started.");
        _polling = true;
        try
        {
            if (string.IsNullOrWhiteSpace(_settings.SubscriptionId))
                return;
            var client = new AzureCostClient(_authenticator.Credential);
            _lastSummary = await client.GetCostSummaryAsync(_settings.SubscriptionId, _settings.ResourceGroupName, CancellationToken.None);
            UpdateTooltip(FormatSummary(_lastSummary));
        }
        catch (Exception ex)
        {
            AppLogger.Error("Polling cycle failed.", ex);
            _lastSummary = _lastSummary is null
                ? new CostSummary(CostSnapshot.Unavailable(ex.Message), CostSnapshot.Unavailable(ex.Message), true, ex.Message)
                : _lastSummary with { IsStale = true, Error = ex.Message };
            UpdateTooltip(FormatPollingError(ex, _lastSummary));
        }

        finally
        {
            _polling = false;
        }
    }

    private static string FormatSummary(CostSummary summary)
    {
        return $"Azure cost\nMTD: {summary.MonthToDate.Amount:N2} {summary.MonthToDate.Currency}\nToday: {summary.Today.Amount:N2} {summary.Today.Currency}";
    }

    private static string FormatPollingError(Exception exception, CostSummary summary)
    {
        if (exception is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden })
            return "Signed in; cost access denied - see Open logs";
        return FormatSummary(summary) + " (STALE)";
    }

    private static string FormatSnapshot(CostSnapshot snapshot)
    {
        var value = snapshot.RetrievedAt == DateTimeOffset.MinValue
            ? "No value"
            : $"{snapshot.Amount:N2} {snapshot.Currency}";
        var freshness = snapshot.IsStale ? "STALE" : $"updated {snapshot.RetrievedAt.ToLocalTime():g}";
        var result = $"Azure MTD: {value} ({freshness})";
        return snapshot.IsStale && snapshot.Error is not null ? $"{result} - {snapshot.Error}" : result;
    }

    private void UpdateTooltip(string text)
    {
        _icon.Text = text.Length > 63 ? text[..60] + "..." : text;
    }

    private void ShowSettings()
    {
        AppLogger.Info("Settings dialog opened.");
        var window = new MainWindow(_settings, _authenticator, _signedIn);
        var result = window.ShowDialog();
        _authenticator = window.Authenticator;
        _signedIn = window.IsSignedIn;
        if (result == true && _signedIn)
        {
            _settingsStore.Save(_settings);
            AppLogger.Info($"Settings saved. Resource group: '{_settings.ResourceGroupName}'; poll period: {_settings.PollPeriodSeconds}s.");
            UpdateAuthenticationMenu();
            if (!_signedIn)
            {
                UpdateTooltip("Azure Cost Alert - signed out");
                return;
            }
            UpdateTooltip("Azure Cost Alert - configured");
            _timer.Interval = TimeSpan.FromSeconds(_settings.PollPeriodSeconds);
            _timer.Tick -= _timerHandler;
            _timer.Tick += _timerHandler;
            _timer.Start();
            _ = PollAsync();
        }
        else if (!_signedIn)
        {
            _timer.Stop();
            UpdateAuthenticationMenu();
            UpdateTooltip("Azure Cost Alert - signed out");
        }
    }

    public void Dispose()
    {
        AppLogger.Info("Application shutting down.");
        _timer.Stop();
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
