namespace BetterRimworlds.PoluxKeeper;

/// Pure rules for the fitted Polux tree teamwork bonus.
public static class PoluxTeamworkRules
{
    public const int TicksPerHour = 2500;
    public const int PrimedTicks = 300;
    public const int MaxTrees = 9;

    public static int ClampTreeCount(int fittedOperationalTrees) =>
        fittedOperationalTrees < 1 ? 1 :
        fittedOperationalTrees > MaxTrees ? MaxTrees : fittedOperationalTrees;

    public static int IntervalHours(int fittedOperationalTrees)
    {
        int count = ClampTreeCount(fittedOperationalTrees);
        if (count >= 7) return 7;
        if (count >= 4) return 8;
        if (count >= 2) return 9;
        return 10;
    }

    public static int IntervalTicks(int fittedOperationalTrees) =>
        IntervalHours(fittedOperationalTrees) * TicksPerHour;

    public static int PreserveElapsedProgress(int oldRemaining, int oldInterval, int newInterval)
    {
        if (oldInterval <= 0) return newInterval;
        int elapsed = oldInterval - oldRemaining;
        if (elapsed < 0) elapsed = 0;
        return newInterval - elapsed > PrimedTicks
            ? newInterval - elapsed
            : PrimedTicks;
    }

    // Old fixed phases could put the deadline nearly 18 hours away. Retain
    // remaining progress, bounded by the new group's interval, with a 300-tick
    // wake-up allowance for an already primed tree.
    public static int MigrateRemaining(int dueTick, int nextAllowedTick, bool primingPath, int now, int interval)
    {
        long deadline = dueTick >= 0 ? dueTick : nextAllowedTick;
        long remaining = deadline - now;
        if (remaining < PrimedTicks) remaining = PrimedTicks;
        return remaining > interval ? interval : (int)remaining;
    }

    public static int AdvancePrimedTimer(int remaining, int ticks = 60)
    {
        if (remaining <= PrimedTicks) return PrimedTicks;
        int next = remaining - (ticks < 0 ? 0 : ticks);
        return next < PrimedTicks ? PrimedTicks : next;
    }
}
