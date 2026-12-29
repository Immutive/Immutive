// #407 uses only Parse.cs. Its unrelated enum error message depends on the rest of LEAN.
namespace QuantConnect;
static class Messages
{
    internal static class Parse
    {
        public static string ValueIsNotParseable(string text, System.Type type)
            => throw new System.NotSupportedException();
    }
}
