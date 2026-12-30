// Smoke test for the offline filters, result counts, paging and case text.
const fs = require('node:fs'), vm = require('node:vm'), assert = require('node:assert/strict')
class Element {
    children = []
    value = ''
    append(...items) { this.children.push(...items) }
    replaceChildren(...items) { this.value = ''; this.children = items }
    setAttribute(k, v) { this[k] = v }
}
const html = fs.readFileSync(process.argv[2], 'utf8')
assert.doesNotMatch(html, /<(script|iframe|img)[^>]+src\s*=/i)
const items = Object.fromEntries([...html.matchAll(/ id="([a-z]+)"/g)].map(m => [m[1],new Element()]))
items.tabs.children = [new Element(),new Element(),new Element()]
items.data.textContent = html.match(/<script type="application\/json" id="data">([\s\S]*?)<\/script>/)[1]
const inputs = JSON.parse(items.data.textContent)
assert.equal(inputs[0].length,128)
assert.equal(inputs[2].length,1570)
assert(inputs[1].length >= 1972)
const document = { getElementById: id => items[id], createElement: () => new Element() }
vm.runInNewContext(html.match(/<script>\s*([\s\S]*?)<\/script>/)[1], {document, Option: Element})
function change(id,value) {
    items[id].value=value
    items[id].oninput()
}
for (let n=0; n<3; n++) {
    items.tabs.children[n].onclick()
    assert.equal(items.rows.children.length,12)
    assert(items.prev.disabled)
    assert(items.count.textContent.includes(inputs[n].length+' 件'))
    items.next.onclick()
    assert(items.count.textContent.startsWith('13–24'))
    items.prev.onclick()
    assert(items.count.textContent.startsWith('1–12'))
    change('find','not an identifier 0008924')
    assert.equal(items.rows.children.length,0)
    assert(items.next.disabled)
    change('find','')
    items.changes.checked=true
    items.changes.oninput()
    assert(items.rows.children.length>0)
}
items.tabs.children[0].onclick()
change('category','純粋')
assert(items.count.textContent.includes('/ 46 件'))
change('find','short-false')
assert.equal(items.rows.children.length,1)
items.tabs.children[2].onclick()
change('outcome','different')
assert(items.count.textContent.includes('/ 282 件'))
console.log("PASS offline tables", inputs.map(rows=>rows.length))
