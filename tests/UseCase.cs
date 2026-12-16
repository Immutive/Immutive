using System.Runtime.CompilerServices;

// 検証プログラムから起動されたときだけ、実際に通過した例を記録する。
internal static class UseCase
{
    internal static void Verified(int number, [CallerFilePath] string file = "")
    {
        if (Environment.GetEnvironmentVariable("STRUCTURALVIEW_TEST_REPORT") is { Length: > 0 } path)
            File.AppendAllText(path, $"{number}\t{Path.GetFileName(file)}\n");
    }
}
