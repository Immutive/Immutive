import { read, write, start } from './database.mjs';

function request(db, message) {
    switch (message.operation) {
        case 'products':
            return db.selectValue(`SELECT json_group_array(json_object('Id',id,'Name',name,
                'Group',category,'Price',cents,'OnHand',stock) ORDER BY id)
                FROM products WHERE id >= ? AND id < ?`, [message.first, message.first + 4096]);
        case 'snapshot': return JSON.stringify(read(db));
        case 'current':
            return db.selectValue(`SELECT 1 FROM revision WHERE id=1 AND version=?
                AND (SELECT token FROM database_id WHERE id=1)=?`, [BigInt(message.version), message.token]) === 1;
        case 'write': return write(db, message);
        default: throw new Error('Unknown operation');
    }
}

await start('immutive-business-data-v1', request);
