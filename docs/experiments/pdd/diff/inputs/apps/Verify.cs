// Standalone invocation of an existing check. No probe, benchmark or extra input.
using System;
using System.Reflection;

var assembly = Assembly.LoadFrom(args[0]);
var type = assembly.GetType(assembly.GetName().Name + ".Comparison", throwOnError: true)!;
var verify = type.GetMethod("Verify", BindingFlags.NonPublic | BindingFlags.Static)!;
Console.WriteLine($"Comparison.Verify passed {verify.Invoke(null, null)}");
