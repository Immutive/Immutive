// Only estimate the destination size from the top-left cell. EditRange validates the TSV.
function extent(text) {
    let rows = 1, columns = 1, quoted = false, start = true;
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (quoted) {
            if (c === '"') {
                if (text[i + 1] === '"') i++;
                else quoted = false;
            }
        } else if (start && c === '"') quoted = true;
        else if (c === '\t') {
            if (rows === 1) columns++;
        } else if (c === '\r' || c === '\n') {
            if (c === '\r' && text[i + 1] === '\n') i++;
            if (i + 1 < text.length) rows++;
        }
        start = !quoted && (c === '\t' || c === '\r' || c === '\n');
    }
    return [rows, columns];
}

const instances = new WeakMap();

function scrollDelta(start, end, low, high) {
    if (high <= low || (start <= low && end >= high)) return 0;
    if (start < low) return Math.floor(start - low);
    if (end > high) return Math.ceil(end - high);
    return 0;
}

// Native focus can leave a cell behind the sticky header or pinned column.
// Measure this table's visible area before adjusting either scroll offset.
function revealCell(cell) {
    const viewport = cell.closest('.sv-scroll, .grid-scroll');
    if (!viewport) return;
    const horizontal = viewport.scrollWidth > viewport.clientWidth;
    const vertical = viewport.scrollHeight > viewport.clientHeight;
    if (!horizontal && !vertical) return;
    const frame = viewport.getBoundingClientRect();
    let top = frame.top + viewport.clientTop;
    const bottom = top + viewport.clientHeight;
    const header = vertical && cell.closest('table')?.tHead;
    if (header && getComputedStyle(header).position === 'sticky')
        top = Math.max(top, header.getBoundingClientRect().bottom);
    let left = frame.left + viewport.clientLeft;
    let right = left + viewport.clientWidth;
    const pinned = horizontal && cell.parentElement.querySelector(':scope > .sv-pinned');
    if (pinned && pinned.cellIndex < cell.cellIndex && getComputedStyle(pinned).position === 'sticky') {
        const width = pinned.getBoundingClientRect().width;
        if (getComputedStyle(pinned).direction === 'rtl') right -= width;
        else left += width;
    }
    const box = cell.getBoundingClientRect();
    const dx = horizontal ? scrollDelta(box.left, box.right, left, right) : 0;
    const dy = vertical ? scrollDelta(box.top, box.bottom, top, bottom) : 0;
    if (dx || dy) viewport.scrollBy(dx, dy);
}

export function attach(root, receiver) {
    instances.get(root)?.();
    const controller = new AbortController();
    const on = (name, listener) => root.addEventListener(name, listener, {signal: controller.signal});
    let current, drag;
    function clear() {
        if (!current) return;
        for (const cell of current.marked) cell.removeAttribute('data-sv-selected');
        current.message.textContent = '';
        current = drag = null;
    }
    function rejectRange() {
        // Focus remains on the anchor input. Suppress the browser's native
        // single-cell paste until a new selection or edit replaces the range.
        drag = null;
        for (const cell of current.marked) cell.removeAttribute('data-sv-selected');
        current.marked = [];
        current.rejected = true;
        current.message.textContent = current.grid.dataset.denied;
    }
    const observer = new MutationObserver(() => {
        if (current && (!current.grid.isConnected || current.grid.dataset.svGrid !== current.token)) clear();
    });
    observer.observe(root, {subtree: true, childList: true, attributes: true, attributeFilter: ['data-sv-grid']});
    instances.set(root, () => { clear(); observer.disconnect(); controller.abort(); });

    function select(cell, extend) {
        const grid = cell.closest('[data-sv-grid]');
        if (!grid || !root.contains(grid)) return;
        if (extend && current && current.grid !== grid) return rejectRange();
        if (!extend || !current || current.rejected || current.token !== grid.dataset.svGrid) {
            clear();
            // A child table has its own coordinates, permissions and render token.
            const rows = [...grid.querySelectorAll('tbody > tr')]
                .filter(row => row.closest('[data-sv-grid]') === grid)
                .map(row => [...row.querySelectorAll(':scope > td[data-sv-cell]')]).filter(row => row.length);
            current = {grid, rows, token: grid.dataset.svGrid, marked: [], message: grid.querySelector('.sv-selection')};
        }
        const s = current;
        const row = s.rows.findIndex(line => line.includes(cell));
        if (row < 0) return;
        const col = s.rows[row].indexOf(cell);
        s.anchor ??= [row, col];
        s.end = [row, col];
        const [r, c] = s.anchor;
        const top = Math.min(r, row), bottom = Math.max(r, row);
        const left = Math.min(c, col), right = Math.max(c, col);
        s.rect = [top, left, bottom, right];
        for (const item of s.marked) item.removeAttribute('data-sv-selected');
        s.marked = [];
        for (let i = top; i <= bottom; i++) {
            for (let j = left; j <= right; j++) {
                const item = s.rows[i][j];
                item.dataset.svSelected = i === r && j === c ? 'anchor' : 'range';
                s.marked.push(item);
            }
        }
        s.message.textContent = (bottom - top + 1) + ' × ' + (right - left + 1);
    }

    function cellAt(element) {
        const cell = element?.closest('td[data-sv-cell]');
        // Paging and manual clipboard controls are inside the parent cell too.
        return cell && element.closest('.sv-subtable') === cell.closest('.sv-subtable') ? cell : null;
    }
    const target = e => cellAt(e.target);
    // A change on blur can insert errors above the button between down and up.
    // Let a real click commit the input before Blazor closes the detail.
    // 入力確定によるエラー表示で、押下中に閉じるボタンが移動するのを防ぐ。
    const closing = e => e.target.matches('button.sv-close-group') &&
        e.target.closest('.sv-group-detail')?.contains(document.activeElement);
    on('mousedown', e => { if (e.button === 0 && closing(e)) e.preventDefault(); });
    on('click', e => { if (closing(e)) e.target.focus({preventScroll: true}); });
    on('pointerdown', e => {
        const cell = target(e);
        if (!cell || e.target.closest('button,summary,select,input[type=checkbox],label')) return clear();
        if (e.button !== 0) return;
        if (e.shiftKey) e.preventDefault();
        select(cell, e.shiftKey);
        if (!current || current.rejected) return;
        if (!e.target.matches('input') || e.shiftKey) cell.focus({preventScroll:true});
        if (e.pointerType !== 'touch') drag = {id:e.pointerId, cell};
    });
    on('pointermove', e => {
        if (!drag || e.pointerId !== drag.id) return;
        if (!(e.buttons & 1)) { drag = null; return; }
        const cell = cellAt(document.elementFromPoint(e.clientX, e.clientY));
        if (!cell || cell === drag.cell) return;
        if (cell.closest('[data-sv-grid]') !== current.grid) return rejectRange();
        drag.cell = cell;
        select(cell, true);
        window.getSelection()?.removeAllRanges();
        cell.focus({preventScroll:true});
    });
    on('pointerup', () => { drag = null; });
    on('pointercancel', clear);
    // While typing, preserve native text editing including IME and partial text selection.
    on('input', e => { if (target(e)) clear(); });
    on('focusin', e => {
        const cell = target(e);
        if (!cell || e.target.closest('button,summary')) return clear();
        if (!current?.marked.includes(cell) || e.target.matches('input') && !drag) select(cell, false);
    });
    on('focusout', e => { if (!current?.grid.contains(e.relatedTarget)) clear(); });
    on('keydown', e => {
        const cell = target(e);
        if (e.isComposing) return;
        if (e.key === 'Escape') {
            clear();
            e.target.closest('.sv-subtable')?.parentElement.querySelector(':scope > .sv-table-cell')?.click();
            return;
        }
        if (!cell) return;
        const delta = {ArrowDown:[1,0], ArrowUp:[-1,0], ArrowLeft:[0,-1], ArrowRight:[0,1]}[e.key];
        if (!delta || (!e.shiftKey && cell !== e.target)) return;
        if (!current || current.rejected) select(cell, false);
        const [r,c] = current.end;
        const next = current.rows[r+delta[0]]?.[c+delta[1]];
        e.preventDefault();
        if (next) {
            select(next, e.shiftKey);
            next.focus();
            revealCell(next);
        }
    });
    async function transfer(e) {
        const s = current;
        if (s?.rejected) { e.preventDefault(); return; }
        if (!s || !s.marked.includes(target(e))) return;
        if (s.marked.length === 1 && e.target.matches('input') &&
            e.target.selectionStart !== e.target.selectionEnd && e.type === 'copy') return;
        const copying = e.type === 'copy';
        e.preventDefault();
        if (s.token !== s.grid.dataset.svGrid) return clear();
        const text = copying ? null : e.clipboardData.getData('text/plain');
        const bounds = [...s.rect];
        if (!copying) {
            const [height, width] = extent(text);
            bounds[2] = bounds[0] + height - 1;
            bounds[3] = bounds[1] + width - 1;
        }
        try {
            const result = await receiver.invokeMethodAsync('Transfer', Number(s.token), ...bounds, text);
            if (result == null) { s.message.textContent = s.grid.dataset.denied; return; }
            if (copying && current === s && s.token === s.grid.dataset.svGrid) {
                await navigator.clipboard.writeText(result);
                if (current === s) s.message.textContent = s.grid.dataset.copied;
            }
        } catch { if (current === s) s.message.textContent = s.grid.dataset.denied; }
    }
    on('copy', transfer);
    on('paste', transfer);
}
