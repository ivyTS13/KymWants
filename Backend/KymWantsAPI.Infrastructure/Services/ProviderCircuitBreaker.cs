using KymWantsAPI.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KymWantsAPI.Infrastructure.Services
{
    public enum CircuitState
    {
        Closed,
        Open,
        HalfOpen
    }

    public class ProviderCircuitBreaker
    {
        private readonly LlmResilienceOptions _options;
        private readonly ILogger<ProviderCircuitBreaker> _logger;
        private readonly TimeProvider _timeProvider;
        private readonly object _sync = new();

        private CircuitState _state = CircuitState.Closed;
        private int _consecutiveFailures;
        private DateTimeOffset _openUntilUtc;
        private bool _halfOpenProbeInFlight;

        public ProviderCircuitBreaker(
            IOptions<LlmResilienceOptions> options,
            ILogger<ProviderCircuitBreaker> logger,
            TimeProvider? timeProvider = null)
        {
            _options = options.Value;
            _logger = logger;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public CircuitState State
        {
            get
            {
                lock (_sync)
                {
                    if (_state == CircuitState.Open && _timeProvider.GetUtcNow() >= _openUntilUtc)
                    {
                        return CircuitState.HalfOpen;
                    }

                    return _state;
                }
            }
        }

        public bool TryAcquireExecution(out bool isHalfOpenProbe)
        {
            lock (_sync)
            {
                var now = _timeProvider.GetUtcNow();

                if (_state == CircuitState.Closed)
                {
                    isHalfOpenProbe = false;
                    return true;
                }

                if (_state == CircuitState.Open)
                {
                    if (now < _openUntilUtc)
                    {
                        isHalfOpenProbe = false;
                        return false;
                    }

                    _state = CircuitState.HalfOpen;
                    _halfOpenProbeInFlight = true;
                    isHalfOpenProbe = true;
                    _logger.LogInformation("Primary Gemini circuit transitioned to HalfOpen for a probe request.");
                    return true;
                }

                // HalfOpen
                if (_halfOpenProbeInFlight)
                {
                    isHalfOpenProbe = false;
                    return false;
                }

                _halfOpenProbeInFlight = true;
                isHalfOpenProbe = true;
                return true;
            }
        }

        public void RecordSuccess()
        {
            lock (_sync)
            {
                var previousState = _state;
                _consecutiveFailures = 0;
                _halfOpenProbeInFlight = false;
                _state = CircuitState.Closed;

                if (previousState != CircuitState.Closed)
                {
                    _logger.LogInformation("Primary Gemini circuit recovered from {PreviousState} to Closed.", previousState);
                }
            }
        }

        public void RecordFailure(bool isHalfOpenProbe, Exception? exception = null)
        {
            lock (_sync)
            {
                _halfOpenProbeInFlight = false;
                _consecutiveFailures++;

                var threshold = Math.Max(1, _options.FailureThreshold);
                if (isHalfOpenProbe || _consecutiveFailures >= threshold)
                {
                    var breakSeconds = Math.Max(1, _options.BreakDurationSeconds);
                    _state = CircuitState.Open;
                    _openUntilUtc = _timeProvider.GetUtcNow().AddSeconds(breakSeconds);
                    _logger.LogWarning(
                        exception,
                        "Primary Gemini circuit opened for {BreakSeconds}s after {FailureCount} failure(s) (isHalfOpenProbe={IsHalfOpenProbe}).",
                        breakSeconds,
                        _consecutiveFailures,
                        isHalfOpenProbe);
                }
            }
        }

        public void ReleaseAbortedProbe(bool isHalfOpenProbe)
        {
            if (!isHalfOpenProbe)
            {
                return;
            }

            lock (_sync)
            {
                _halfOpenProbeInFlight = false;
            }
        }
    }
}
