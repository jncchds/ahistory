// Losing the connection. A phone drops it every time the screen goes dark, so this is ordinary.

const notice = document.getElementById('components-reconnect-modal');

notice.addEventListener('components-reconnect-state-changed', event => {
  // The server is there but has let go of this page: it restarted, or it was a long time. The
  // address says what was open, so loading it again goes back there.
  if (event.detail.state === 'rejected') location.reload();
});

document.getElementById('retry').addEventListener('click', retry);

document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible' && notice.classList.contains('components-reconnect-failed')) retry();
});

async function retry() {
  try {
    if (!await Blazor.reconnect()) location.reload();
  } catch {
    // Still not there. The notice stays up.
  }
}
