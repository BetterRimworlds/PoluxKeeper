# Polux tree teamwork cleanup

Terraformer Rings use the vanilla `CompPollutionPump`. A fitted tree keeps
normal plant ticking, vanilla target selection, and vanilla `SetPolluted`
behavior. Teamwork changes only the pump's per-instance timer.

Fitted operational trees whose pump footprints overlap form a local group. The
tree counts itself, with a maximum of nine. The effective interval is 10 hours
for one tree, 9 hours for two or three, 8 hours for four through six, and 7
hours for seven through nine. Bare trees retain their def interval.

The interval is sampled when a fitted tree enrolls and after each successful
clean. Neighbor changes take effect on the next cycle, preserving the timer
already owed. A clean fitted footprint advances the timer toward 300 ticks
and parks there; new pollution cannot reset that owed cooldown. Vanilla owns
target selection and `SetPolluted`. The private vanilla `Pump` method is
patched only to notify the fitted terraformer after a successful clean, so
fertilizer is awarded once per actual clean.

There is no phase scheduler, claim table, pollution coverage index, map tick
cleaner, coordinator UI, or shared pump-props mutation. The service keeps only
small per-ring interval and replant timer state. Neighbor queries run only at
enrollment and successful cleans, stop at nine participants, and reject distant
rings before checking operational status. Saved pump progress is restored across
load and replanting. Legacy scheduler deadlines are migrated to remaining timers,
bounded by the new interval; no legacy claims or phase schedule survive.
