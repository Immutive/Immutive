using System.Globalization;
using Immutive.Purity;

// Look at the parse alone, not the validator or the effectful save.
public static class Decode
{
    [Pure]
    public static int Ambient(string draft) => int.TryParse(draft, out int n) ? n : 0;

    [Pure]
    public static int Fixed(string draft) =>
        int.TryParse(draft, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
}
