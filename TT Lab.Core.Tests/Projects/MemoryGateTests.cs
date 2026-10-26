using TT_Lab.Project;

namespace TT_Lab.Tests.Projects;

// The gate keeps builds and creation within the memory budget without stopping them: work goes on one at a time when there's no room,
// collections run one at a time and are put off while they free little. A creation stalled for good with hundreds of collections running at
// once, and builds crawled under a collection every second while TT Lab held more than the budget's share
public sealed class MemoryGateTests
{
    // Start share 0.6, collect share 0.8
    private const long Budget = 1000;

    private sealed class FakeProbe : MemoryGate.IProbe
    {
        private long _workingSet;
        private long _milliseconds;
        private int _collected;

        public long WorkingSet
        {
            get => Interlocked.Read(ref _workingSet);
            set => Interlocked.Exchange(ref _workingSet, value);
        }

        public long Milliseconds
        {
            get => Interlocked.Read(ref _milliseconds);
            set => Interlocked.Exchange(ref _milliseconds, value);
        }

        public int Collected => Volatile.Read(ref _collected);

        // What a collection does to the working set and the clock
        public Action? Collecting { get; set; }

        public void Collect()
        {
            Interlocked.Increment(ref _collected);
            Collecting?.Invoke();
        }
    }

    private static MemoryGate Gate(FakeProbe probe) => new(Budget, 0.6, probe, false);

    private static async Task<bool> EntersWithin(Task entering, int milliseconds) => await Task.WhenAny(entering, Task.Delay(milliseconds)) == entering;

    [Fact]
    public void WorkStartsTogetherWhileThereIsRoom()
    {
        var probe = new FakeProbe { WorkingSet = 100 };
        using var gate = Gate(probe);

        gate.Enter();
        gate.Enter();
        gate.Enter();

        Assert.Equal(0, gate.MostWaiting);
    }

    // What TT Lab holds can be more than the budget, which no collection brings down
    [Fact]
    public void OnePieceOfWorkAlwaysGoesOn()
    {
        var probe = new FakeProbe { WorkingSet = 5 * Budget };
        using var gate = Gate(probe);

        gate.Enter();
        gate.Exit();
        gate.Enter();
        gate.Exit();

        Assert.Equal(0, gate.MostWaiting);
        Assert.Equal(0, probe.Collected);
    }

    [Fact]
    public async Task WithoutRoomWorkWaitsForTheWorkBeforeIt()
    {
        var probe = new FakeProbe { WorkingSet = 900 };
        using var gate = Gate(probe);
        gate.Enter();

        var second = Task.Run(gate.Enter);
        Assert.False(await EntersWithin(second, 200));
        Assert.Equal(1, gate.MostWaiting);

        gate.Exit();
        Assert.True(await EntersWithin(second, 5000));
    }

    // The work exiting collects for the work waiting at the start share, below the watchdog's
    [Fact]
    public async Task TheWorkExitingCollectsForTheWorkWaiting()
    {
        var probe = new FakeProbe { WorkingSet = 700 };
        using var gate = Gate(probe);
        gate.Enter();
        gate.Exit();
        // Nobody waited
        Assert.Equal(0, probe.Collected);
        // Under the watchdog's share
        Assert.False(gate.Check());

        gate.Enter();
        var waiting = Task.Run(gate.Enter);
        Assert.False(await EntersWithin(waiting, 200));
        probe.Collecting = () => probe.WorkingSet = 100;
        gate.Exit();

        Assert.True(await EntersWithin(waiting, 5000));
        Assert.Equal(1, probe.Collected);
    }

    [Fact]
    public async Task TheWatchdogsCollectionLetsTheWorkWaitingIn()
    {
        var probe = new FakeProbe { WorkingSet = 900 };
        using var gate = Gate(probe);
        gate.Enter();
        var waiting = Task.Run(gate.Enter);
        Assert.False(await EntersWithin(waiting, 200));

        probe.Collecting = () => probe.WorkingSet = 100;
        Assert.True(gate.Check());

        Assert.True(await EntersWithin(waiting, 5000));
    }

    // The pool's timers started a collection every second while the one before still ran: 258 of them waited in collections at once
    [Fact]
    public async Task OneCollectionRunsAtATime()
    {
        var probe = new FakeProbe { WorkingSet = 900 };
        using var gate = Gate(probe);
        using var inside = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        probe.Collecting = () =>
        {
            inside.Set();
            release.Wait();
        };

        var first = Task.Run(gate.Check);
        Assert.True(inside.Wait(5000));
        probe.Milliseconds = 60_000;
        Assert.False(gate.Check());
        // Work exiting for work waiting goes on without a collection of its own
        gate.Enter();
        var waiting = Task.Run(gate.Enter);
        Assert.False(await EntersWithin(waiting, 200));
        gate.Exit();
        Assert.True(await EntersWithin(waiting, 5000));

        release.Set();
        Assert.True(await first);
        Assert.Equal(1, probe.Collected);
    }

    // A collection stops every thread: what comes after it is nine times as long, from its end
    [Fact]
    public void TheNextCollectionWaitsFromTheEndOfTheLastNineTimesItsLength()
    {
        var probe = new FakeProbe { WorkingSet = 900 };
        using var gate = Gate(probe);
        probe.Collecting = () =>
        {
            probe.Milliseconds += 3000;
            probe.WorkingSet = 100;
        };

        Assert.True(gate.Check());
        probe.WorkingSet = 900;
        probe.Milliseconds = 3000 + 27_000 - 1;
        Assert.False(gate.Check());
        probe.Milliseconds = 3000 + 27_000;
        Assert.True(gate.Check());
        Assert.Equal(2, probe.Collected);
    }

    // What TT Lab holds isn't garbage: collections that neither make room nor free a sixteenth of the budget are put off twice as long each
    // time, up to a minute, and one that frees enough brings them back to a second
    [Fact]
    public void CollectionsThatFreeLittleArePutOffLongerAndLonger()
    {
        var probe = new FakeProbe { WorkingSet = 900 };
        using var gate = Gate(probe);
        probe.Collecting = () => probe.WorkingSet -= 10;
        var collected = new List<long>();
        for (var time = 0L; time <= 260_000; time += 500)
        {
            probe.Milliseconds = time;
            probe.WorkingSet = 900;
            if (gate.Check())
            {
                collected.Add(time);
            }
        }

        Assert.Equal([0, 2000, 6000, 14_000, 30_000, 62_000, 126_000, 190_000, 254_000], collected);

        // A collection freeing a sixteenth of the budget
        probe.Milliseconds = 318_000;
        probe.Collecting = () => probe.WorkingSet -= Budget / 16;
        Assert.True(gate.Check());
        probe.Milliseconds = 319_000;
        probe.WorkingSet = 900;
        Assert.True(gate.Check());
        Assert.Equal(11, probe.Collected);
    }

    [Fact]
    public void ACollectionMakingRoomIsUseful()
    {
        var probe = new FakeProbe { WorkingSet = 820 };
        using var gate = Gate(probe);
        probe.Collecting = () => probe.WorkingSet = 790;

        Assert.True(gate.Check());
        probe.Milliseconds = 1000;
        probe.WorkingSet = 820;
        Assert.True(gate.Check());
    }
}
