using AzureCostAlert.Models;
using AzureCostAlert.Services;

namespace AzureCostAlert.Tests;

public sealed class CostClientTests
{
    [Fact]
    public void ParseSnapshot_ReadsCostAndCurrency()
    {
        const string json = """
        {"properties":{"columns":[{"name":"Cost","type":"Number"},{"name":"Currency","type":"String"}],"rows":[[12.34,"USD"]]}}
        """;

        var result = AzureCostClient.ParseSnapshot(json);

        Assert.Equal(12.34m, result.Amount);
        Assert.Equal("USD", result.Currency);
        Assert.False(result.IsStale);
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(86401, false)]
    public void PollPeriodValidation_EnforcesSafeRange(int seconds, bool expected)
    {
        Assert.Equal(expected, AppSettings.IsValidPollPeriod(seconds));
    }
}
