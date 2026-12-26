import init from './sqlite/index.mjs';

export function read(db) {
    return db.transaction(() => ({
        token: db.selectValue('SELECT token FROM database_id WHERE id=1'),
        version: db.selectValue('SELECT CAST(version AS TEXT) FROM revision WHERE id=1'),
        orders: db.selectArrays('SELECT CAST(id AS TEXT), data FROM orders ORDER BY id')
    }));
}

export function write(db, { token, version, id, data }) {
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

async function run(directory, request, populate) {
    const sqlite = await init();
    const pool = await sqlite.installOpfsSAHPoolVfs({ directory });
    const fresh = !pool.getFileNames().includes('/orders.db');
    const bind = Boolean(populate);
    if (fresh && !bind) {
        const image = await fetch('./catalogue.db');
        if (!image.ok) throw new Error('Missing initial catalogue');
        pool.importDb('/orders.db', new Uint8Array(await image.arrayBuffer()));
    }
    const db = new pool.OpfsSAHPoolDb('/orders.db', 'c');
    const schema = await fetch('./schema.sql');
    if (!schema.ok) throw new Error('Schema unavailable');
    db.exec(await schema.text());
    if (populate) await populate(db);
    if (db.selectValue('SELECT count(*) FROM products') !== 100000) throw new Error('Invalid catalogue');
    self.onmessage = ({ data: { id, message } }) => {
        try { postMessage({ id, result: request(db, message, pool) }); }
        catch (error) { postMessage({ id, error: error.message }); }
    };
    postMessage({ state: 'ready' });
    // The lock and SQLite handles belong to this worker for its entire lifetime.
    return new Promise(() => {});
}

export async function start(directory, request, populate) {
    try {
        // Only bound queue time. Initial import can take longer on a slow connection.
        await navigator.locks.request(directory, { signal: AbortSignal.timeout(1200) },
            () => run(directory, request, populate));
    } catch (error) {
        postMessage({ state: error.name === 'TimeoutError' ? 'busy' : 'unavailable' });
        close();
    }
}
