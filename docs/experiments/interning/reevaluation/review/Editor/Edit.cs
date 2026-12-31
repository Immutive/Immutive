using Immutive.Interning;

[Internable] public sealed partial record Tag(int Id);
public static class Import
{
    public static Tag Read(InterningContext context, Tag item) => context.Intern(item);
}
