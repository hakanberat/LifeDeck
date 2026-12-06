using LifeDeck.Services.Calculator;

namespace LifeDeck.Tests;

public sealed class CalculatorEngineTests
{
    private readonly CalculatorEngine _calculator = new();

    [Theory]
    [InlineData("2 + 3 * 4", "14")]
    [InlineData("(2 + 3) * 4", "20")]
    [InlineData("-2 * -(3 + 1)", "8")]
    [InlineData("+.5 + 1,25", "1.75")]
    [InlineData("10 / 4", "2.5")]
    public void Evaluate_UsesExpectedPrecedenceAndDecimalRules(
        string expression,
        string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            _calculator.Evaluate(expression));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1 +")]
    [InlineData("(1 + 2")]
    [InlineData("1..2")]
    [InlineData("abc")]
    public void Evaluate_RejectsInvalidExpressions(string expression)
    {
        Assert.Throws<FormatException>(() => _calculator.Evaluate(expression));
    }

    [Fact]
    public void Evaluate_RejectsDivisionByZero()
    {
        Assert.Throws<DivideByZeroException>(() => _calculator.Evaluate("1 / (2 - 2)"));
    }

    [Fact]
    public void Evaluate_RejectsExcessiveInput()
    {
        Assert.Throws<FormatException>(() => _calculator.Evaluate(new string('1', 121)));
    }

    [Fact]
    public void Evaluate_ReportsDecimalOverflow()
    {
        Assert.Throws<OverflowException>(() =>
            _calculator.Evaluate("79228162514264337593543950335 + 1"));
    }
}
