export function download(language, title, headers, rows, operations) {
    const doc = document.implementation.createHTMLDocument(title);
    doc.documentElement.lang = language;
    const charset = doc.createElement("meta");
    charset.setAttribute("charset", "utf-8");
    doc.head.prepend(charset);
    function append(parent, tag, text) {
        const element = doc.createElement(tag);
        element.textContent = text;
        parent.append(element);
        return element;
    }
    append(doc.head, "style", `
        body { font: 1rem system-ui; margin: 2rem }
        table { border-collapse: collapse }
        th, td { border: 1px solid #999; padding: .5rem; text-align: start;
                 white-space: pre-wrap; overflow-wrap: anywhere }
    `);
    append(doc.body, "h1", title);
    const table = append(doc.body, "table", "");
    const heading = table.createTHead().insertRow();
    for (const label of headers) append(heading, "th", label).scope = "col";
    const body = table.createTBody();
    for (const [path, before, after] of rows) {
        const row = body.insertRow();
        append(row, "th", path).scope = "row";
        row.insertCell().textContent = before;
        row.insertCell().textContent = after;
    }
    for (const operation of operations) {
        const cell = body.insertRow().insertCell();
        cell.colSpan = headers.length;
        cell.textContent = operation;
    }

    const file = new Blob(["<!doctype html>", doc.documentElement.outerHTML], { type: "text/html;charset=utf-8" });
    const link = document.createElement("a");
    link.href = URL.createObjectURL(file);
    link.download = "draft-changes.html";
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 30000);
}
