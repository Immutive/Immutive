using Immutive.Purity;

[assembly: PureByDefault]

var member = Membership.AsOf(2018, 2024);
Console.WriteLine($"Years: {member.Years}");
Console.WriteLine($"Eligible: {Membership.IsEligible(member)}");

public readonly struct Membership
{
    public Membership(int joinedYear, int currentYear)
    {
        JoinedYear = joinedYear;
        CurrentYear = currentYear;
    }

    public int JoinedYear { get; }
    public int CurrentYear { get; }
    public int Years => CurrentYear - JoinedYear;

    public static Membership AsOf(int joinedYear, int currentYear) => new(joinedYear, currentYear);
    public static bool IsEligible(Membership member) => member.Years >= 5;
}
