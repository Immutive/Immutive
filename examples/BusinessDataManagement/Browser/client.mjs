import { connect } from './channel.mjs';

// Keep the catalogue wire format in sync even when the previous worker is cached.
const worker = new URL('./worker.mjs', import.meta.url);
worker.search = new URL(import.meta.url).search;
const channel = connect(worker);
const utf8 = new TextEncoder();

export function stop() { channel.stop(); }
export function ready() { return channel.ready; }
export async function products(first) {
    return utf8.encode(await channel.request({ operation: 'products', first }));
}
export async function snapshot() {
    return utf8.encode(await channel.request({ operation: 'snapshot' }));
}
export function current(token, version) {
    return channel.request({ operation: 'current', token, version });
}
export async function write(token, version, id, data) {
    const status = await channel.request({ operation: 'write', token, version, id, data });
    if (status === 'stale') return false;
    if (status !== 'ok') throw new Error('Save failed');
    return true;
}
