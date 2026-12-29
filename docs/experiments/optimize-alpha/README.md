# Immutive.Optimize 0.1.0-alpha.1

[日本語](README.ja.md)

Keep your existing C# calls and DLLs. Opt in to specific public static text methods in the consuming .NET 10 app. An interceptor calls the original and checks the actual implementation after its first success. Only two narrowly defined operations are eligible. This local alpha targets the .NET 10 CLI and C# 14.

## Try it

From the extracted kit, run the following commands. In a source checkout, first run `dotnet pack Runtime -c Release -o packages`.

```sh
dotnet run -c Release --project sample
dotnet run -c Release --project sample -- --off
```

Expect `Invoice 0042`, `1,200.50` and serial numbers 1 then 2. The first run shows FirstSegment, InvariantNumber and Unsupported. The second shows Disabled. Compare time and allocations on your own machine. To look for candidates, use a **trusted local DLL** and a public type name. This loads the assembly and reads method bodies. It does not invoke the candidate methods.

```sh
dotnet run -c Release --project sample -- --inspect sample/bin/Release/net10.0/ReceiptTools.dll ReceiptTools.Receipt
```

## Use in an app

Add the local folder containing the nupkg as a package source for your app. If the app already references ReceiptTools.dll, add the following to the project. Substitute the actual names, separated by commas. No selection means no interception.

```xml
<PropertyGroup>
  <ImmutiveOptimize>ReceiptTools.Receipt.Title,ReceiptTools.Receipt.Amount</ImmutiveOptimize>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Immutive.Optimize" Version="0.1.0-alpha.1" PrivateAssets="all" />
</ItemGroup>
```

```csharp
using ReceiptTools;

string title = "Invoice 0042\r\nnotes".Title();
decimal amount = Receipt.Amount("1200.50");
```

Direct calls in this compilation can be intercepted, including extension syntax. Calls inside other DLLs, expression trees, method groups, query syntax and dynamic dispatch are outside the scope. For a manual path, bind once with `var read = Immutive.Optimize.Optimizer.Bind<decimal>(Receipt.Amount);` and reuse `read(text)` without configuring interception.

## Check and disable

- `Optimizer.Inspect(methodInfo)` classifies a loaded body. `Optimizer.GetStatus((Func<string, decimal>)Receipt.Amount)` reports the method's observed plan. It is not a per-call hit counter. Inactive means no successful observation. Unsupported means the original still runs. IMOPT001 means no applicable direct site was found. Check spelling, overload and caller.
- Call `AppContext.SetSwitch("Immutive.Optimize.Disable", true)` **before first use** to bypass specialization. Restart after changing the switch. Remove the setting and rebuild to remove interception itself.
- FirstSegment recognizes exactly a null/empty guard followed by `s.Split(new[] { '\r', '\n' }).FirstOrDefault()`. It returns the first segment without allocating the tail. InvariantNumber recognizes a direct invariant-culture Parse call returning int, long, double or decimal. Only successes for strings up to 128 UTF-16 code units are cached. Each physical thread retains at most one text per numeric type. Keys include site identity and ordinal text. `Optimizer.ClearCurrentThread()` releases those entries for this thread. Avoid sensitive inputs.

## Limits

Only specific optimized IL sequences with verified framework references are accepted. Public, non-generic top-level types and ordinary static methods with one required string parameter are supported. An unfamiliar build may use the original. First use includes reflection and JIT costs. Changing inputs and cheap operations may slow down. Benchmark before enabling.

Use a normal JIT build with stable assemblies, without Hot Reload, instrumentation that alters execution, or competing interceptors. AOT and trimmed publishing are outside the alpha. The adapter changes the call stack even on fallback. Avoid stack-sensitive code. The sample and local package contain no upstream vendor binaries.
