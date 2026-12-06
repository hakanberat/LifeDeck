using LifeDeck.Models;

namespace LifeDeck.Services.Finance;

public static class TransactionCalculator
{
    public static decimal Total(
        IEnumerable<TransactionEntry> transactions,
        string currency,
        string type)
    {
        ArgumentNullException.ThrowIfNull(transactions);

        return transactions
            .Where(transaction =>
                string.Equals(transaction.Currency, currency, StringComparison.Ordinal) &&
                string.Equals(transaction.Type, type, StringComparison.Ordinal))
            .Sum(transaction => transaction.Amount);
    }

    public static decimal Balance(
        IEnumerable<TransactionEntry> transactions,
        string currency) =>
        Total(transactions, currency, "Income") -
        Total(transactions, currency, "Expense");
}
