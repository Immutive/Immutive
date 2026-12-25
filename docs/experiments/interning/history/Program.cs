using HistoryStudy;

if (args.Length == 0) Acceptance.Run();
else if (args is ["measure", var output]) Measurements.Run(output, Trace.All());
else if (args is ["followup", var extra]) Measurements.Run(extra, Trace.FollowUp());
else throw new ArgumentException("Expected no arguments, or measure|followup <file.csv>");
