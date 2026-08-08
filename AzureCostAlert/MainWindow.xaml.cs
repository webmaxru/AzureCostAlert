using System.Windows;
using System.Windows.Controls;
using AzureCostAlert.Models;
using AzureCostAlert.Services;

namespace AzureCostAlert;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore = new();
    private AzureAuthenticator _authenticator;
    private IReadOnlyList<AzureSubscription> _subscriptions = Array.Empty<AzureSubscription>();
    private bool _busy;
    public bool IsSignedIn { get; private set; }

    public MainWindow(AppSettings settings, AzureAuthenticator authenticator, bool isSignedIn)
    {
        InitializeComponent();
        _busy = true;
        _settings = settings;
        _authenticator = authenticator;
        IsSignedIn = isSignedIn;
        PollSecondsTextBox.Text = settings.PollPeriodSeconds.ToString();
        SignInButton.Visibility = isSignedIn ? Visibility.Collapsed : Visibility.Visible;
        ReloadChoicesButton.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        SignOutButton.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        if (!isSignedIn)
        {
            _settingsStore.Clear();
            _settings.TenantId = string.Empty;
            _settings.SubscriptionId = string.Empty;
            _settings.SubscriptionName = string.Empty;
            _settings.ResourceGroupName = string.Empty;
            _settings.PollPeriodSeconds = 60;
            PollSecondsTextBox.Text = "60";
            StatusTextBlock.Text = "Sign in to load directory choices.";
            AppLogger.Info("Settings opened while signed out; persisted and in-memory configuration cleared.");
        }
        else if (!string.IsNullOrWhiteSpace(settings.TenantId))
        {
            var tenant = new AzureTenant(settings.TenantId, settings.TenantId);
            TenantComboBox.ItemsSource = new[] { tenant };
            TenantComboBox.SelectedItem = tenant;
        }
        if (!string.IsNullOrWhiteSpace(settings.SubscriptionId))
        {
            var subscription = new AzureSubscription(settings.SubscriptionId,
                string.IsNullOrWhiteSpace(settings.SubscriptionName) ? settings.SubscriptionId : settings.SubscriptionName,
                settings.TenantId);
            SubscriptionComboBox.ItemsSource = new[] { subscription };
            SubscriptionComboBox.SelectedItem = subscription;
        }
        if (!string.IsNullOrWhiteSpace(settings.ResourceGroupName))
        {
            var resourceGroup = new AzureResourceGroup(settings.ResourceGroupName);
            ResourceGroupComboBox.ItemsSource = new[] { resourceGroup };
            ResourceGroupComboBox.SelectedItem = resourceGroup;
        }
        if (isSignedIn)
        {
            TenantComboBox.IsEnabled = true;
            SubscriptionComboBox.IsEnabled = true;
            ResourceGroupComboBox.IsEnabled = true;
            StatusTextBlock.Text = "Saved configuration loaded. Change selections or reload choices.";
        }
        _busy = false;
    }

    public AzureAuthenticator Authenticator => _authenticator;

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var loaded = await LoadDirectoriesAsync();
        if (loaded)
        {
            IsSignedIn = true;
            SignInButton.Visibility = Visibility.Collapsed;
            ReloadChoicesButton.Visibility = Visibility.Visible;
            SignOutButton.Visibility = Visibility.Visible;
        }
    }

    private async void ReloadChoices_Click(object sender, RoutedEventArgs e)
    {
        await LoadDirectoriesAsync();
    }

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        _authenticator = new AzureAuthenticator();
        IsSignedIn = false;
        _settingsStore.Clear();
        _settings.TenantId = string.Empty;
        _settings.SubscriptionId = string.Empty;
        _settings.SubscriptionName = string.Empty;
        _settings.ResourceGroupName = string.Empty;
        _settings.PollPeriodSeconds = 60;
        TenantComboBox.ItemsSource = null;
        SubscriptionComboBox.ItemsSource = null;
        ResourceGroupComboBox.ItemsSource = null;
        TenantComboBox.IsEnabled = false;
        SubscriptionComboBox.IsEnabled = false;
        ResourceGroupComboBox.IsEnabled = false;
        SignInButton.Visibility = Visibility.Visible;
        ReloadChoicesButton.Visibility = Visibility.Collapsed;
        SignOutButton.Visibility = Visibility.Collapsed;
        StatusTextBlock.Text = "Signed out. Click Sign in to authenticate again.";
        AppLogger.Info("User signed out; saved settings were removed.");
    }

    private async Task<bool> LoadDirectoriesAsync()
    {
        SetBusy(true, "Loading directories...");
        try
        {
            var tenants = await _authenticator.GetTenantsAsync(CancellationToken.None);
            _subscriptions = Array.Empty<AzureSubscription>();
            TenantComboBox.ItemsSource = tenants;
            TenantComboBox.SelectedItem = tenants.FirstOrDefault(x =>
                string.Equals(x.Id, _settings.TenantId, StringComparison.OrdinalIgnoreCase));
            TenantComboBox.IsEnabled = true;
            StatusTextBlock.Text = tenants.Count == 0 ? "No accessible directories were returned." : "Select a directory to load subscriptions.";
            AppLogger.Info($"Onboarding: loaded {tenants.Count} directories.");
            return true;
        }
        catch (Exception ex)
        {
            ReportError("Directory loading failed", "Could not load directories. Check Open logs for details.", ex);
            return false;
        }
        finally
        {
            SetBusy(false, StatusTextBlock.Text);
        }
    }

    private async void Tenant_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || TenantComboBox.SelectedItem is not AzureTenant tenant)
            return;

        SubscriptionComboBox.ItemsSource = null;
        ResourceGroupComboBox.ItemsSource = null;
        SubscriptionComboBox.IsEnabled = false;
        ResourceGroupComboBox.IsEnabled = false;
        SetBusy(true, $"Loading subscriptions for {tenant.DisplayName}...");
        try
        {
            _authenticator = new AzureAuthenticator(tenant.Id);
            _subscriptions = (await _authenticator.GetEnabledSubscriptionsAsync(null, CancellationToken.None))
                .OrderBy(x => x.Name)
                .ToArray();
            SubscriptionComboBox.ItemsSource = _subscriptions;
            SubscriptionComboBox.IsEnabled = _subscriptions.Count > 0;
            StatusTextBlock.Text = _subscriptions.Count > 0
                ? "Select a subscription to load resource groups."
                : "No accessible subscriptions were returned for this directory.";
            AppLogger.Info($"Onboarding: tenant '{tenant.DisplayName}' ({tenant.Id}) returned {_subscriptions.Count} subscriptions using a tenant-scoped credential.");
        }
        catch (Exception ex)
        {
            ReportError("Subscription loading failed", "Could not load subscriptions for the selected directory.", ex);
        }
        finally
        {
            SetBusy(false, StatusTextBlock.Text);
        }
    }

    private async void Subscription_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || SubscriptionComboBox.SelectedItem is not AzureSubscription subscription)
            return;

        ResourceGroupComboBox.ItemsSource = null;
        ResourceGroupComboBox.IsEnabled = false;
        SetBusy(true, $"Loading resource groups for {subscription.Name}...");
        try
        {
            var groups = await _authenticator.GetResourceGroupsAsync(subscription.Id, tenantId: null, CancellationToken.None);
            ResourceGroupComboBox.ItemsSource = groups;
            ResourceGroupComboBox.IsEnabled = groups.Count > 0;
            StatusTextBlock.Text = groups.Count > 0
                ? "Select a resource group, then click Save."
                : "No resource groups were returned for this subscription.";
            AppLogger.Info($"Onboarding: subscription '{subscription.Name}' ({subscription.Id}) has {groups.Count} resource groups.");
        }
        catch (Exception ex)
        {
            ReportError("Resource-group loading failed", "Could not load resource groups for the selected subscription.", ex);
        }
        finally
        {
            SetBusy(false, StatusTextBlock.Text);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (TenantComboBox.SelectedItem is not AzureTenant tenant ||
            SubscriptionComboBox.SelectedItem is not AzureSubscription subscription ||
            ResourceGroupComboBox.SelectedItem is not AzureResourceGroup resourceGroup ||
            !int.TryParse(PollSecondsTextBox.Text, out var seconds) ||
            !AppSettings.IsValidPollPeriod(seconds))
        {
            ReportError("Incomplete setup", "Select a directory, subscription, resource group, and valid polling period.", null);
            return;
        }

        _settings.TenantId = tenant.Id;
        _settings.SubscriptionId = subscription.Id;
        _settings.SubscriptionName = subscription.Name;
        _settings.ResourceGroupName = resourceGroup.Name;
        _settings.PollPeriodSeconds = seconds;
        DialogResult = true;
        Close();
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        LoadingProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StatusTextBlock.Text = status;
        SignInButton.IsEnabled = !busy;
        ReloadChoicesButton.IsEnabled = !busy;
        SignOutButton.IsEnabled = !busy;
        TenantComboBox.IsEnabled = !busy && TenantComboBox.Items.Count > 0;
        SubscriptionComboBox.IsEnabled = !busy && SubscriptionComboBox.Items.Count > 0;
        ResourceGroupComboBox.IsEnabled = !busy && ResourceGroupComboBox.Items.Count > 0;
    }

    private void ReportError(string title, string message, Exception? exception)
    {
        if (exception is not null)
            AppLogger.Error($"Onboarding: {title}.", exception);
        else
            AppLogger.Error($"Onboarding: {title}.");
        StatusTextBlock.Text = $"{title}. See Open logs.";
        System.Windows.MessageBox.Show(message + (exception is null ? string.Empty : $"\n\n{exception.Message}"),
            title, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
