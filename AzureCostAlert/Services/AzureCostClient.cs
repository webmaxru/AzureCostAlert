using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Azure.Core;
using AzureCostAlert.Models;

namespace AzureCostAlert.Services;

public sealed class AzureCostClient
{
    private const string ManagementScope = "https://management.azure.com/.default";
    private readonly TokenCredential _credential;
    private readonly HttpClient _httpClient;

    public AzureCostClient(TokenCredential credential, HttpClient? httpClient = null)
    {
        _credential = credential;
        _httpClient = httpClient ?? new HttpClient { BaseAddress = new Uri("https://management.azure.com") };
    }

    public async Task<CostSummary> GetCostSummaryAsync(string subscriptionId, string resourceGroup, CancellationToken cancellationToken)
    {
        var month = await QueryAsync(subscriptionId, resourceGroup, "MonthToDate", null, cancellationToken);
        var today = DateTimeOffset.UtcNow.Date;
        var todaySnapshot = await QueryAsync(subscriptionId, resourceGroup, "Custom",
            new { from = today, to = DateTimeOffset.UtcNow }, cancellationToken);
        return new CostSummary(month, todaySnapshot);
    }

    public Task<CostSnapshot> GetMonthToDateAsync(string subscriptionId, string resourceGroup, CancellationToken cancellationToken) =>
        QueryAsync(subscriptionId, resourceGroup, "MonthToDate", null, cancellationToken);

    private async Task<CostSnapshot> QueryAsync(
        string subscriptionId,
        string resourceGroup,
        string timeframe,
        object? timePeriod,
        CancellationToken cancellationToken)
    {
        AppLogger.Info($"Cost query: starting {timeframe} ActualCost query for resource group '{resourceGroup}' and subscription '{subscriptionId}'.");
        var scope = $"/subscriptions/{Uri.EscapeDataString(subscriptionId)}/resourceGroups/{Uri.EscapeDataString(resourceGroup)}";
        var url = $"{scope}/providers/Microsoft.CostManagement/query?api-version=2023-11-01";
        var body = JsonSerializer.Serialize(new
        {
            type = "ActualCost",
            timeframe,
            timePeriod,
            dataset = new
            {
                granularity = "None",
                aggregation = new { totalCost = new { name = "Cost", function = "Sum" } },
            }
        });

        for (var attempt = 0; attempt <= 3; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            var token = await _credential.GetTokenAsync(new TokenRequestContext(new[] { ManagementScope }), cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            AppLogger.Info($"Cost query: sending request (attempt {attempt + 1}/4).");
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode == (HttpStatusCode)429 && attempt < 3)
            {
                var delay = RetryAfter(response);
                AppLogger.Info($"Cost query: received 429; retrying after {delay.TotalSeconds:0} seconds.");
                await Task.Delay(delay, cancellationToken);
                continue;
            }

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            AppLogger.Info($"Cost query: response {(int)response.StatusCode} {response.ReasonPhrase}.");
            if (!response.IsSuccessStatusCode)
            {
                AppLogger.Error($"Cost query failed. Response body: {content}");
                throw new HttpRequestException(
                    $"Cost Management returned {(int)response.StatusCode} {response.ReasonPhrase}: {content}",
                    inner: null,
                    statusCode: response.StatusCode);
            }
            AppLogger.Info("Cost query: response parsed successfully.");
            return ParseSnapshot(content);
        }

        throw new InvalidOperationException("Cost query retry limit exceeded.");
    }

    public static TimeSpan RetryAfter(HttpResponseMessage response)
    {
        var values = response.Headers
            .Where(x => x.Key.StartsWith("x-ms-ratelimit-microsoft.costmanagement-", StringComparison.OrdinalIgnoreCase)
                     && x.Key.EndsWith("retry-after", StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.Value)
            .Select(x => int.TryParse(x, out var seconds) ? seconds : 0)
            .DefaultIfEmpty(1);
        return TimeSpan.FromSeconds(Math.Max(1, values.Max()));
    }

    public static CostSnapshot ParseSnapshot(string json)
    {
        using var document = JsonDocument.Parse(json);
        var properties = document.RootElement.GetProperty("properties");
        var columns = properties.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
        var row = properties.GetProperty("rows").EnumerateArray().FirstOrDefault();
        if (row.ValueKind == JsonValueKind.Undefined)
            return new CostSnapshot(0, string.Empty, DateTimeOffset.UtcNow);
        var amountIndex = Array.FindIndex(columns, x => string.Equals(x, "Cost", StringComparison.OrdinalIgnoreCase) || string.Equals(x, "PreTaxCost", StringComparison.OrdinalIgnoreCase));
        var currencyIndex = Array.FindIndex(columns, x => string.Equals(x, "Currency", StringComparison.OrdinalIgnoreCase));
        var amount = amountIndex >= 0 ? row[amountIndex].GetDecimal() : 0;
        var currency = currencyIndex >= 0 ? row[currencyIndex].GetString() ?? string.Empty : string.Empty;
        return new CostSnapshot(amount, currency, DateTimeOffset.UtcNow);
    }
}
