import { read, write, start } from './database.mjs';

function seed(db, products) {
    const insert = db.prepare('INSERT INTO products VALUES ($id, $name, $category, $price, $stock)');
    try {
        for (const [$id, $name, $category, $price, $stock] of products)
            insert.bind({ $id, $name, $category, $price, $stock }).stepReset();
    } finally {
        insert.finalize();
    }
}

function probe(db, m, pool) {
    switch (m.operation) {
        case 'read': return {
            ...read(db),
            products: db.selectValue('SELECT count(*) FROM products'),
            totals: db.selectArray('SELECT sum(cents), sum(stock) FROM products')
        };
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

async function populate(db) {
    if (db.selectValue('SELECT count(*) FROM products') === 0 &&
        db.selectValue('SELECT version FROM revision WHERE id=1') === 0 &&
        db.selectValue('SELECT count(*) FROM orders') === 0) {
        const response = await fetch('./products.json');
        if (!response.ok) throw new Error('Catalogue unavailable');
        const rows = await response.json();
        if (rows.length !== 100000) throw new Error('Incomplete catalogue');
        db.transaction(() => seed(db, rows));
    }
}

await start('immutive-orders-probe-v1', probe, location.search === '?bind' ? populate : undefined);
