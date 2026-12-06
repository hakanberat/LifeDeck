using LifeDeck.Models;
using LifeDeck.Services.Finance;

namespace LifeDeck.Tests;

public sealed class TransactionCalculatorTests
{
    [Fact]
    public void Totals_AreDecimalAndCurrenciesRemainIndependent()
    {
        var records = new[]
        {
            Entry("Income", 100.10m, "TRY"),
            Entry("Expense", 25.05m, "TRY"),
            Entry("Income", 9.99m, "USD"),
            Entry("Expense", 1.11m, "USD")
        };

        Assert.Equal(75.05m, TransactionCalculator.Balance(records, "TRY"));
        Assert.Equal(8.88m, TransactionCalculator.Balance(records, "USD"));
        Assert.Equal(0m, TransactionCalculator.Balance(records, "EUR"));
    }

    private static TransactionEntry Entry(string type, decimal amount, string currency) =>
        new() { Type = type, Amount = amount, Currency = currency };
}
