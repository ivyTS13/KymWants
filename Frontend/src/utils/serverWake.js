const DIRECT_WAKE_TIMEOUT_MS = 45000;
let inFlightWakePromise = null;

/**
 * Sends a single-flight, no-cors wake-up ping directly to the backend /healthz
 * endpoint (bypassing the Cloudflare Worker proxy) when VITE_BACKEND_DIRECT_URL
 * is configured. Concurrent calls share the same in-flight request.
 */
export function wakeServerDirect() {
  const rawDirectUrl = import.meta.env.VITE_BACKEND_DIRECT_URL;
  const directUrl =
    typeof rawDirectUrl === 'string' ? rawDirectUrl.trim().replace(/\/+$/, '') : '';

  if (!directUrl) {
    return Promise.resolve();
  }

  if (inFlightWakePromise) {
    return inFlightWakePromise;
  }

  const controller = typeof AbortController === 'function' ? new AbortController() : null;
  const timeoutId = controller
    ? setTimeout(() => {
        controller.abort();
      }, DIRECT_WAKE_TIMEOUT_MS)
    : null;

  const fetchOptions = {
    mode: 'no-cors',
    cache: 'no-store',
    ...(controller ? { signal: controller.signal } : {}),
  };

  inFlightWakePromise = fetch(`${directUrl}/healthz`, fetchOptions)
    .catch(() => {
      // Swallow network/abort errors; retry loop handles recovery.
    })
    .finally(() => {
      if (timeoutId !== null) {
        clearTimeout(timeoutId);
      }
      inFlightWakePromise = null;
    });

  return inFlightWakePromise;
}
