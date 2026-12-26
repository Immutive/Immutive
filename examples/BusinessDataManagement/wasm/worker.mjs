// Isolated storage probe, not included in the Server application.
import init from './sqlite/index.mjs';

function seed(db, products) {
    const insert = db.prepare('INSERT INTO products VALUES ($id, $name, $category, $price, $stock)');
    try {
        for (const [$id, $name, $category, $price, $stock] of products)
            insert.bind({ $id, $name, $category, $price, $stock }).stepReset();
    } finally {
        insert.finalize();
    }
}

function read(db) {
    return db.transaction(() => ({
        token: db.selectValue('SELECT token FROM database_id WHERE id=1'),
        version: db.selectValue('SELECT CAST(version AS TEXT) FROM revision WHERE id=1'),
        products: db.selectValue('SELECT count(*) FROM products'),
        totals: db.selectArray('SELECT sum(cents), sum(stock) FROM products'),
        orders: db.selectArrays('SELECT CAST(id AS TEXT), data FROM orders ORDER BY id')
    }));
}

function write(db, { token, version, id, data }) {
    // Keep 64-bit identifiers out of JavaScript Number. Abort the entire write on a missing delete.
    if (BigInt(version) === 9223372036854775807n) return 'exhausted';
    return db.transaction('IMMEDIATE', () => {
        db.exec({ sql: 'UPDATE revision SET version=version+1 WHERE id=1 AND version=$expected ' +
            'AND (SELECT token FROM database_id WHERE id=1)=$token',
            bind: { $expected: BigInt(version), $token: token } });
        if (db.changes() !== 1) return 'stale';
        const bind = { $id: BigInt(id) };
        if (data === null) db.exec({ sql: 'DELETE FROM orders WHERE id=$id', bind });
        else db.exec({ sql: 'INSERT OR REPLACE INTO orders VALUES ($id,$data)', bind: { ...bind, $data: data } });
        if (db.changes() !== 1) throw new Error('missing');
        return 'ok';
    });
}

function probe(db, pool, m) {
    switch (m.operation) {
        case 'read': return read(db);
        case 'write':
            try { return write(db, m); }
            catch (error) { if (error.message === 'missing') return 'missing'; throw error; }
        case 'abort':
            db.exec("CREATE TEMP TRIGGER reject BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT,'test'); END");
            try { return write(db, m); }
            catch (error) { if ((error.resultCode & 255) === 19) return 'abort'; throw error; }
            finally { db.exec('DROP TRIGGER reject'); }
        case 'full': {
            const limit = db.selectValue('PRAGMA max_page_count');
            db.exec('PRAGMA max_page_count=' + db.selectValue('PRAGMA page_count'));
            try { return write(db, { ...m, data: 'X'.repeat(1024 * 1024) }); }
            catch (error) { if (error.resultCode === 13) return 'full'; throw error; }
            finally { db.exec('PRAGMA max_page_count=' + limit); }
        }
        case 'export': {
            const bytes = pool.exportFile('/orders.db');
            let data = '';
            for (let i = 0; i < bytes.length; i += 16384)
                data += String.fromCharCode(...bytes.subarray(i, i + 16384));
            return btoa(data);
        }
        default: throw new Error('Unknown operation');
    }
}

async function run() {
    const sqlite = await init();
    const pool = await sqlite.installOpfsSAHPoolVfs({ directory: 'immutive-orders-probe-v1' });
    const fresh = !pool.getFileNames().includes('/orders.db');
    const bind = location.search === '?bind';
    if (fresh && !bind) {
        const image = await fetch('./catalogue.db');
        if (!image.ok) throw new Error('Missing initial catalogue');
        pool.importDb('/orders.db', new Uint8Array(await image.arrayBuffer()));
    }
    const db = new pool.OpfsSAHPoolDb('/orders.db', 'c');
    const schema = await fetch('./schema.sql');
    if (!schema.ok) throw new Error('Schema unavailable');
    db.exec(await schema.text());
    if (bind && db.selectValue('SELECT count(*) FROM products') === 0 &&
        db.selectValue('SELECT version FROM revision WHERE id=1') === 0 &&
        db.selectValue('SELECT count(*) FROM orders') === 0) {
        const response = await fetch('./products.json');
        if (!response.ok) throw new Error('Catalogue unavailable');
        const rows = await response.json();
        if (rows.length !== 100000) throw new Error('Incomplete catalogue');
        db.transaction(() => seed(db, rows));
    }
    if (db.selectValue('SELECT count(*) FROM products') !== 100000) throw new Error('Invalid catalogue');
    self.onmessage = ({ data: { id, message } }) => {
        try { postMessage({ id, result: probe(db, pool, message) }); }
        catch (error) { postMessage({ id, error: error.message }); }
    };
    postMessage({ state: 'ready' });
    // The lock and SQLite handles belong to this worker for its entire lifetime.
    return new Promise(() => {});
}

try {
    // A replaced worker may be releasing the lock during reload. Only bound queue time.
    await navigator.locks.request('immutive-orders-probe-v1', { signal: AbortSignal.timeout(1200) }, run);
} catch (error) {
    postMessage({ state: error.name === 'TimeoutError' ? 'busy' : 'unavailable' });
    close();
}
