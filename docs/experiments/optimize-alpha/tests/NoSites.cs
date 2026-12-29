using System;
using System.Linq.Expressions;
using Immutive.Optimize;
using Vendor;

Expression<Func<string,string>> expression = s => Reader.Line(s);
if (((MethodCallExpression)expression.Body).Method != ((Func<string,string>)Reader.Line).Method ||
    Reader.Number("42") != 42 || Optimizer.GetStatus((Func<string,int>)Reader.Number) != OptimizationKind.Inactive)
    throw new InvalidOperationException("expression or wrong-case name intercepted");
Console.WriteLine("PASS no applicable site and IMOPT001");
