using System.Collections.Immutable;
using Immutive.StructuralView;

namespace Workflows;

internal static class Rules
{
    // The registration system normally expands the captain and treats each other player as one value.
    // 登録システムでは通常、主将の詳細を展開し、その他の選手を一つの値として扱う。
    private sealed record Tournament(ImmutableArray<Team> Teams);
    private sealed record Team(string Code, ImmutableArray<Player> Roster,
        [property: StructureSchemaStructure] Player Captain, ImmutableArray<Player> Starters);

    [StructureSchemaScalar]
    private readonly record struct Player(string Federation, int Number,
        [property: StructureSchemaScalar] PlayerName Name);
    private readonly record struct PlayerName(string Given, string Family);

    private static (string, int) Registration(Player player) => (player.Federation, player.Number);

    private static readonly StructureSchema<Tournament> Match = StructureSchema.From<Tournament>("match", rules =>
    {
        // Registration numbers are unique within each federation. Report spelling corrections on the roster.
        // 登録番号は連盟ごとに一意。氏名の訂正は名簿の該当項目に表示する。
        var team = rules.For<Team>().KeyMember(t => t.Code);
        var player = rules.For<Player>().AsStructure().KeyBy(Registration, policyId: "registration/v1");
        player.Member(p => p.Name).AsStructure();

        // Count one substitution per role. Correcting a name does not replace the player.
        // 主将と先発の各ポジションでは、氏名の訂正と選手の交代を区別する。
        var samePlayer = EqualityComparer<Player>.Create(
            (a, b) => Registration(a) == Registration(b), p => Registration(p).GetHashCode());
        team.Member(t => t.Captain).AsScalar().Equality(samePlayer, "registration/v1");
        team.Member(t => t.Starters).Elements<Player>().AsScalar().Positional()
            .Equality(samePlayer, "registration/v1");
    });

    public static string Run(int input)
    {
        var first = new Player("JP", input, new("Aya", "Kato"));
        var second = new Player("JP", 100, new("Jun", "Ito"));
        var reserve = new Player("GB", input, new("Sam", "Hill"));
        var original = new Team("Blue", [first, second, reserve], second, [first, second]);
        var corrected = first with { Name = first.Name with { Family = "Katoh" } };
        var revised = original with
        {
            Roster = [corrected, second, reserve], Captain = reserve, Starters = [corrected, reserve]
        };

        var changes = Match.Compare(new([original]), new([revised])).Changes.ToArray();
        var name = changes.Single(c => c.Path.LastSegment?.MemberId == nameof(PlayerName.Family));
        var captain = changes.Single(c => c.Path.LastSegment?.MemberId == nameof(Team.Captain));
        var starter = changes.Single(c => c.Path.LastSegment?.Index == 1);
        if (changes.Length != 3 || name.Path[1].Key is not "Blue" || !Registration(first).Equals(name.Path[3].Key) ||
            name.After?.Value is not "Katoh" || captain.After?.Value is not Player next || next != reserve ||
            starter.After?.Value is not Player replacement || replacement != reserve)
            throw new InvalidOperationException("Expected one name correction, one new captain and one substitution.");

        return $"Blue, JP-{first.Number} {name.Before?.Value} → {name.After.Value}, captain and starter 2 {next.Federation}-{next.Number}";
    }
}
