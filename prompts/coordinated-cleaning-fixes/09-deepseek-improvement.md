# Coordinated Cleaning — Performance Remediation

Your implementation was independently reviewed and benchmarked against two competing implementations of the same seven prompts.

Your implementation scored **70/100**, while the winning implementation scored **84/100**.

| Metric | Baseline | Your Implementation | Winning Implementation |
|---|---:|---:|---:|
| Estimated active trees/tick | 546.59 | 399.18 | 298.77 |
| Processing time/tick | 1.6346 ms | 1.3753 ms | 1.0057 ms |
| RootEnricher tick spikes | — | 26 | 0 |
| Maximum RootEnricher tick time | — | 9.32 ms | 2.63 ms |
| Render spikes | 540 | 9 | 253 |

Your rendering performance is substantially better than the winning implementation. Preserve that advantage.

## Objectives

1. Investigate why so many trees remain active when they should be dormant. Achieve true zero-tick dormancy wherever technically possible, without introducing equivalent overhead elsewhere.
2. Investigate and eliminate the `SyncReplantTask` performance hitch and RootEnricher tick spikes.
3. Optimize spatial indexing, pollution arbitration, scheduling, and unnecessary collection allocations.
4. Target fewer than 300 active trees per tick and less than 1.0 ms processing time under equivalent benchmark conditions.
5. Verify the five-second wakeup countdown, immediate cleaning burst, nearest-tree arbitration, and nine-hour staggered cleaning cycle.

Revisit your architectural decisions rather than merely micro-optimizing the existing implementation. Consider scalability across 900+ trees and multiple maps.

Do not sacrifice correctness, save compatibility, rendering performance, or maintainability to achieve these targets.

Review the original seven prompts, independently identify root causes, implement the necessary improvements, and compile your changes. Explain your architectural changes and expected performance improvements.

Distinguish measured improvements from theoretical predictions. Do not claim success without evidence.
