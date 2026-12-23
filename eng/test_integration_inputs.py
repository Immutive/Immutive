import unittest

if __package__:
    from .integration_inputs import changed, required
else:
    from integration_inputs import changed, required


class Integration(unittest.TestCase):
    def test_large_diff(self):
        docs = ["M", "docs/routing.md"] * 360 + ["A", "README.ja.md", "M", "docs/pages-route.ja.md"]
        self.assertFalse(required(docs))
        for path in ["products/StructuralView/src/StructuralView/Schema.cs",
                     "products/ValueCollections/Directory.Build.targets",
                     "products/Immutability/README.md", "products/Immutability/README.ja.md", "eng/packages.py",
                     "eng/route.py", "eng/products.json", "portal/site.py", "x/unknown"]:
            self.assertTrue(required(docs + ["A", path]), path)

    def test_fallback(self):
        self.assertTrue(changed(None, "a" * 64))
        self.assertTrue(changed("0" * 64, "a" * 64))
        for pairs in [[], ["A"], ["D", "README.md"], ["T", "docs/routing.md"]]:
            self.assertTrue(required(pairs))


if __name__ == "__main__":
    unittest.main()
