# Maintain the API reference

[日本語](README.ja.md) · [Publisher](../api.py) · [Build and correct releases](../operations.md)

Build from the repository root with the SDK selected by `global.json`. The site build creates a temporary consumer project, resolves the selected references with MSBuild and reads the assemblies with Roslyn. This works for the desktop packages on Linux without executing Windows controls. A development build uses project references. A release build resolves exact NuGet versions, including package XML, and fails if a selected reference is missing.

1. Document the contract in the package XML comment. The publisher includes public types, nested types and declared public members. Property and event accessors stay with the member. Delegates include their call signature. Compiler-generated record helpers are omitted. Generated model methods and diagnostics have their own section in `api.py`.
2. Add missing messages to [translations.tsv](translations.tsv). Each row holds the original XML text with whitespace normalized, then a tab and its translation. The source column can be English or Japanese. Shared phrases are translated once. [supplement.tsv](supplement.tsv) gives the member XML ID without its prefix, English and Japanese where no summary exists, such as positional record properties.
3. For a documentation-only correction in a published version, leave the original lookup key in place and use an optional third column in the translation table for corrected source text. Apply the [correction procedure](../operations.md). For new development, edit the original XML comment and refresh the translation.
4. Run the tests and site build, then follow a search result through a signature link, switch languages and check the scope and example manually. An inventory check cannot judge the quality of the translation or whether a use case explains the API.

```sh
python website/reference/test_api.py -v
python website/build.py --output artifacts/website
python website/check.py --site artifacts/website
```

Use a method-family link such as `../api/structureschema-1/#member-compare` from a guide. The type path encodes generic arity. Individual overloads have an additional stable suffix derived from the XML ID. Avoid linking by display order.
