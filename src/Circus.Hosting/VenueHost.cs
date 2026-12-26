using System.Threading.Channels;
using Circus.Time;

namespace Circus.Hosting;

public enum VenueHostStatus
{
    Created,
    Running,
    Stopped,
    Faulted
}

public sealed class VenueBusyException(string venueId)
    : Exception($"venue {venueId} has more work queued than it can take");

public sealed class VenueStoppedException(string venueId, Exception? inner = null)
    : Exception($"venue {venueId} is not running", inner);

// Runs one venue: everything that touches its loop arrives through one bounded queue and happens one
// item at a time, in the order it was accepted. The clock must run forwards in real time.
public sealed class VenueHost : IAsyncDisposable
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    private readonly VenueLoop _loop;
    private readonly IClock _clock;
    private readonly Channel<IWork> _queue;
    private readonly SemaphoreSlim _queued = new(0);
    private readonly CancellationTokenSource _stopping = new();
    private readonly List<Ticker> _tickers = new();
    private readonly Lock _lifecycle = new();

    private Task _running = Task.CompletedTask;
    private volatile VenueHostStatus _status = VenueHostStatus.Created;

    public VenueHost(string id, VenueLoop loop, IClock clock, int capacity = 1024)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);

        Id = id;
        _loop = loop ?? throw new ArgumentNullException(nameof(loop));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _queue = Channel.CreateBounded<IWork>(new BoundedChannelOptions(capacity) {SingleReader = true});
    }

    public string Id { get; }

    public VenueHostStatus Status => _status;

    public Exception? Failure { get; private set; }

    // Completes when the venue stops for whatever reason, and never faults: ask Status and Failure why.
    public Task Completion => _running;

    // For participants that act on time rather than on a message. A late tick is not made up.
    public void AddTicker(TimeSpan interval, Action<DateTime> tick)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(tick);

        lock (_lifecycle)
        {
            if (_status != VenueHostStatus.Created)
                throw new InvalidOperationException("tickers are added before a venue starts");

            _tickers.Add(new Ticker(interval, tick));
        }
    }

    public void Start()
    {
        lock (_lifecycle)
        {
            if (_status != VenueHostStatus.Created)
                throw new InvalidOperationException($"venue {Id} has already been started");

            _status = VenueHostStatus.Running;
            _running = Task.Run(RunAsync);
        }
    }

    // Throws VenueBusyException rather than waiting for room, so that a full venue pushes back on
    // whoever is filling it. An exception from the work itself goes to the caller alone.
    public Task<T> InvokeAsync<T>(Func<VenueLoop, T> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        var item = new Work<T>(work);

        if (!_queue.Writer.TryWrite(item))
            throw _status is VenueHostStatus.Stopped or VenueHostStatus.Faulted
                ? new VenueStoppedException(Id, Failure)
                : new VenueBusyException(Id);

        _queued.Release();
        return item.Result;
    }

    public Task InvokeAsync(Action<VenueLoop> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return InvokeAsync<object?>(loop =>
        {
            work(loop);
            return null;
        });
    }

    public async Task StopAsync()
    {
        lock (_lifecycle)
        {
            if (_status == VenueHostStatus.Created)
                Finish(VenueHostStatus.Stopped, null);
        }

        await _stopping.CancelAsync();
        await _running;
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                _stopping.Token.ThrowIfCancellationRequested();

                Tick(_clock.GetCurrentTime());
                _loop.Pump();

                if (!await _queued.WaitAsync(UntilNextDue(), _stopping.Token)) continue;

                if (_queue.Reader.TryRead(out var work))
                    work.Run(_loop);

                if (_loop.Fault is { } fault)
                    throw fault;
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            Finish(VenueHostStatus.Stopped, null);
        }
        catch (Exception ex)
        {
            Finish(VenueHostStatus.Faulted, ex);
        }
    }

    private void Tick(DateTime now)
    {
        foreach (var ticker in _tickers)
        {
            if (ticker.Due > now) continue;

            ticker.Due = now + ticker.Interval;
            ticker.Tick(now);
        }
    }

    private TimeSpan UntilNextDue()
    {
        var due = _loop.NextDue;

        foreach (var ticker in _tickers)
        {
            if (due == null || ticker.Due < due)
                due = ticker.Due;
        }

        if (due == null) return LongestWait;

        // Rounded up, or the wait would end just short of the deadline and spin until it came.
        var wait = TimeSpan.FromMilliseconds(Math.Ceiling((due.Value - _clock.GetCurrentTime()).TotalMilliseconds));

        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait > LongestWait ? LongestWait : wait;
    }

    private void Finish(VenueHostStatus status, Exception? failure)
    {
        Failure = failure;
        _status = status;

        // Closed before it is drained, so nothing can arrive afterwards and wait for ever.
        _queue.Writer.TryComplete();
        while (_queue.Reader.TryRead(out var abandoned))
            abandoned.Abandon(new VenueStoppedException(Id, failure));
    }

    private sealed class Ticker(TimeSpan interval, Action<DateTime> tick)
    {
        public TimeSpan Interval { get; } = interval;

        public Action<DateTime> Tick { get; } = tick;

        public DateTime Due { get; set; } = DateTime.MinValue;
    }

    private interface IWork
    {
        void Run(VenueLoop loop);

        void Abandon(Exception reason);
    }

    private sealed class Work<T>(Func<VenueLoop, T> work) : IWork
    {
        // A caller's continuation must not run on the venue's turn.
        private readonly TaskCompletionSource<T> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<T> Result => _result.Task;

        public void Run(VenueLoop loop)
        {
            try
            {
                _result.SetResult(work(loop));
            }
            catch (Exception ex)
            {
                _result.SetException(ex);
            }
        }

        public void Abandon(Exception reason) => _result.SetException(reason);
    }
}
