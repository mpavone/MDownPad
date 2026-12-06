namespace MDownPad.Core.Scheduling;

/// <summary>
/// Debounces inputs, runs <c>work</c> on the thread pool and applies only the result of the newest
/// input. Every submit cancels the previous work; a finished result is applied (through
/// <c>dispatch</c>) only if no newer input was submitted since its work started.
/// Exceptions thrown by <c>work</c> are swallowed so the scheduler keeps working.
/// </summary>
public sealed class LatestOnlyScheduler<TIn, TOut> : IDisposable
{
    private readonly Func<TIn, CancellationToken, TOut> _work;
    private readonly Action<TOut> _apply;
    private readonly TimeSpan _debounce;
    private readonly TimeProvider _time;
    private readonly Action<Action> _dispatch;
    private readonly object _gate = new();

    private ITimer? _timer;
    private CancellationTokenSource? _cts;
    private long _generation;
    private bool _disposed;

    public LatestOnlyScheduler(
        Func<TIn, CancellationToken, TOut> work,
        Action<TOut> apply,
        TimeSpan debounce,
        TimeProvider time,
        Action<Action> dispatch)
    {
        _work = work;
        _apply = apply;
        _debounce = debounce;
        _time = time;
        _dispatch = dispatch;
    }

    /// <summary>Schedules work after the debounce interval; a newer submit supersedes this one.</summary>
    public void Submit(TIn input)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var (generation, token) = Supersede();
            _timer = _time.CreateTimer(
                _ => Start(input, generation, token),
                null,
                _debounce,
                Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Schedules work immediately, skipping the debounce.</summary>
    public void SubmitNow(TIn input)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var (generation, token) = Supersede();
            Start(input, generation, token);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _generation++;
            _timer?.Dispose();
            _timer = null;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }

    // Must be called with _gate held.
    private (long Generation, CancellationToken Token) Supersede()
    {
        _timer?.Dispose();
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        return (++_generation, _cts.Token);
    }

    private void Start(TIn input, long generation, CancellationToken token)
    {
        _ = Task.Run(() =>
        {
            try
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                var result = _work(input, token);
                // Assumes Dispose and the dispatched action run on the same (UI) thread, so a
                // dispose cannot interleave between this check and _apply.
                _dispatch(() =>
                {
                    lock (_gate)
                    {
                        if (_disposed || _generation != generation)
                        {
                            return;
                        }
                    }

                    _apply(result);
                });
            }
            catch (Exception)
            {
                // Work failed or was cancelled: keep the scheduler alive; a later submit will retry.
            }
        });
    }
}
