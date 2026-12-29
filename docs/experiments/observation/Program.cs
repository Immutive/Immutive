if (args is ["--demo", var output]) { Demo.Write(output); return; }

CrossCheck.Run();
Examples.Check();
WindowCheck.Run();
PatternCheck.Run();
LowerBound.Run();
if (args.Contains("--bench")) Experiment.Run();
