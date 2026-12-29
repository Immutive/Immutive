using System.Linq.Expressions;
using System.Text.Json;

ContractTests.Run();
object[] contracts =
[
    .. Seats.Models(), .. Stock.Models(), .. Printer.Models(), .. Imports.Models(), .. Reports.Models()
];
Console.WriteLine(JsonSerializer.Serialize(contracts));

internal enum NoCommand { None }

// Keep a single text of the weak rule. A variant can add just its missing clause.
internal static class Rules
{
    public static Expression<T> And<T>(this Expression<T> rule, Expression<T> extra) where T : Delegate
    {
        var parameters = extra.Parameters.Zip(rule.Parameters).ToDictionary(x => x.First, x => x.Second);
        var body = new Rename(parameters).Visit(extra.Body);
        return Expression.Lambda<T>(Expression.AndAlso(rule.Body, body), rule.Parameters);
    }

    private sealed class Rename(Dictionary<ParameterExpression, ParameterExpression> parameters) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => parameters.GetValueOrDefault(node, node);
    }
}
