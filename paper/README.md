# Slay2Pilot · Paper and figures

[**Read the full paper**](report.pdf) · [Six-page edition](short.pdf) · [Evaluation tables](../evaluation) · [Training configuration](../configs/final.json)

![From parallel simulations to advice, one step and autoplay](../assets/figures/overview.png)

## The architecture at a glance

The actor and critic share a representation during training. The critic has additional training inputs. The exported actor needs only the public state and ordered legal actions. Figure 1 shows the direct ranking from [a recorded boss fight](../evaluation/decision-example.json). The bars retain the full nine-action denominator. Figure 3 follows an opening choice through the local assistant. Figure 4 expands the combat head, including the five forecasts used to adjust each candidate score.

[![PPO data collection and learning on the left, ranking and authorization on the right](../assets/figures/system.png)](figures/system.pdf)

| Figure | Vector source for reading and print |
| --- | --- |
| 1 | [From simulation to player control](figures/overview.pdf) |
| 2 | [An opening decision, reordered by policy probability](figures/opening.pdf) |
| 3 | [The PPO learner and local execution loop](figures/system.pdf) |
| 4 | [Combat logits and the forecast correction](figures/scoring.pdf) |
| 5 | [Training diagnostics across 2,781 updates](figures/training-dynamics.pdf) |
| 6 | [Checkpoint selection and held-out search outcomes](figures/selection-and-search.pdf) |
| 7 | [Local HTTP latency across 618 requests](figures/loopback-latency.pdf) |
| 8 | [Both top-two rank reversals after quantization](figures/rank-reversals.pdf) · full edition |

## Reading the results

[![Ironclad win rates on two independent panels of 2,048 matched simulator seeds. Direct play won 1,256 runs and selective search won 1,377.](../assets/figures/held-out.png)](figures/held-out.pdf)

[Download the results table as a vector PDF](figures/held-out.pdf) · [Win counts and Wilson intervals](../evaluation/data/confirmation.csv) · [Paired outcomes and intervals](../evaluation/data/paired.csv)

Table 2 of the full paper and Table 1 of the short edition use two independent panels of 2,048 held-out seeds. Comparisons are paired within each panel. The training simulator uses v0.114.0. The newer deployment build uses v0.115.0, with separate validation data. The selected policy is the v9799 EMA, trained for 740,092,633 decisions. The starting point for the final continuation was the v7475 checkpoint. These identifiers and exact model digests are recorded in the [configuration](../configs/final.json) and [model manifest](../evaluation/models.json).

At decision 518, direct play ranked Dingy Dagger first. After 16 simulations, search chose Havoc, the third-ranked move in Figure 1. This example is excluded from the held-out panels. It cannot tell us which move would have led to a better outcome on that seed. The [transfer audit](../evaluation/transfer-audit.json) covers a separate 128-pair development panel. The [verification matrix](../docs/verification.md) identifies the remaining in-game checks.

## Rebuild

These anonymous editions omit the private gameplay capture. Both use the ACM two-column conference layout. Run the following in this directory with Tectonic and its ACM dependencies. The eight vector PDFs are included. The short edition uses Figures 1–7.

~~~sh
tectonic report.tex
tectonic short.tex
~~~

To regenerate the figures, install Python 3.10+, PyCairo, Liberation Sans and Poppler. Run from this directory in a checkout with the public evaluation tables. The diagrams, original icons and labels are drawn as vectors. The optional PNG proofs are written to a local review directory.

~~~sh
python3 case.py
python3 draw.py
python3 charts.py
python3 results_table.py
~~~

Figure 8 uses the [development replay](../evaluation/browser-replay.json). The two curves in each panel connect ranks. Each endpoint shows a probability from the Python ONNX reference, computed over the entire legal list. The eight scenes used in the offline presentation were selected to include these two changes. Only the full 618-frame replay measures agreement between exports.

The training and selection plots read the public tables in [evaluation/data](../evaluation/data). The HTTP timing plot uses a separate development replay. The distribution estimate uses nearest-rank percentiles for the aggregate sample and ordinary medians within the two odd-sized groups.

## Check the printed numbers and reuse the figures

Run these commands from this directory with the evaluation dependencies and Poppler installed.

~~~sh
python3 ../evaluation/verify.py
python3 check.py --figures-zip ../artifacts/Slay2Pilot-figures.zip
~~~

The first command checks the underlying counts and intervals. The second reads both PDFs and compares the printed rows with the two paired panels. It also checks the three probabilities printed in Figure 1 and all four rows of the stand-alone results table. Omit the ZIP option for verification alone. The optional archive contains the eight public figures in reading order and the stand-alone results table. Each has a vector PDF and a 400 dpi PNG.
