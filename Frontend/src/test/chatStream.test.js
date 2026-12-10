import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';

vi.mock('../api/axios', () => ({
  default: {
    defaults: {
      baseURL: 'https://api.example.test/api',
    },
  },
}));

import { streamRagAsk } from '../api/chatStream';

function createSseStream(chunks) {
  const encoder = new TextEncoder();
  return new ReadableStream({
    start(controller) {
      for (const chunk of chunks) {
        controller.enqueue(encoder.encode(chunk));
      }
      controller.close();
    },
  });
}

describe('streamRagAsk SSE client', () => {
  const originalFetch = globalThis.fetch;

  beforeEach(() => {
    vi.clearAllMocks();
  });

  afterEach(() => {
    globalThis.fetch = originalFetch;
  });

  it('parses chunked SSE meta, token, and done events across boundaries', async () => {
    globalThis.fetch = vi.fn().mockResolvedValueOnce(
      new Response(
        createSseStream([
          'event: meta\ndata: {"sources":["Guide.pdf (Page 1)"]}\n\nevent: tok',
          'en\ndata: {"delta":"Hel","provider":"groq"}\n\n',
          'event: token\ndata: {"delta":"lo!","provider":"groq"}\n\n',
          'event: done\ndata: {"sources":["Guide.pdf (Page 1)"],"tokensUsed":25,"provider":"groq"}\n\n',
        ]),
        {
          status: 200,
          headers: { 'Content-Type': 'text/event-stream' },
        }
      )
    );

    const onMeta = vi.fn();
    const tokens = [];
    const onDone = vi.fn();

    const result = await streamRagAsk('How do I vote?', {
      onMeta,
      onToken: (t) => tokens.push(t.delta),
      onDone,
    });

    expect(globalThis.fetch).toHaveBeenCalledWith(
      'https://api.example.test/api/Chat/ask/stream',
      expect.objectContaining({
        method: 'POST',
        credentials: 'include',
        body: JSON.stringify({ question: 'How do I vote?' }),
      })
    );
    expect(onMeta).toHaveBeenCalledWith({ sources: ['Guide.pdf (Page 1)'] });
    expect(tokens).toEqual(['Hel', 'lo!']);
    expect(onDone).toHaveBeenCalledWith({
      sources: ['Guide.pdf (Page 1)'],
      tokensUsed: 25,
      provider: 'groq',
    });
    expect(result.provider).toBe('groq');
  });

  it('throws structured error with status and data on HTTP 429 response', async () => {
    globalThis.fetch = vi.fn().mockResolvedValueOnce(
      new Response(JSON.stringify({ detail: 'Rate limit reached.' }), {
        status: 429,
        headers: { 'Content-Type': 'application/problem+json' },
      })
    );

    await expect(streamRagAsk('Too fast')).rejects.toMatchObject({
      status: 429,
      data: { detail: 'Rate limit reached.' },
    });
  });

  it('throws on SSE error event mid-stream', async () => {
    globalThis.fetch = vi.fn().mockResolvedValueOnce(
      new Response(
        createSseStream(['event: error\ndata: {"message":"Stream failed"}\n\n']),
        {
          status: 200,
          headers: { 'Content-Type': 'text/event-stream' },
        }
      )
    );

    await expect(streamRagAsk('Oops')).rejects.toThrow('Stream failed');
  });
});
