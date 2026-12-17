"""Shared vector symbols for the static pages."""

SHAPES = {
    "screen": "M4 4h16q2 0 2 2v9q0 2-2 2H4q-2 0-2-2V6q0-2 2-2ZM12 17v4m-5 0h10",
    "report": "M5 2h9l5 5v15H5ZM14 2v6h5M9 12h6m-6 4h6",
    "history": "M3 11a9 9 0 1 1 2 7M3 5v6h6m3-4v5l3 2",
    "arrow": "M4 12h16m-6-6 6 6-6 6",
    "back": "M20 12H4m6-6-6 6 6 6",
    "out": "M6 18 18 6M7 6h11v11",
    "book": "M12 6Q8 3 2 5v14q6-2 10 1 4-3 10-1V5q-6-2-10 1v14",
    "search": "M17 10.5a6.9 6.9 0 1 1-13.8 0 6.9 6.9 0 1 1 13.8 0ZM15.4 15.5l5 5",
    "menu": "M3 6h18M3 12h18M3 18h18",
    "close": "M5 5l14 14M5 19 19 5",
    "play": "M7 4.9q0-1.5 1.4-.65l11 6.9q1.4.85 0 1.7l-11 6.9Q7 20.6 7 19.1Z",
    "globe": "M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M3 12h18M12 3q-8 9 0 18 8-9 0-18",
    "code": "m7 7-5 5 5 5m10-10 5 5-5 5M14 4l-4 16",
    "layers": "M2 7.5 12 2l10 5.5L12 13ZM2 12l10 5.5L22 12M2 16.5 12 22l10-5.5",
    "check": "M4 12l5 5 11-11",
    "copy": "M9 9h12v12H9zM15 6V3H3v12h3",
    "tree": "M9 2h6v6H9zM2 16h6v6H2zM16 16h6v6h-6zM12 8v4m-7 4v-4h14v4",
    "table": "M3 4h18v16H3zM3 10h18M3 15h18M11 10v10",
    "markdown": "M1 5h22v14H1zM5 15V9l3 3 3-3v6m6-6v6m-2.6-2.5L17 15l2.6-2.5",
    "branch": "M5 5v13m0-6h7q6 0 6-6M8 19a3 3 0 1 1-6 0 3 3 0 0 1 6 0Zm13-15a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z",
}


def icon(name):
    if name == "github":
        return ('<svg viewBox="0 0 24 24" class="icon" fill="currentColor" aria-hidden="true">'
                '<path d="M12 .7a11.5 11.5 0 0 0-3.63 22.4c.58.1.79-.25.79-.55v-2.16c-3.2.7-3.87-1.36-3.87-1.36-.52-1.35-1.28-1.7-1.28-1.7-1.04-.71.08-.7.08-.7 1.16.08 1.77 1.19 1.77 1.19 1.03 1.75 2.69 1.24 3.35.95.1-.74.4-1.24.73-1.52-2.55-.3-5.24-1.28-5.24-5.72 0-1.27.45-2.3 1.18-3.11-.12-.29-.51-1.47.11-3.07 0 0 .97-.3 3.17 1.18a11 11 0 0 1 5.78 0c2.2-1.48 3.17-1.18 3.17-1.18.62 1.6.23 2.78.11 3.07a4.5 4.5 0 0 1 1.18 3.11c0 4.45-2.7 5.42-5.26 5.71.42.36.78 1.06.78 2.15v3.16c0 .3.21.66.8.55A11.5 11.5 0 0 0 12 .7Z"/></svg>')
    return ('<svg viewBox="0 0 24 24" class="icon" fill="none" stroke="currentColor" stroke-width="1.8" '
            f'stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="{SHAPES[name]}"/></svg>')
