using StateSmith.Runner;
using StateSmith.Output.UserConfig;

new SmRunner(new RunnerSettings("Stock.plantuml")
{
    outputDirectory = "../Compare/obj",
    transpilerId = TranspilerId.CSharp,
    propagateExceptions = true
}, new Config()).Run();

sealed class Config : IRenderConfigCSharp
{
    public bool UsePartialClass => true;
}
