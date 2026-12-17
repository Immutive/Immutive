"""Compact, language-local search data derived from verified public examples."""


def search_index(guides, cases, workflows, signatures):
    items = [(f"{n:02}", item) for n, item in enumerate(cases, 1)]
    items.extend((task["Key"], task) for task in workflows)
    examples = {key: [item["Title"], item["Input"] + " · " + item["Hint"]] for key, item in items}

    # Use the first Playground link from each verified signature. Prefer a live example when available.
    # 公開 API 索引と同じ順序で、実例の先頭のリンクを使う。ブラウザーで動く例を優先する。
    api = []
    for signature, matches in signatures.values():
        if not matches or matches.keys() - examples.keys():
            raise ValueError(f"Missing Playground link for {signature}")
        api.append([signature.replace("Immutive.StructuralView.", ""), min(matches)])
    return {"guides": guides, "examples": examples, "api": sorted(api)}
