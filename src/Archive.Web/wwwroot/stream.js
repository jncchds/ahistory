// Keeps a conversation where the reader left it while it grows at either end.
//
// Three things move a page under somebody: older messages arriving above them, pictures taking up
// their room once loaded, and being sent somewhere on purpose. Each is settled right after layout
// and before anything is painted, so none of them is seen happening.

const near = 600;
const states = new WeakMap();

export function attach(box, page) {
  // hold: 'end', a message to stay on, or null once the reader is steering. anchor: the line at the
  // top of the screen and where it was, which is what "where the reader left it" means by then.
  const state = { page, hold: 'end', paging: false, anchor: null, height: 0 };
  states.set(box, state);

  // The box too: a list opening under it, or a phone's keyboard, makes it shorter.
  const sizes = new ResizeObserver(() => settle(box, state));
  sizes.observe(box.firstElementChild);
  sizes.observe(box);

  box.addEventListener('scroll', () => {
    // A page can arrive between the scrolling and this. Put back first: taking a new anchor now
    // would take a line that has just been put in above, and the reader would be moved to it.
    if (box.scrollHeight !== state.height) settle(box, state);
    state.anchor = firstVisible(box);
    if (atEnd(box) && box.dataset.newer !== 'true') state.hold = 'end';
    edge(box, state);
  }, { passive: true });

  for (const gesture of ['wheel', 'touchstart', 'pointerdown', 'keydown']) {
    box.addEventListener(gesture, () => {
      if (state.hold === null) return;
      state.hold = null;
      state.anchor = firstVisible(box);
    }, { passive: true });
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
  state.height = box.scrollHeight;

  if (state.hold === 'end') {
    box.scrollTop = box.scrollHeight;
  } else if (state.hold !== null) {
    const line = box.querySelector('[data-id="' + state.hold + '"]');
    if (line) line.scrollIntoView({ block: 'center' });
  } else if (state.anchor && state.anchor.line.isConnected) {
    box.scrollTop += state.anchor.line.getBoundingClientRect().top - state.anchor.top;
  }
}

async function edge(box, state) {
  if (state.paging || !box.isConnected) return;

  const below = box.scrollHeight - box.clientHeight - box.scrollTop;
  const wanted = box.scrollTop <= near && box.dataset.more === 'true' ? 'Older'
    : below <= near && box.dataset.newer === 'true' ? 'Newer' : null;
  if (!wanted) return;

  state.paging = true;
  const before = box.scrollHeight;

  try {
    await state.page.invokeMethodAsync(wanted);
    await new Promise(requestAnimationFrame);
    await new Promise(requestAnimationFrame);
  } catch {
    // The connection went away; whoever reconnects scrolls again.
  } finally {
    state.paging = false;
  }

  // A page can be shorter than the screen. Only when this one brought something, or a page that
  // failed would be asked for again without end.
  if (box.scrollHeight > before) edge(box, state);
}

// Lines are in order down the page, so this halves its way there: a long conversation holds
// thousands of them, and this runs on every scroll.
function firstVisible(box) {
  const top = box.getBoundingClientRect().top;
  const lines = box.querySelectorAll('[data-id]');
  let low = 0, high = lines.length;
  while (low < high) {
    const middle = (low + high) >> 1;
    if (lines[middle].getBoundingClientRect().bottom > top) high = middle; else low = middle + 1;
  }
  return low < lines.length ? { line: lines[low], top: lines[low].getBoundingClientRect().top } : null;
}

function atEnd(box) {
  return box.scrollHeight - box.clientHeight - box.scrollTop < 40;
}
