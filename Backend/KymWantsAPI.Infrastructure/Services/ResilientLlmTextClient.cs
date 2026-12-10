using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;

namespace KymWantsAPI.Infrastructure.Services
{
    public class ResilientLlmTextClient : ILlmTextClient
    {
        private readonly IGeminiLlmProvider _gemini;
        private readonly IGroqLlmProvider _groq;
        private readonly ProviderCircuitBreaker _circuitBreaker;
        private readonly ILogger<ResilientLlmTextClient> _logger;

        public ResilientLlmTextClient(
            IGeminiLlmProvider gemini,
            IGroqLlmProvider groq,
            ProviderCircuitBreaker circuitBreaker,
            ILogger<ResilientLlmTextClient> logger)
        {
            _gemini = gemini;
            _groq = groq;
            _circuitBreaker = circuitBreaker;
            _logger = logger;
        }

        public async Task<LlmGenerationResult> GenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            CancellationToken cancellationToken = default)
        {
            if (!_gemini.IsConfigured)
            {
                if (_groq.IsConfigured)
                {
                    _logger.LogInformation("Primary Gemini API key is not configured; routing request directly to Groq fallback.");
                    return await _groq.GenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken);
                }

                throw new InvalidOperationException("Configuration error: neither 'Gemini:ApiKey' nor 'Groq:ApiKey' is configured.");
            }

            if (!_circuitBreaker.TryAcquireExecution(out var isHalfOpenProbe))
            {
                if (_groq.IsConfigured)
                {
                    _logger.LogWarning("Primary Gemini circuit is Open; routing request immediately to Groq fallback.");
                    return await _groq.GenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken);
                }

                throw new InvalidOperationException("Primary Gemini AI circuit is open and no Groq fallback API key is configured.");
            }

            try
            {
                var result = await _gemini.GenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken);
                _circuitBreaker.RecordSuccess();
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _circuitBreaker.ReleaseAbortedProbe(isHalfOpenProbe);
                throw;
            }
            catch (Exception ex)
            {
                _circuitBreaker.RecordFailure(isHalfOpenProbe, ex);

                if (_groq.IsConfigured)
                {
                    _logger.LogWarning(ex, "Primary Gemini request failed; falling back to Groq.");
                    return await _groq.GenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken);
                }

                _logger.LogWarning("Primary Gemini request failed and Groq fallback is not configured.");
                throw;
            }
        }

        public async IAsyncEnumerable<LlmStreamEvent> StreamGenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!_gemini.IsConfigured)
            {
                if (_groq.IsConfigured)
                {
                    _logger.LogInformation("Primary Gemini API key is not configured; streaming directly from Groq fallback.");
                    await foreach (var evt in _groq.StreamGenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken))
                    {
                        yield return evt;
                    }
                    yield break;
                }

                throw new InvalidOperationException("Configuration error: neither 'Gemini:ApiKey' nor 'Groq:ApiKey' is configured.");
            }

            if (!_circuitBreaker.TryAcquireExecution(out var isHalfOpenProbe))
            {
                if (_groq.IsConfigured)
                {
                    _logger.LogWarning("Primary Gemini circuit is Open; streaming immediately from Groq fallback.");
                    await foreach (var evt in _groq.StreamGenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken))
                    {
                        yield return evt;
                    }
                    yield break;
                }

                throw new InvalidOperationException("Primary Gemini AI circuit is open and no Groq fallback API key is configured.");
            }

            await using var enumerator = _gemini
                .StreamGenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            var emittedAnyText = false;
            Exception? primaryFailure = null;

            while (true)
            {
                bool movedNext;
                try
                {
                    movedNext = await enumerator.MoveNextAsync();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    _circuitBreaker.ReleaseAbortedProbe(isHalfOpenProbe);
                    throw;
                }
                catch (Exception ex)
                {
                    _circuitBreaker.RecordFailure(isHalfOpenProbe, ex);
                    primaryFailure = ex;
                    break;
                }

                if (!movedNext)
                {
                    break;
                }

                var current = enumerator.Current;
                if (!string.IsNullOrEmpty(current.TextDelta))
                {
                    emittedAnyText = true;
                }

                yield return current;
            }

            if (primaryFailure is null)
            {
                _circuitBreaker.RecordSuccess();
                yield break;
            }

            if (!emittedAnyText && _groq.IsConfigured)
            {
                _logger.LogWarning(primaryFailure, "Primary Gemini stream failed before emitting text; falling back to Groq SSE stream.");
                await foreach (var evt in _groq.StreamGenerateAsync(systemInstruction, userPrompt, expectJson, cancellationToken))
                {
                    yield return evt;
                }
                yield break;
            }

            if (emittedAnyText)
            {
                _logger.LogWarning(primaryFailure, "Primary Gemini stream failed mid-response after emitting text; cannot switch providers mid-stream.");
            }
            else
            {
                _logger.LogWarning("Primary Gemini stream failed and Groq fallback is not configured.");
            }

            ExceptionDispatchInfo.Capture(primaryFailure).Throw();
        }
    }
}
