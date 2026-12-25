using Selective;

if (args is ["measure", var path]) Benchmark.Run(path);
else if (args is ["repeat", var output]) Benchmark.Run(output, repeat: true);
else if (args.Length == 0) Checks.Run();
else throw new ArgumentException("Expected no arguments (checks) or measure|repeat <csv-path>");
