# Inspect a method in a trusted DLL

[日本語](README.ja.md)

Use the SDK selected by the Purity checkout. To inspect a display helper declared as `public static string Pressed(bool active) => active ? "true" : "false";` on a public static class named App, build its implementation in Release mode and run this from products/Purity.

```sh
dotnet run --project tools/CheckBody -c Release -- /path/to/Display.dll App Pressed
```

Supply the full type name including any namespace. To check the same bytes again, pass the reported SHA-256 as the fourth argument. A changed file yields `digest-mismatch` before method inspection. This tool reads metadata and IL from a single snapshot and never loads the target as code. Use only valid, trusted compiler output up to 64 MiB. The metadata reader does not make arbitrary files safe.

- Exit 0 reports `within-subset` for that file and method. This checks the emitted instructions for a small subset of effect-free calculations. A digest identifies bytes and says nothing about the publisher or the implementation loaded at runtime.
- Exit 1 leaves the method unverified. The JSON result identifies the rejected stage, such as `signature`, `initializer`, `reference` or `operation`. Obtain the implementation file or inspect the actual source. A rejection alone does not establish an effect.
- Exit 2 reports usage or file errors on stderr.

Only one public static method of that name on a top-level public static class is eligible. Value parameters and the result may be bool, int, uint, long, ulong or string. The checker follows forward branches, checking stack shapes, arguments, literals, returns and a few unchecked integer operations. No generics, native code, synchronized methods, locals, exception regions, field access, allocations in the method body, checked arithmetic, division or loops. Each method is limited to 16 parameters, 32 stack slots and a 4 KiB body.

A direct static call can target another ordinary method on the same class in the same image. For example, `public static int Total(int n) => Double(n);` can use `static int Double(int n) => n * 2;`. The checker follows each exact method token, including overloaded helpers. Each helper must be public, internal or private and have no method attributes beyond the required metadata flags. The checker rejects a helper that reads the clock. It follows at most eight nested calls and 32 calls overall, counting repeated paths. Other calls, including calls to a different type, are excluded.

A module initializer always stops the check. For type initialization the one supported nonempty case is an implicit allocation of a sealed, private, fieldless nested class into a private static readonly slot. The tool verifies the constructor and its exact call to `System.Object` on the supported .NET 10 and 11 framework identities. Reading the slot or invoking methods on the stored object remains outside the checked subset. Initialization timing and resource exhaustion are separate runtime concerns.

## Use an explicit assumption in the consumer

After reviewing the method and the implementation you plan to deploy, pass its independently checked SHA-256 as the fourth argument and append `--assume`. Replace the placeholder below with 64 hexadecimal digits.

```sh
dotnet run --project tools/CheckBody -c Release -- /path/to/Display.dll App Pressed REVIEWED_SHA256 --assume
```

On success the tool prints a SHA-256 comment and one assembly-level `AssumePure` declaration. Review both lines before placing them in a separate .cs file in the consumer. No file is modified. The tool emits no declaration on failure. It supports ASCII identifiers for this mode. Default inspection still prints JSON and never opts in.

A use of the trusted method reports PURE005. A reference assembly or a different module ID invalidates the declaration with PURE004 and the call can produce PURE003. Review a replacement DLL again before changing the declaration. The analyzer checks the signature and module ID. It does not check the digest in the comment, authenticate the module or check the deployed file. A copied ID could be misleading. Review deployment, assembly loading and resource failures separately.
