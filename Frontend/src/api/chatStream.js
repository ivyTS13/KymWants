import apiClient from './axios';

function resolveApiBaseUrl() {
  if (apiClient?.defaults?.baseURL) {
    return apiClient.defaults.baseURL.replace(/\/+$/, '');
  }
  if (import.meta.env.VITE_API_URL) {
    return `${import.meta.env.VITE_API_URL.replace(/\/+$/, '')}/api`;
  }
  return 'https://localhost:7037/api';
}

function parseSseBlock(rawBlock) {
  let eventName = 'message';
  const dataLines = [];

  for (const rawLine of rawBlock.split(/\r?\n/)) {
    if (!rawLine || rawLine.startsWith(':')) {
      continue;
    }

    const colonIndex = rawLine.indexOf(':');
    const field = colonIndex >= 0 ? rawLine.slice(0, colonIndex).trim() : rawLine.trim();
    const rawValue = colonIndex >= 0 ? rawLine.slice(colonIndex + 1) : '';
    const value = rawValue.startsWith(' ') ? rawValue.slice(1) : rawValue;

    if (field === 'event') {
      eventName = value;
    } else if (field === 'data') {
      dataLines.push(value);
    }
  }

  if (dataLines.length === 0) {
    return null;
  }

  const rawData = dataLines.join('\n');
  let parsed = rawData;
  try {
    parsed = JSON.parse(rawData);
  } catch {
    // Keep string payload if non-JSON
  }

  return { eventName, data: parsed };
}

/**
 * Streams an App Guide RAG answer via Server-Sent Events (POST /api/Chat/ask/stream).
 */
export async function streamRagAsk(question, { onMeta, onToken, onDone, signal } = {}) {
  const response = await fetch(`${resolveApiBaseUrl()}/Chat/ask/stream`, {
    method: 'POST',
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
      Accept: 'text/event-stream',
    },
    body: JSON.stringify({ question }),
    signal,
  });

  if (!response.ok) {
    let data = null;
    try {
      data = await response.json();
    } catch {
      // Response may not contain JSON
    }
    const err = new Error(
      data?.detail || data?.message || `Streaming request failed with status ${response.status}`
    );
    err.status = response.status;
    err.data = data;
    throw err;
  }

  if (!response.body || typeof response.body.getReader !== 'function') {
    throw new Error('Streaming response body is unavailable in this browser.');
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder('utf-8');
  let buffer = '';
  let donePayload = null;

  const dispatchBlock = (block) => {
    const parsed = parseSseBlock(block);
    if (!parsed) return;

    const { eventName, data } = parsed;
    if (eventName === 'error') {
      const streamErr = new Error(
        typeof data === 'object' && data?.message
          ? data.message
          : 'The assistant was interrupted. Please try again.'
      );
      streamErr.data = data;
      throw streamErr;
    }

    if (eventName === 'meta') {
      onMeta?.(data);
    } else if (eventName === 'token') {
      onToken?.(data);
    } else if (eventName === 'done') {
      donePayload = data;
      onDone?.(data);
    }
  };

  while (true) {
    const { value, done } = await reader.read();
    if (done) {
      break;
    }

    buffer += decoder.decode(value, { stream: true });
    const parts = buffer.split(/\r?\n\r?\n/);
    buffer = parts.pop() ?? '';

    for (const part of parts) {
      if (part.trim()) {
        dispatchBlock(part);
      }
    }
  }

  buffer += decoder.decode();
  if (buffer.trim()) {
    dispatchBlock(buffer);
  }

  return donePayload;
}
