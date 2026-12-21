# Releasing ValueCollections

The [Japanese release procedure](../ja/releasing.md) covers release requests, recovery and public-feed verification.

`Immutive.ValueCollections` ships its analyzer in the same package and has its own version. The product definition in `eng/products.json` lists the package ID and tag prefix. Only `Directory.Build.props` defines the version. Staging and verification reject extra packages, a changed prefix or a second version source.

For trial use, download the CI `release-candidate` artifact, verify the checksums and restore from an isolated local NuGet source. GitHub Packages is optional for sharing release candidates across environments. Check approval, access, available storage and retention before distribution. CI does not push to this registry. NuGet.org publication requires separate approval.
