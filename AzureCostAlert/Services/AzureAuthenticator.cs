using System.Net.Http.Headers;
using System.Net.Http;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;

namespace AzureCostAlert.Services;

public sealed class AzureAuthenticator
{
    private readonly InteractiveBrowserCredential _credential;
    private readonly HttpClient _httpClient = new() { BaseAddress = new Uri("https://management.azure.com") };

    public AzureAuthenticator(string? tenantId = null)
    {
        var options = new InteractiveBrowserCredentialOptions
        {
            TokenCachePersistenceOptions = new TokenCachePersistenceOptions
            {
                Name = "AzureCostAlert",
                UnsafeAllowUnencryptedStorage = false
            }
        };
        if (!string.IsNullOrWhiteSpace(tenantId))
            options.TenantId = tenantId.Trim();
        _credential = new InteractiveBrowserCredential(options);
        AppLogger.Info($"Azure authentication configured for tenant '{(string.IsNullOrWhiteSpace(tenantId) ? "default" : tenantId.Trim())}'.");
    }

    public TokenCredential Credential => _credential;

    public async Task<IReadOnlyList<AzureTenant>> GetTenantsAsync(CancellationToken cancellationToken)
    {
        var token = await _credential.GetTokenAsync(new TokenRequestContext(new[] { "https://management.azure.com/.default" }), cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/tenants?api-version=2020-01-01");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        AppLogger.Info($"Azure directory lookup: response {(int)response.StatusCode} {response.ReasonPhrase}.");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Tenant lookup returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        using var json = JsonDocument.Parse(content);
        return json.RootElement.GetProperty("value").EnumerateArray()
            .Select(x => new AzureTenant(
                x.GetProperty("tenantId").GetString()!,
                x.TryGetProperty("displayName", out var displayName) ? displayName.GetString() ?? string.Empty : string.Empty))
            .OrderBy(x => x.DisplayName)
            .ToArray();
    }

    public async Task<IReadOnlyList<AzureSubscription>> GetEnabledSubscriptionsAsync(string? tenantId, CancellationToken cancellationToken)
    {
        AppLogger.Info("Azure authentication: requesting management token.");
        var token = await GetTokenAsync(tenantId, cancellationToken);
        AppLogger.Info($"Azure authentication: token acquired; expires {token.ExpiresOn:O}.");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/subscriptions?api-version=2020-01-01");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        AppLogger.Info($"Azure authentication: subscription response {(int)response.StatusCode} {response.ReasonPhrase}.");
        if (!response.IsSuccessStatusCode)
        {
            AppLogger.Error($"Azure authentication: subscription request failed. Response body: {content}");
            throw new HttpRequestException($"Subscription lookup returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        }
        using var json = JsonDocument.Parse(content);
        return json.RootElement.GetProperty("value").EnumerateArray()
            .Where(x => string.Equals(x.GetProperty("state").GetString(), "Enabled", StringComparison.OrdinalIgnoreCase))
            .Select(x => new AzureSubscription(
                x.GetProperty("subscriptionId").GetString()!,
                x.GetProperty("displayName").GetString() ?? string.Empty,
                x.TryGetProperty("tenantId", out var tenant) ? tenant.GetString() ?? string.Empty : string.Empty))
            .ToArray();
    }

    public async Task<IReadOnlyList<AzureResourceGroup>> GetResourceGroupsAsync(string subscriptionId, string? tenantId, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(tenantId, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/subscriptions/{Uri.EscapeDataString(subscriptionId)}/resourcegroups?api-version=2021-04-01");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        AppLogger.Info($"Azure authentication: resource group response {(int)response.StatusCode} {response.ReasonPhrase} for subscription '{subscriptionId}'.");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Resource group lookup returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        using var json = JsonDocument.Parse(content);
        return json.RootElement.GetProperty("value").EnumerateArray()
            .Select(x => new AzureResourceGroup(x.GetProperty("name").GetString()!))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private Task<AccessToken> GetTokenAsync(string? tenantId, CancellationToken cancellationToken)
    {
        var context = new TokenRequestContext(new[] { "https://management.azure.com/.default" }, tenantId: tenantId);
        return _credential.GetTokenAsync(context, cancellationToken).AsTask();
    }

}

public sealed record AzureSubscription(string Id, string Name, string TenantId);
public sealed record AzureResourceGroup(string Name);
public sealed record AzureTenant(string Id, string DisplayName);
