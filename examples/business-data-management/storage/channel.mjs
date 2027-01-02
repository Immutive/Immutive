// The worker and storage lock live as long as the page, including while the tab is hidden.
export function connect(url) {
    const worker = new Worker(url, { type: 'module' });
    let opened;
    const ready = new Promise(resolve => { opened = resolve; });
    const pending = new Map();
    let id = 0, stopped = false;

    function stop() {
        stopped = true;
        worker.terminate();
        opened('unavailable');
        for (const { reject } of pending.values()) reject(new Error('Storage worker stopped'));
        pending.clear();
    }

    worker.onerror = worker.onmessageerror = stop;
    worker.onmessage = ({ data }) => {
        if (data.state) return opened(data.state);
        const operation = pending.get(data.id);
        if (!operation) return;
        pending.delete(data.id);
        if (data.error) operation.reject(new Error(data.error));
        else operation.resolve(data.result);
    };
    function request(message) {
        return new Promise((resolve, reject) => {
            if (stopped) throw new Error('Storage unavailable');
            worker.postMessage({ id: ++id, message });
            pending.set(id, { resolve, reject });
        });
    }

    // Do not leave a background page holding the storage lock in the back-forward cache.
    window.addEventListener('pagehide', stop);
    window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });
    return { ready, request, stop };
}
