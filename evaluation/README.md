# Ironclad A10 evidence

The frozen v0.114.0 simulator result was **1,377 wins in 2,048 runs
(67.24%)** with selective search at Act 3 bosses. Direct play with the same
weights won 1,256 runs (61.33%). On matched seeds the gain was **5.91
percentage points** with a 95% interval of **+3.69 to +8.10**.

![Development checkpoint selection and held-out search results](figures/selection-and-search.png)

## Two independent confirmation panels

Each comparison used 2,048 held-out seeds shared by its two policies. The two
panels used different seeds. All confirmation runs finished before the
6,000-action limit.

| Panel | Policy | Wins | Win rate | Wilson 95% interval |
| --- | --- | ---: | ---: | ---: |
| Checkpoint · GPU | v7475 raw | 686 | 33.50% | 31.48–35.57% |
| Checkpoint · GPU | v9799 EMA | 1,271 | 62.06% | 59.94–64.14% |
| Search · CPU | v9799 EMA, direct | 1,256 | 61.33% | 59.20–63.41% |
| Search · CPU | v9799 EMA, selective search | 1,377 | 67.24% | 65.17–69.24% |

The checkpoint gain was **+28.56 points** (95% paired bootstrap interval
+25.98 to +31.15). Both training time and weight averaging changed. The
comparison cannot isolate the effect of exponential moving averages (EMA).

In the CPU panel both policies won 1,200 seeds and lost 615. Search gained
177 wins and lost 56. The interval combines Bonferroni-adjusted Wilson bounds
for these two discordant proportions. Search allowed 16 simulations and two
seconds per eligible action. Across 79,554 attempts, median latency was
275.5 ms and p95 was 341.1 ms. There were 2,294 fallbacks including one timeout.

## Training and selection

[The final configuration](../configs/final.json) records the 19-block PPO
continuation, model, curriculum, rewards, seeds and evaluation protocol.
The final phase added 364,601,896 decisions to reach 800,007,311 in total.
We selected the first maximum on 512 shared development seeds. The v9799 EMA
checkpoint at 740,092,633 decisions won 334 runs, compared with 322 for
the last EMA checkpoint. One capped development run counted as a loss.

![Six training metrics over all 2,781 updates, with a trailing 32-update mean](figures/training.png)

The [public tables](data) retain per-update metrics, 20 EMA and four raw
development scores, confirmation counts and paired outcomes. Rates use
fractions. The training value function had access to auxiliary information.
The exported action policy consumes public observations only.

## Verify and explore offline

Run these commands from the repository root with Python 3.12.

```sh
python -m pip install numpy==2.5.5
python evaluation/verify.py --dashboard artifacts/dashboard.html
```

Open the resulting HTML file locally. Use the arrow keys or pointer to
inspect a checkpoint, switch metrics and compare raw and smoothed curves.
The verifier checks all update and selection boundaries, recomputes the
Wilson intervals and repeats the 20,000-draw paired bootstrap with seed 1308.
To regenerate the [PDF and PNG figures](figures), install Pycairo and the
Liberation Sans font, then run `python evaluation/plot.py`.

## Separate v0.115.0 deployment checks

The [128-seed development panel](paired.json), [PyTorch replay comparison](parity.json),
[local .NET benchmark](engine-linux.json) and [Mod interoperability check](interop.json)
measure the exported policies and their integration. See the [inference notes](../inference)
for the model comparison and reproduction commands. These tests do not
measure live Windows gameplay or the benefit to a human player.

On the 128 v0.115.0 pairs, both models won 68 games and lost 36.
INT8 alone won 14 and FP32 alone won 10. The difference of **+3.13
percentage points** has a paired 95% interval of **−8.69 to +14.70**
using the Bonferroni combination of Wilson intervals for the two
discordant proportions. This sample cannot establish a win-rate advantage
for either model.

The [transfer audit](transfer-audit.json) checks the panel against 4,877
earlier evaluation seed strings. None match. This check does not cover all
training states. The saved records contain terminal summaries. In a separate
replay, the C# engine accepted all 81,376 FP32 and 82,888 INT8 actions,
and all 256 runs matched the saved summaries. The action fingerprint
covers the replay only.

With the [inference dependencies](../inference/requirements.txt) installed,
the first command verifies the public summaries. The second repeats the
action checks with the matching [simulator setup](../inference/README.md)
and both model files.

```sh
python evaluation/verify_transfer.py
python evaluation/verify_transfer.py --upstream "$UPSTREAM" --models artifacts/model --workers 4
```

### Repeating the native replay

The original [paper benchmark](engine-linux.json) and the [RC3 rerun](engine-rc3-linux.json) use the same 618 frames. The latter follows a change to process lifetime checks. For each model the two runtimes again agreed on all 618 first choices, and each rejected-case suite passed. RC3 engine medians were 6.09 ms for FP32 and 7.65 ms for INT8. Peak resident sizes were 283.90 MiB and 235.73 MiB. These single-run measurements depend on system load. The model bytes were unchanged. The [Mod replay](interop.json) records the observation sequence digest and the new Mod digest.

### HTTP timing in the paper

[The latency sample](data/loopback.csv) contains the reason and elapsed
milliseconds for each of 618 local requests in an earlier development replay.
The rows have been reordered and contain no states, action labels or user
identifiers. The overall nearest-rank p50 is 25.616 ms and p95 is 176.758 ms.
The two conditional medians are 142.151 ms for 301 search results and
13.482 ms for the remaining 317 requests. The [figure script](../paper/charts.py)
regenerates the empirical distributions. These requests have a different timing
boundary and workload from the exported CPU policy measurements.
