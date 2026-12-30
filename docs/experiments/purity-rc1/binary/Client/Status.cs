using Immutive.Purity;

public static class Status
{
    [Pure]
    public static string Label(bool active) => App.Pressed(active);
}
