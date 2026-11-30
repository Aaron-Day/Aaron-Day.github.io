namespace MovieLibrary.Web.Tests;

/// <summary>
/// A clock that only moves when a test says so. The announcer arms its settle delay by calling
/// <see cref="CreateTimer"/> directly, so the delay can be stepped across exactly, with no sleeping and no flaky
/// "wait long enough to prove nothing happened". <see cref="ITimer.Change"/> really does reset the due time here,
/// which is what lets a test observe the announcer re-arming a pending message when a render commits.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly object gate = new();
    private readonly List<ManualTimer> timers = new();
    private TimeSpan now;

    /// <summary>
    /// How many timers are waiting to fire. A disposed timer is not counted, which is what lets a test say "this
    /// component left nothing behind" without sleeping to see whether something goes off.
    /// </summary>
    public int ArmedTimers
    {
        get { lock (gate) return timers.Count(t => t.Due != TimeSpan.MaxValue); }
    }

    /// <summary>
    /// The instant the clock starts at, which a test can move to put the page on a chosen DATE.
    /// </summary>
    /// <remarks>
    /// <b>The base class answers <c>GetUtcNow</c> with the real wall clock</b>, which was harmless while
    /// nothing read it and is not once something does: the lists page spells today's date into the name of
    /// the file it exports, and a test comparing that against <c>DateTime.Now</c> would be comparing the
    /// clock with itself. Advancing the clock moves this instant with it, so a timer stepped forward by a
    /// day and the date on screen agree.
    /// </remarks>
    public DateTimeOffset Start { get; set; } = new(2026, 11, 4, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Start + now;

    /// <summary>
    /// UTC, so that a local date is the same date wherever the suite runs: the build machine's own zone
    /// would otherwise decide whether 09:00Z is today or yesterday, and Hawaii is far enough west for that
    /// to be a real difference rather than a theoretical one.
    /// </summary>
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long GetTimestamp() => now.Ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves the clock forward, firing every timer that falls due on the way, in order.</summary>
    public void Advance(TimeSpan by)
    {
        var target = now + by;
        while (true)
        {
            ManualTimer? next;
            lock (gate)
            {
                next = timers.Where(t => t.Due <= target).OrderBy(t => t.Due).FirstOrDefault();
                if (next is null) { now = target; return; }
                now = next.Due > now ? next.Due : now;
                next.Reschedule(now);
            }
            next.Fire();
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan period = Timeout.InfiniteTimeSpan;
        public TimeSpan Due { get; private set; } = TimeSpan.MaxValue;

        public bool Change(TimeSpan dueTime, TimeSpan newPeriod)
        {
            lock (owner.gate)
            {
                period = newPeriod;
                Due = dueTime == Timeout.InfiniteTimeSpan ? TimeSpan.MaxValue : owner.now + dueTime;
                if (!owner.timers.Contains(this)) owner.timers.Add(this);
            }
            return true;
        }

        // Called under the gate: a one-shot timer leaves the list, a periodic one moves to its next tick.
        public void Reschedule(TimeSpan firedAt)
        {
            if (period == Timeout.InfiniteTimeSpan || period == TimeSpan.Zero) { Due = TimeSpan.MaxValue; owner.timers.Remove(this); }
            else Due = firedAt + period;
        }

        public void Fire() => callback(state);

        public void Dispose() { lock (owner.gate) { Due = TimeSpan.MaxValue; owner.timers.Remove(this); } }

        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
