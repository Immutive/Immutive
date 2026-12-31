# Immutive.Purity — Find hidden inputs that change calculation results

[日本語](README.ja.md) · [Attributes and diagnostics](API.md) · [Examples and limits](Guide.md)

Immutive.Purity is a Roslyn analyzer for C#. At build time it finds calculations that depend on the clock, mutable settings or other values missing from the argument list. When a helper reads one of these values, the diagnostic identifies the source and the call path. Purity also detects effects such as changing shared data or writing to the console.

For example, recalculating a quote can produce a different delivery fee for the same order if the calculation reads today's date. Pass the day of the order to let the caller choose which date to use.

**Start with one function in an existing project.** Even when Purity cannot verify an input type, it can still flag a new clock read in the function. Analysis has limits. An absence of warnings alone cannot establish purity.

## Check your first calculation

For production, use [stable 1.0.0](https://github.com/Immutive/Immutive/releases/tag/purity/v1.0.0) and its installation instructions.

To check for process-dependent hashes and implicit OS choices, download `Immutive.Purity.1.1.0-alpha.3.nupkg` from the [preview release](https://github.com/Immutive/Immutive/releases/tag/purity/v1.1.0-alpha.3) or build it from source. The first example is a .NET 10 console app. Choose the starting point that matches what you have.

**With the sample bundle**, use the .NET 10 SDK or a newer SDK with .NET 10 targeting and runtime support. The package is in `bin/feed`. Go straight to [running the sample](#run-the-calculation) in the extracted folder.

**From a source checkout**, install SDKs 10.0.405 and 11.0.101. Run the following command in `products/Purity`.

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
```

**With only the package**, create `bin/feed` in an empty working directory and put the `.nupkg` there. Create the project with the command below, add the [package reference](#use-purity-in-your-project) to `FirstCheck.csproj` and replace `Program.cs` with the code on this page.

```sh
dotnet new console --framework net10.0 --no-restore -o examples/FirstCheck
```

### Run the calculation

Here is the complete `examples/FirstCheck/Program.cs` file. The `[Pure]` attribute selects `Total` for inspection. The caller displays the result outside the calculation.

```csharp
using System;
using Immutive.Purity;

Console.WriteLine(Fees.Total(200, DayOfWeek.Monday));

static class Fees
{
    [Pure]
    public static int Total(int cents, DayOfWeek day) =>
        cents + (day == DayOfWeek.Sunday ? 0 : 50);
}
```

Restore and run the sample.

```sh
dotnet restore examples/FirstCheck --source ./bin/feed
dotnet run --project examples/FirstCheck --no-restore
```

It prints `250` for Monday. That includes the price of 200 and a delivery fee of 50.

### Introduce a hidden input and fix it

In `examples/FirstCheck/Program.cs`, replace `day ==` with `DateTime.Today.DayOfWeek ==`. Now the calculation reads the current day instead of using its argument.

For a method marked with `[Pure]`, PURE001 is a warning by default. Treat it as an error for this build.

```sh
dotnet build examples/FirstCheck --no-restore -p:WarningsAsErrors=PURE001
```

The build fails at `DateTime.Today` with `error PURE001: Fees.Total reads DateTime.Today.` Choose the date outside the calculation and pass the day as an argument.

Restore `day ==`, repeat the build and run `dotnet run --project examples/FirstCheck --no-build`. The build succeeds and the output is `250`.

## Use Purity in your project

The C# analyzer targets Roslyn 4.14 and later. A source generator adds the attributes to your compilation. Purity requires no runtime DLL or other Immutive product.

For this preview, add this reference inside `<Project>` in your project file.

```xml
<ItemGroup>
  <PackageReference Include="Immutive.Purity" Version="1.1.0-alpha.3" PrivateAssets="all" />
</ItemGroup>
```

Add the folder containing the `.nupkg` to your NuGet package sources. Keep the feeds for existing dependencies. Run `dotnet restore` in the project directory.

Add `using Immutive.Purity;`, mark a calculation with `[Pure]` and run `dotnet build`. If another attribute has the same short name, use `[Immutive.Purity.Pure]`.

### Choose what should stop a build

| Goal | Starting point |
|---|---|
| Catch accidental effects in existing code | Use `[Pure]` and the settings below. Unverified calls remain visible as IDE suggestions. |
| Require verification as well | Change PURE003 to `error` below. Set PURE002 separately to control how possible exceptions are reported. |
| Include new code by default | Add `[assembly: PureByDefault]` and mark I/O methods with `[Impure]`. By default, unverified code now fails the build. |

For gradual adoption, add the following settings to the project’s `.editorconfig`. Per-rule settings also override the assembly defaults.

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = suggestion
dotnet_diagnostic.PURE003.severity = suggestion
dotnet_diagnostic.PURE004.severity = error
dotnet_diagnostic.PURE005.severity = suggestion
```

## Choose an example

| Goal | Where to start |
|---|---|
| Find the helper that reads a mutable tax rate | [Follow the call path](Guide.md#find-a-hidden-input-in-a-helper) |
| Check changes when an external type is unverified | [Catch effects in unverified code](Guide.md#catch-effects-in-unverified-code) |
| Replay a calculation with recorded inputs | [Select the lambda to execute](Guide.md#switch-between-recorded-and-live-values) |
| Filter and total invoice lines | [Use LINQ with immutable collections](Guide.md#project-values-through-a-generic-helper) |
| Check both the data and the calculation | [Combine Purity with Immutability](Guide.md#check-calculations-and-data-by-default) |
| Trust only reviewed ways of calling another DLL | [Specify argument conditions](Guide.md#trust-specific-calls-into-another-dll) |

[Five attributes and six diagnostics](API.md) · [Examples and analysis limits](Guide.md) · [QuickStart calculations](Guide.md#find-a-hidden-input-in-a-helper)
