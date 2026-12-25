using HistoryStudy;

if (args.Length == 0) Acceptance.Run();
else if (args is ["measure", var output]) Measurements.Run(output, Trace.All());
else if (args is ["followup", var extra]) Measurements.Run(extra, Trace.FollowUp());
else if (args is ["prefixes", var slices]) Measurements.Run(slices, Trace.Prefixes());
else throw new ArgumentException("Expected no arguments, or measure|followup|prefixes <file.csv>");
