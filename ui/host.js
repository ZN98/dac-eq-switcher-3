/* The connection to the app. The app sends its whole state whenever something changed; the page sends commands. */

const app = window.chrome.webview;
const waiting = new Map();
let lastId = 0;

/** Tells the app to do something. */
export const send = (command, values) => app.postMessage({ do: command, ...values });

/** The same, for commands with an answer. */
export const call = (command, values) =>
  new Promise((resolve, reject) => {
    waiting.set(++lastId, { resolve, reject });
    app.postMessage({ do: command, id: lastId, ...values });
  });

export function listen(onState, others) {
  app.addEventListener('message', ({ data }) => {
    if (data.t === 'state') return onState(data);
    if (others[data.t]) return others[data.t](data);
    const { resolve, reject } = waiting.get(data.re);
    waiting.delete(data.re);
    if (data.error) reject(new Error(data.error));
    else resolve(data.is);
  });
}

const SAVE_PAUSE_MS = 40;

/** Stores something with save, one after the other. Changes meanwhile wait and are stored together. */
export function saver(save) {
  let pending = null;
  let running = null;
  async function run() {
    try {
      while (pending) {
        const now = pending;
        pending = null;
        await save(now);
        await new Promise((done) => setTimeout(done, SAVE_PAUSE_MS));
      }
    } finally {
      running = null;
    }
  }
  return {
    store(what) {
      pending = what;
      running ??= run();
    },
    stored: () => running,
  };
}
