namespace AzureCostAlert.Models;

public sealed class AppSettings
{
    public string ResourceGroupName { get; set; } = string.Empty;
    public string TenantId { get; set; } = string.Empty;
    public string SubscriptionId { get; set; } = string.Empty;
    public string SubscriptionName { get; set; } = string.Empty;
    public int PollPeriodSeconds { get; set; } = 60;

    public static bool IsValidPollPeriod(int seconds) => seconds is >= 30 and <= 86400;
}

public sealed record CostSnapshot(decimal Amount, string Currency, DateTimeOffset RetrievedAt, bool IsStale = false, string? Error = null)
{
    public static CostSnapshot Unavailable(string message) =>
        new(0, string.Empty, DateTimeOffset.MinValue, true, message);
}

public sealed record CostSummary(CostSnapshot MonthToDate, CostSnapshot Today, bool IsStale = false, string? Error = null);
