import { connect } from './channel.mjs';

const output = document.querySelector('output');
const labels = {
    ready: 'Orders are stored in this browser.',
    busy: 'Orders are already open in another tab. Close it and reload.',
    unavailable: 'Cannot open local storage. Check permissions and reload.'
};
const { ready, request } = connect(location.search === '?bind' ? './worker.mjs?bind' : './worker.mjs');
const state = await ready;
output.textContent = labels[state];
output.dataset.state = state;
if (state === 'ready') window.request = request;
