if (args is ["--demo", var output]) { Demo.Write(output); return; }

CrossCheck.Run();
Examples.Check();
WindowCheck.Run();
PatternCheck.Run();
LowerBound.Run();
Overwrite.Run();
if (args.Contains("--bench")) Experiment.Run();
