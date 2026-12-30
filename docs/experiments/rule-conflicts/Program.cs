if (args.Length >= 2 && args[0] == "matrix") Matrices.Run(args[1], args.ElementAtOrDefault(2)); else Conflicts.Run(args.Single());

internal readonly record struct Input(int X, int Y, int Z);
internal static class Impact
{
    internal static string Resource(string name) => File.ReadAllText("../../../examples/" +
        (name == "Business.cs" ? "BusinessDataManagement" : "ConfigurationEditor") + "/Model.cs");
    internal static string ReplaceOnce(string text, string find, string change) =>
        text.Split(find).Length == 2 ? text.Replace(find, change) : throw new Exception(find);
}
