class Runner
{
    static int Main(string[] args) => args.Length == 0 ? Program.Main() :
        new NUnitLite.AutoRun().Execute(new[]{"--noresult", "--workers=0", "--noheader"});
}
