import React, { useState, useRef, useEffect } from "react";
import ReactMarkdown from "react-markdown";
import remarkGfm from "remark-gfm";
import apiClient from "../../api/axios";
import { streamRagAsk } from "../../api/chatStream";
import useCollectionStore from "../../store/useCollectionStore";
import BobaLogo from "../BobaLogo";

const CHAT_MODES = [
  { id: "guide", label: "App Guide" },
  { id: "concierge", label: "Meal Concierge" },
  { id: "generate", label: "Build Menu" },
];

export default function ChatDialog({ isOpen, onClose }) {
  const setWheelDishes = useCollectionStore((state) => state.setWheelDishes);
  const saveQuickListAsCollection = useCollectionStore(
    (state) => state.saveQuickListAsCollection
  );

  const [mode, setMode] = useState("guide");
  const [messages, setMessages] = useState([
    {
      role: "ai",
      content:
        "Hello! Craving something sweet, savory, or need ideas for your next food collection? Ask me anything!",
    },
  ]);
  const [input, setInput] = useState("");
  const [isLoading, setIsLoading] = useState(false);
  const [isStreaming, setIsStreaming] = useState(false);
  const [isLimitReached, setIsLimitReached] = useState(false);
  const [savingIndex, setSavingIndex] = useState(null);

  const messagesEndRef = useRef(null);
  const abortControllerRef = useRef(null);

  useEffect(() => {
    messagesEndRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [messages, isOpen]);

  useEffect(() => {
    if (!isOpen) {
      abortControllerRef.current?.abort();
      abortControllerRef.current = null;
      return;
    }

    const handleKeyDown = (e) => {
      if (e.key === "Escape") {
        onClose?.();
      }
    };
    window.addEventListener("keydown", handleKeyDown);

    const originalOverflow = document.body.style.overflow;
    if (window.innerWidth < 640) {
      document.body.style.overflow = "hidden";
    }

    return () => {
      window.removeEventListener("keydown", handleKeyDown);
      document.body.style.overflow = originalOverflow;
      abortControllerRef.current?.abort();
      abortControllerRef.current = null;
    };
  }, [isOpen, onClose]);

  const handleLoadRecommendedToWheel = (dishes) => {
    if (!Array.isArray(dishes) || dishes.length === 0) return;
    setWheelDishes(dishes);
  };

  const handleSaveGeneratedCollection = async (idx, generated) => {
    if (!generated?.dishes?.length) return;
    setSavingIndex(idx);
    const result = await saveQuickListAsCollection(
      generated.collectionName,
      generated.dishes
    );
    setSavingIndex(null);

    setMessages((prev) =>
      prev.map((m, i) =>
        i === idx
          ? {
              ...m,
              savedSuccess: Boolean(result?.success),
              saveError: result?.success ? null : result?.error || "Save failed",
            }
          : m
      )
    );
  };

  const handleSendMessage = async (e) => {
    e.preventDefault();
    if (!input.trim() || isLoading || isStreaming || isLimitReached) return;

    const userMessage = input.trim();
    setMessages((prev) => [...prev, { role: "user", content: userMessage }]);
    setInput("");
    setIsLoading(true);

    try {
      if (mode === "concierge") {
        const response = await apiClient.post("/Chat/recommend", {
          prompt: userMessage,
        });
        setMessages((prev) => [
          ...prev,
          {
            role: "ai",
            content: response.data.answer,
            recommendedDishes: response.data.recommendedDishes || [],
          },
        ]);
      } else if (mode === "generate") {
        const response = await apiClient.post("/Chat/generate-collection", {
          prompt: userMessage,
          dishCount: 8,
        });
        const generated = response.data;
        const dishPreviewList = (generated.dishes || [])
          .map((d) => `- **${d.name}**`)
          .join("\n");
        setMessages((prev) => [
          ...prev,
          {
            role: "ai",
            content: `**${generated.collectionName}**\n\n${dishPreviewList}`,
            generatedCollection: generated,
          },
        ]);
      } else {
        abortControllerRef.current?.abort();
        const controller = new AbortController();
        abortControllerRef.current = controller;

        let streamMessageId = null;
        let pendingSources = [];

        const appendTokenToStreamMessage = (delta, provider) => {
          if (!delta) return;

          if (!streamMessageId) {
            streamMessageId = `stream-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
            setIsLoading(false);
            setIsStreaming(true);
            setMessages((prev) => [
              ...prev,
              {
                id: streamMessageId,
                role: "ai",
                content: delta,
                sources: pendingSources,
                provider: provider || null,
                isStreaming: true,
              },
            ]);
            return;
          }

          setMessages((prev) =>
            prev.map((m) =>
              m.id === streamMessageId
                ? {
                    ...m,
                    content: `${m.content}${delta}`,
                    provider: provider || m.provider,
                  }
                : m
            )
          );
        };

        await streamRagAsk(userMessage, {
          signal: controller.signal,
          onMeta: (meta) => {
            if (Array.isArray(meta?.sources)) {
              pendingSources = meta.sources;
            }
          },
          onToken: (chunk) => {
            appendTokenToStreamMessage(chunk?.delta, chunk?.provider);
          },
          onDone: (doneData) => {
            const finalSources = Array.isArray(doneData?.sources)
              ? doneData.sources
              : pendingSources;
            const finalProvider = doneData?.provider || null;

            if (streamMessageId) {
              setMessages((prev) =>
                prev.map((m) =>
                  m.id === streamMessageId
                    ? {
                        ...m,
                        isStreaming: false,
                        sources: finalSources,
                        provider: finalProvider || m.provider,
                      }
                    : m
                )
              );
            }
          },
        });
      }
    } catch (error) {
      if (error?.name === "AbortError") {
        setMessages((prev) =>
          prev.map((m) => (m.isStreaming ? { ...m, isStreaming: false } : m))
        );
        return;
      }

      const status = error?.status ?? error?.response?.status;
      if (status === 429) {
        setIsLimitReached(true);
        const errorMessage =
          error?.data?.detail ||
          error?.data?.message ||
          error?.response?.data?.detail ||
          error?.response?.data?.message ||
          "Daily query limit reached for your session. Come back tomorrow!";
        setMessages((prev) => [
          ...prev
            .map((m) => (m.isStreaming ? { ...m, isStreaming: false } : m)),
          { role: "error", content: errorMessage },
        ]);
      } else {
        setMessages((prev) => [
          ...prev
            .map((m) => (m.isStreaming ? { ...m, isStreaming: false } : m)),
          {
            role: "error",
            content:
              "Couldn't reach the foodie assistant right now. Please try again in a moment.",
          },
        ]);
      }
    } finally {
      abortControllerRef.current = null;
      setIsLoading(false);
      setIsStreaming(false);
    }
  };

  if (!isOpen) return null;

  const placeholderText = isLimitReached
    ? "Daily limit reached..."
    : mode === "concierge"
      ? "Describe your mood (e.g. warm & under 20 min)..."
      : mode === "generate"
        ? "Theme (e.g. 8 cozy rainy-day noodle soups)..."
        : "Ask for dinner or snack ideas...";

  return (
    <>
      <div
        onClick={onClose}
        aria-hidden="true"
        className="fixed inset-0 bg-earth-maroon/30 backdrop-blur-sm z-40 sm:hidden transition-opacity"
      />

      <div
        role="dialog"
        aria-label="Foodie Companion Chat"
        className="fixed inset-x-0 bottom-0 z-50 h-[85vh] sm:h-[520px] sm:max-h-[78vh] sm:w-96 sm:inset-auto sm:bottom-22 sm:right-5 bg-white border border-earth-rust/20 rounded-t-3xl sm:rounded-3xl shadow-2xl flex flex-col overflow-hidden transition-all duration-300 animate-in slide-in-from-bottom"
      >
        <div className="w-10 h-1 bg-earth-maroon/20 rounded-full mx-auto my-2 sm:hidden shrink-0" />

        {/* Header */}
        <div className="bg-gradient-to-r from-earth-beige via-white to-earth-rust/10 border-b border-earth-rust/15 px-4 py-3 shrink-0">
          <div className="flex justify-between items-center">
            <div className="flex items-center gap-2.5">
              <div className="w-8 h-8 rounded-full bg-earth-rust/10 border border-earth-rust/20 flex items-center justify-center p-0.5">
                <BobaLogo width={22} height={22} />
              </div>
              <div>
                <div className="flex items-center gap-1.5">
                  <span className="font-extrabold text-xs text-earth-maroon tracking-tight">
                    Foodie Companion
                  </span>
                  <span className="w-1.5 h-1.5 rounded-full bg-emerald-500 animate-pulse" />
                </div>
                <p className="text-[10px] text-earth-maroon/60">
                  Ready to help with food ideas
                </p>
              </div>
            </div>
            <button
              onClick={onClose}
              aria-label="Close chat"
              className="w-7 h-7 rounded-full bg-earth-beige/50 hover:bg-earth-beige text-earth-maroon/60 hover:text-earth-maroon flex items-center justify-center transition-colors text-sm font-bold"
            >
              ×
            </button>
          </div>

          {/* Mode Selector Pills */}
          <div className="flex gap-1 mt-2.5 bg-earth-beige/70 p-1 rounded-xl border border-earth-rust/10">
            {CHAT_MODES.map((m) => (
              <button
                key={m.id}
                type="button"
                onClick={() => setMode(m.id)}
                className={`flex-1 py-1 px-2 rounded-lg text-[10px] font-bold transition-all ${
                  mode === m.id
                    ? "bg-white text-earth-rust shadow-xs"
                    : "text-earth-maroon/65 hover:text-earth-maroon"
                }`}
              >
                {m.label}
              </button>
            ))}
          </div>
        </div>

        {/* Messages Area */}
        <div
          role="log"
          aria-live="polite"
          aria-label="Chat messages"
          className="flex-1 overflow-y-auto p-4 space-y-3 bg-earth-beige/20 text-xs"
        >
          {messages.map((msg, idx) => (
            <div
              key={idx}
              className={`flex ${msg.role === "user" ? "justify-end" : "justify-start"}`}
            >
              <div
                className={`max-w-[85%] rounded-2xl px-3.5 py-2.5 shadow-xs leading-relaxed ${
                  msg.role === "user"
                    ? "bg-earth-rust text-white rounded-br-none font-medium"
                    : msg.role === "error"
                      ? "bg-red-50 text-red-700 border border-red-200 rounded-bl-none font-medium"
                      : "bg-white text-earth-maroon border border-earth-rust/15 rounded-bl-none shadow-xs"
                }`}
              >
                {msg.role === "user" ? (
                  msg.content
                ) : (
                  <>
                    <ReactMarkdown
                      remarkPlugins={[remarkGfm]}
                      components={{
                        h3: ({ node: _node, ...props }) => (
                          <h3
                            className="font-bold text-xs mt-2 mb-1 text-earth-maroon"
                            {...props}
                          />
                        ),
                        p: ({ node: _node, ...props }) => (
                          <p
                            className="mb-1.5 last:mb-0 leading-relaxed"
                            {...props}
                          />
                        ),
                        ul: ({ node: _node, ...props }) => (
                          <ul
                            className="list-disc list-inside space-y-0.5 mb-1.5"
                            {...props}
                          />
                        ),
                        ol: ({ node: _node, ...props }) => (
                          <ol
                            className="list-decimal list-inside space-y-0.5 mb-1.5"
                            {...props}
                          />
                        ),
                        li: ({ node: _node, ...props }) => (
                          <li className="text-xs" {...props} />
                        ),
                        strong: ({ node: _node, ...props }) => (
                          <strong
                            className="font-semibold text-earth-maroon"
                            {...props}
                          />
                        ),
                      }}
                    >
                      {msg.content}
                    </ReactMarkdown>

                    {msg.isStreaming && (
                      <span
                        aria-hidden="true"
                        className="inline-block w-1.5 h-3.5 bg-earth-rust/70 align-middle ml-1 animate-pulse rounded-xs"
                      />
                    )}

                    {!msg.isStreaming && (msg.sources?.length > 0 || msg.provider === "groq") && (
                      <div className="mt-2 pt-1.5 border-t border-earth-rust/10 text-[10px] text-earth-maroon/55 space-y-0.5">
                        {msg.sources?.length > 0 && (
                          <p className="truncate" title={msg.sources.join(", ")}>
                            Sources: {msg.sources.join(", ")}
                          </p>
                        )}
                        {msg.provider === "groq" && (
                          <p>Answered via Groq fallback</p>
                        )}
                      </div>
                    )}

                    {msg.recommendedDishes?.length > 0 && (
                      <button
                        type="button"
                        onClick={() =>
                          handleLoadRecommendedToWheel(msg.recommendedDishes)
                        }
                        className="mt-2.5 w-full bg-earth-rust text-white font-bold text-[11px] py-1.5 px-3 rounded-full hover:bg-earth-maroon transition-colors"
                      >
                        Load {msg.recommendedDishes.length} Picks onto Wheel
                      </button>
                    )}

                    {msg.generatedCollection && (
                      <div className="mt-2.5">
                        {msg.savedSuccess ? (
                          <p className="text-[11px] font-bold text-emerald-700">
                            Saved to My Collections!
                          </p>
                        ) : (
                          <button
                            type="button"
                            disabled={savingIndex === idx}
                            onClick={() =>
                              handleSaveGeneratedCollection(
                                idx,
                                msg.generatedCollection
                              )
                            }
                            className="w-full bg-earth-rust text-white font-bold text-[11px] py-1.5 px-3 rounded-full hover:bg-earth-maroon transition-colors disabled:opacity-50"
                          >
                            {savingIndex === idx
                              ? "Saving..."
                              : "Save as Collection"}
                          </button>
                        )}
                        {msg.saveError && (
                          <p className="text-[10px] text-red-600 mt-1">
                            {msg.saveError}
                          </p>
                        )}
                      </div>
                    )}
                  </>
                )}
              </div>
            </div>
          ))}

          {isLoading && (
            <div className="flex justify-start">
              <div className="bg-white border border-earth-rust/15 rounded-2xl rounded-bl-none px-4 py-3 shadow-xs flex items-center gap-1.5">
                <span className="w-1.5 h-1.5 bg-earth-rust/60 rounded-full animate-bounce [animation-delay:-0.3s]" />
                <span className="w-1.5 h-1.5 bg-earth-rust/60 rounded-full animate-bounce [animation-delay:-0.15s]" />
                <span className="w-1.5 h-1.5 bg-earth-rust/60 rounded-full animate-bounce" />
              </div>
            </div>
          )}

          <div ref={messagesEndRef} />
        </div>

        {/* Input Form */}
        <form
          onSubmit={handleSendMessage}
          className="p-3 bg-white border-t border-earth-rust/15 shrink-0"
        >
          <div className="flex items-center gap-2">
            <label htmlFor="chat-input" className="sr-only">
              Message
            </label>
            <input
              id="chat-input"
              type="text"
              value={input}
              onChange={(e) => setInput(e.target.value)}
              disabled={isLoading || isStreaming || isLimitReached}
              placeholder={placeholderText}
              className="flex-1 min-w-0 bg-earth-beige/40 border border-earth-rust/20 rounded-full px-3.5 py-2 text-xs text-earth-maroon placeholder:text-earth-maroon/55 focus:outline-none focus:border-earth-rust focus:ring-2 focus:ring-earth-rust/20 disabled:opacity-50"
            />
            <button
              type="submit"
              aria-label="Send message"
              disabled={!input.trim() || isLoading || isStreaming || isLimitReached}
              className="w-8 h-8 bg-earth-rust hover:bg-earth-maroon text-white rounded-full transition-all disabled:opacity-40 flex items-center justify-center shrink-0 shadow-xs active:scale-95"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                className="h-4 w-4"
                viewBox="0 0 20 20"
                fill="currentColor"
                aria-hidden="true"
              >
                <path d="M10.894 2.553a1 1 0 00-1.788 0l-7 14a1 1 0 001.169 1.409l5-1.429A1 1 0 009 15.571V11a1 1 0 112 0v4.571a1 1 0 00.725.962l5 1.428a1 1 0 001.17-1.408l-7-14z" />
              </svg>
            </button>
          </div>
        </form>
      </div>
    </>
  );
}
