const output = document.querySelector('output');
const labels = {
    ready: 'Orders are stored in this browser.',
    busy: 'Orders are already open in another tab. Close it and reload.',
    unavailable: 'Cannot open local storage. Check permissions and reload.'
};
const worker = new Worker(location.search === '?bind' ? './worker.mjs?bind' : './worker.mjs', { type: 'module' });
const pending = new Map();
let id = 0;

function status(state) {
    output.textContent = labels[state];
    output.dataset.state = state;
}

worker.onerror = () => {
    status('unavailable');
    for (const { reject } of pending.values()) reject(new Error('Storage worker stopped'));
    pending.clear();
    worker.terminate();
};
worker.onmessage = ({ data }) => {
    if (data.state) return status(data.state);
    const operation = pending.get(data.id);
    pending.delete(data.id);
    if (data.error) operation.reject(new Error(data.error));
    else operation.resolve(data.result);
};

window.request = message => new Promise((resolve, reject) => {
    if (output.dataset.state !== 'ready') throw new Error('Storage unavailable');
    pending.set(++id, { resolve, reject });
    worker.postMessage({ id, message });
});

// Do not leave a background page holding the storage lock in the back-forward cache.
window.addEventListener('pagehide', () => worker.terminate());
window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });
