using Microsoft.Extensions.Time.Testing;
using MDpad.Core.Scheduling;

namespace MDpad.Core.Tests.Scheduling;

public sealed class LatestOnlySchedulerTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    private readonly FakeTimeProvider _time = new();
    private readonly List<int> _worked = new();
    private readonly List<int> _applied = new();
    private readonly SemaphoreSlim _dispatched = new(0);
    private LatestOnlyScheduler<int, int>? _scheduler;

    public void Dispose() => _scheduler?.Dispose();

    private LatestOnlyScheduler<int, int> Create(Func<int, CancellationToken, int>? work = null)
    {
        _scheduler = new LatestOnlyScheduler<int, int>(
            work ?? ((input, _) =>
            {
                lock (_worked)
                {
                    _worked.Add(input);
                }

                return input;
            }),
            result =>
            {
                lock (_applied)
                {
                    _applied.Add(result);
                }
            },
            Debounce,
            _time,
            action =>
            {
                action();
                _dispatched.Release();
            });
        return _scheduler;
    }

    private Task<bool> NextDispatch() => _dispatched.WaitAsync(Wait, TestContext.Current.CancellationToken);

    private int[] Applied()
    {
        lock (_applied)
        {
            return _applied.ToArray();
        }
    }

    [Fact]
    public async Task Submit_TwiceWithinDebounce_WorksOnceWithLatest()
    {
        var scheduler = Create();

        scheduler.Submit(1);
        _time.Advance(TimeSpan.FromMilliseconds(100));
        scheduler.Submit(2);
        _time.Advance(TimeSpan.FromMilliseconds(150));
        Assert.Empty(Applied());

        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(await NextDispatch());

        Assert.Equal([2], Applied());
        lock (_worked)
        {
            Assert.Equal([2], _worked);
        }
    }

    [Fact]
    public async Task Submit_AfterDebounce_Applies()
    {
        var scheduler = Create();

        scheduler.Submit(7);
        _time.Advance(Debounce);

        Assert.True(await NextDispatch());
        Assert.Equal([7], Applied());
    }

    [Fact]
    public async Task SubmitNow_AppliesWithoutAdvancingTime()
    {
        var scheduler = Create();

        scheduler.SubmitNow(5);

        Assert.True(await NextDispatch());
        Assert.Equal([5], Applied());
    }

    [Fact]
    public async Task Submit_WhileWorkRunning_StaleResultNeverApplied()
    {
        using var started = new SemaphoreSlim(0);
        using var gate = new ManualResetEventSlim(false);
        var scheduler = Create((input, _) =>
        {
            if (input == 1)
            {
                started.Release();
                gate.Wait(Wait);
            }

            return input;
        });

        scheduler.Submit(1);
        _time.Advance(Debounce);
        Assert.True(await started.WaitAsync(Wait, TestContext.Current.CancellationToken));

        scheduler.Submit(2);
        _time.Advance(Debounce);
        Assert.True(await NextDispatch());
        Assert.Equal([2], Applied());

        gate.Set();
        Assert.True(await NextDispatch());

        Assert.Equal([2], Applied());
    }

    [Fact]
    public async Task Work_Throws_NextSubmitStillWorks()
    {
        var scheduler = Create((input, _) => input == 1 ? throw new InvalidOperationException("boom") : input);

        scheduler.SubmitNow(1);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Empty(Applied());

        scheduler.SubmitNow(2);
        Assert.True(await NextDispatch());

        Assert.Equal([2], Applied());
    }

    [Fact]
    public async Task Dispose_PendingDebounce_NothingApplied()
    {
        var scheduler = Create();

        scheduler.Submit(1);
        scheduler.Dispose();
        _time.Advance(Debounce);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Empty(Applied());
    }
}
