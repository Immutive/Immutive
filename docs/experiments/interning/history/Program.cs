using HistoryStudy;

if (args.Length == 0) Acceptance.Run();
else if (args is ["measure", var output]) Measurements.Run(output);
else throw new ArgumentException("Expected no arguments, or measure <file.csv>");
