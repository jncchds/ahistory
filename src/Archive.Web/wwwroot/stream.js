// Keeps a conversation where the reader left it while it grows at either end.
//
// Three things move a page under somebody: older messages arriving above them, pictures taking up
// their room once loaded, and being sent somewhere on purpose. Each is settled right after layout
// and before anything is painted, so none of them is seen happening.

const near = 600;
const states = new WeakMap();

export function attach(box, page) {
  const state = { page, hold: 'end', paging: false, anchor: null };
  states.set(box, state);

  // The box too: a list opening under it, or a phone's keyboard, makes it shorter.
  const sizes = new ResizeObserver(() => settle(box, state));
  sizes.observe(box.firstElementChild);
  sizes.observe(box);

  box.addEventListener('scroll', () => {
    if (state.paging) state.anchor = firstVisible(box);
    if (atEnd(box) && box.dataset.newer !== 'true') state.hold = 'end';
    edge(box, state);
  }, { passive: true });

  // From here on the reader is steering.
  for (const gesture of ['wheel', 'touchstart', 'pointerdown', 'keydown']) {
    box.addEventListener(gesture, () => { state.hold = null; }, { passive: true });
  }
}

// To one message, or to the newest when none is named.
export function show(box, message) {
  const state = states.get(box);
  if (!state) return;
  state.hold = message ?? 'end';
  settle(box, state);
  edge(box, state);
}

function settle(box, state) {
  if (state.paging && state.anchor && state.anchor.line.isConnected) {
    box.scrollTop += state.anchor.line.getBoundingClientRect().top - state.anchor.top;
  } else if (state.hold === 'end') {
    box.scrollTop = box.scrollHeight;
  } else if (state.hold !== null) {
    const line = box.querySelector('[data-id="' + state.hold + '"]');
    if (line) line.scrollIntoView({ block: 'center' });
  }
}

async function edge(box, state) {
  if (state.paging || !box.isConnected) return;

  const below = box.scrollHeight - box.clientHeight - box.scrollTop;
  const wanted = box.scrollTop <= near && box.dataset.more === 'true' ? 'Older'
    : below <= near && box.dataset.newer === 'true' ? 'Newer' : null;
  if (!wanted) return;

  state.paging = true;
  state.anchor = firstVisible(box);
  const before = box.scrollHeight;

  try {
    await state.page.invokeMethodAsync(wanted);
    await new Promise(requestAnimationFrame);
    await new Promise(requestAnimationFrame);
  } catch {
    // The connection went away; whoever reconnects scrolls again.
  } finally {
    state.paging = false;
    state.anchor = null;
  }

  // A page can be shorter than the screen. Only when this one brought something, or a page that
  // failed would be asked for again without end.
  if (box.scrollHeight > before) edge(box, state);
}

function firstVisible(box) {
  const top = box.getBoundingClientRect().top;
  for (const line of box.querySelectorAll('[data-id]')) {
    const at = line.getBoundingClientRect();
    if (at.bottom > top) return { line, top: at.top };
  }
  return null;
}

function atEnd(box) {
  return box.scrollHeight - box.clientHeight - box.scrollTop < 40;
}
