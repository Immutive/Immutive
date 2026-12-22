using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Checkout;

[SupportedOSPlatform("browser")]
public static partial class Program
{
    private static readonly Review Review = new();
    public static void Main() { }

    [JSExport]
    public static Task<string> Run(string input) => Review.RunJson(input);
}
