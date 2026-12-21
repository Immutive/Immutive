"use strict";

// Only switch between compiled C# outputs. The order, key and prices come from the same build.
// 画面では C# で検証済みの結果を切り替える。注文、キー、金額は同じビルドから取得する。
const tour = one("#tour");
const addLine = one("#add-line");
const extend = one("#extend");
const feePolicy = one("#fee-policy");
const format = one("#tour-format");
const report = one("#tour-report");

function showComparison() {
    const shipping = feePolicy.value !== "0";
    const more = extend.checked;
    const choice = one("#report-" + (more ? "extended" : "base") + feePolicy.value);
    one("#extra-line").hidden = !addLine.checked;
    one("#pricing").hidden = one("#with-subtotal").hidden = !more;
    one("#with-fee").hidden = !shipping;
    for (const fee of all(".fee", tour)) fee.classList.toggle("chosen", shipping);
    const {count, hidden} = choice.dataset;
    const changes = count === "1" ? "1 change" : count + " changes";
    one("#tour-count").textContent = t(changes + " · " + hidden + " hidden",
        "変更 " + count + " 件 · 非表示 " + hidden + " 件");
    const content = one('[data-format="' + format.value + '"]', choice.content);
    report.replaceChildren(content.cloneNode(true));
    if (content.tagName === "PRE") addCopyButton(report.firstElementChild);
}

tour.addEventListener("change", showComparison);
window.addEventListener("pageshow", showComparison);
showComparison();
tour.nextElementSibling.hidden = true;
tour.hidden = false;
