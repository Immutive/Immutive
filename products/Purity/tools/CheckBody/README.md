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

Only one public static method of that name on a top-level public static class is eligible. No generics, type or module initializers, native code, synchronized methods, locals or exception regions. Value parameters and result may be bool, int, uint, long, ulong or string. The checker follows forward branches, checking stack shapes, arguments, literals, returns and a few unchecked integer operations. Calls, fields, allocations, checked arithmetic, division and loops are excluded. Limits are 16 parameters, 32 stack slots and a 4 KiB body.

This is an independent checkout tool. It does not change the analyzer, sign a contract or justify suppressing PURE003. Review deployment, assembly loading and resource failures separately.
