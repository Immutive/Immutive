if (args is ["measure", var process]) await Measure.Run(int.Parse(process));
else if (args.Length == 0) await Checks.All();
else throw new ArgumentException("Expected no arguments or measure <process>");
