# Candidate checks

[日本語](candidate-quality.ja.md) · [Distribution](distribution.md) · [Invariants](../eng/quality/README.md) · [Actions](https://github.com/Immutive/StructuralView/actions/workflows/candidate.yml)

Open a successful run and match the commit and attempt. Download the `candidate-quality-<sha>` and `unpublished-candidate-<sha>` artifacts from that run. Extract them separately. Open `index.html` and select the package ID and version. The HTML and JSON for each package give the size, direct dependency requirements, target, scope, package digest, set digest and a link back to the run.

The seven-file candidate is built once. The six StructuralView records share the result of the Linux apps, Windows desktop and website matrix. Each stage checks the package set. The Invariants file is part of that set. Its [separate measurements](../eng/quality/README.md) belong to their own candidate. A matching version alone does not identify the same build.

## Verify

Use the source checkout of the tested commit. Put only the original seven nupkg files in `feed/` and the extracted reports in `reports/`. Read the set hash and commit from the pack job summary and the run and attempt numbers from Actions. Check the matrix outcome in Actions independently before supplying `success`. This offline command regenerates the report bytes and compares every file. It does not authenticate the workflow, execute tests or establish release eligibility.

```sh
python3 eng/release_quality.py verify feed reports \
  --sha256 "$DIGEST" --commit "$COMMIT" --result success --run "$RUN" --attempt "$ATTEMPT"
```

These records do not include per-test totals, line/branch coverage, performance limits or release verification. Retain the originals before artifact expiry if later verification is needed. Never attach candidate evidence to a rebuilt release.
