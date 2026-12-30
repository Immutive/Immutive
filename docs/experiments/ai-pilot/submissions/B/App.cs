using System.Collections.Immutable;
using System.Globalization;
using FluentValidation;

public static class App
{
    private sealed record SpeedProposal(string? Draft)
    {
        public int Value { get; } =
            int.TryParse(Draft, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                ? value : 0;
    }

    private sealed class SpeedValidator : AbstractValidator<SpeedProposal>
    {
        public SpeedValidator()
        {
            RuleFor(p => p.Draft).Must(draft =>
                !string.IsNullOrEmpty(draft) && draft.All(char.IsAsciiDigit));
            RuleFor(p => p.Value).InclusiveBetween(1, 1000);
        }
    }

    private static readonly SpeedValidator Speeds = new();

    public static Reply<Factory> Apply(Factory before, bool selectA, Func<Factory, bool> save)
    {
        var speed = new SpeedProposal(selectA ? before.DraftA : before.DraftB);
        if (!Speeds.Validate(speed).IsValid)
            return new(Status.Invalid, before);

        var proposed = selectA
            ? before with { A = speed.Value, DraftA = null }
            : before with { B = speed.Value, DraftB = null };
        return Save(before, proposed, save);
    }

    private sealed class OrderValidator : AbstractValidator<Order>
    {
        public OrderValidator()
        {
            RuleFor(order => order.Lines).Cascade(CascadeMode.Stop)
                .Must(lines => !lines.IsDefaultOrEmpty && lines.Length <= 100)
                .Must(lines => lines.All(units => units is >= 1 and <= 100))
                .Must((order, lines) => lines.Sum() <= order.Stock - order.Other);
        }
    }

    private static readonly OrderValidator Orders = new();

    public static Reply<Order> Replace(Order before, ImmutableArray<int> lines, Func<Order, bool> save)
    {
        var proposed = before with { Lines = lines };
        if (!Orders.Validate(proposed).IsValid)
            return new(Status.Invalid, before);

        return Save(before, proposed, save);
    }

    private static Reply<T> Save<T>(T before, T proposed, Func<T, bool> save)
    {
        try
        {
            return save(proposed)
                ? new(Status.Saved, proposed)
                : new(Status.Conflict, before);
        }
        catch (IOException)
        {
            return new(Status.Failed, before);
        }
    }
}
