import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';

vi.mock('../api/axios', () => ({
  default: {
    post: vi.fn(),
  },
}));

vi.mock('../api/chatStream', () => ({
  streamRagAsk: vi.fn(),
}));

import { streamRagAsk } from '../api/chatStream';
import ChatDialog from '../components/chat/ChatDialog';

describe('ChatDialog Flow', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('does not render when isOpen is false', () => {
    render(<ChatDialog isOpen={false} onClose={vi.fn()} />);
    expect(screen.queryByRole('dialog', { name: /Foodie Companion Chat/i })).not.toBeInTheDocument();
  });

  it('renders greeting message and streams App Guide SSE tokens into markdown', async () => {
    streamRagAsk.mockImplementationOnce(async (_question, { onMeta, onToken, onDone }) => {
      onMeta?.({ sources: ['KymWants_User_Guide_v3.pdf (Page 2)'] });
      onToken?.({ delta: 'Try some **Matcha ', provider: 'gemini' });
      onToken?.({ delta: 'Crepes** or _Takoyaki_!', provider: 'gemini' });
      onDone?.({
        sources: ['KymWants_User_Guide_v3.pdf (Page 2)'],
        tokensUsed: 44,
        provider: 'gemini',
      });
    });

    render(<ChatDialog isOpen={true} onClose={vi.fn()} />);

    expect(screen.getByText(/Craving something sweet, savory/i)).toBeInTheDocument();

    const input = screen.getByPlaceholderText(/Ask for dinner or snack ideas/i);
    const sendBtn = screen.getByRole('button', { name: /Send message/i });

    fireEvent.change(input, { target: { value: 'What should I eat?' } });
    fireEvent.click(sendBtn);

    // User message should appear immediately and input should clear
    expect(screen.getByText('What should I eat?')).toBeInTheDocument();
    expect(input.value).toBe('');

    expect(streamRagAsk).toHaveBeenCalledWith(
      'What should I eat?',
      expect.objectContaining({
        signal: expect.any(AbortSignal),
      })
    );

    // Streamed AI markdown + sources should be rendered
    await waitFor(() => {
      expect(screen.getByText('Matcha Crepes')).toBeInTheDocument();
      expect(screen.getByText(/Sources: KymWants_User_Guide_v3\.pdf/i)).toBeInTheDocument();
    });
  });

  it('handles 429 rate limit error from SSE endpoint by locking input', async () => {
    const rateLimitError = new Error('Rate limit reached! Try again later.');
    rateLimitError.status = 429;
    rateLimitError.data = { detail: 'Rate limit reached! Try again later.' };
    streamRagAsk.mockRejectedValueOnce(rateLimitError);

    render(<ChatDialog isOpen={true} onClose={vi.fn()} />);

    const input = screen.getByPlaceholderText(/Ask for dinner or snack ideas/i);
    const sendBtn = screen.getByRole('button', { name: /Send message/i });

    fireEvent.change(input, { target: { value: 'Spam question' } });
    fireEvent.click(sendBtn);

    await waitFor(() => {
      expect(screen.getByText('Rate limit reached! Try again later.')).toBeInTheDocument();
    });

    // Input should be disabled with rate limit placeholder
    expect(input).toBeDisabled();
    expect(screen.getByPlaceholderText(/Daily limit reached/i)).toBeInTheDocument();
  });

  it('triggers onClose when Escape key is pressed or Close button clicked', () => {
    const handleClose = vi.fn();
    render(<ChatDialog isOpen={true} onClose={handleClose} />);

    // Press Escape
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(handleClose).toHaveBeenCalledTimes(1);

    // Click close button
    const closeBtn = screen.getByRole('button', { name: /Close chat/i });
    fireEvent.click(closeBtn);
    expect(handleClose).toHaveBeenCalledTimes(2);
  });
});
