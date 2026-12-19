"""Check the printed results and optionally export public figures for presentation.

Run with Python 3.10+ and Poppler. The evaluation verifier checks the raw
statistics. This check reads the rendered PDFs to catch stale figures, captions
or rows that accidentally mix the two independent confirmation panels.
"""
import argparse
import csv
import json
from pathlib import Path
import re
import subprocess
from zipfile import ZipFile, ZIP_DEFLATED

HERE = Path(__file__).resolve().parent
EVIDENCE = HERE.parent / "evaluation"
FIGURES = ("overview", "opening", "system", "scoring", "training-dynamics",
           "selection-and-search", "loopback-latency", "rank-reversals")


def records(filename):
    with (EVIDENCE / "data" / filename).open(encoding="utf-8", newline="") as file:
        return list(csv.DictReader(file))


def final_rows():
    arms = records("confirmation.csv")
    for panel, names in (("checkpoint", ("Earlier policy (raw)", "Selected EMA")),
                         ("search", ("Direct policy", "Selective search"))):
        paired, = [r for r in records("paired.csv") if r["panel"] == panel]
        runs = int(paired["pairs"])
        baseline, selected = [r for r in arms if r["independent_panel"] == panel]
        for name, arm, exclusive in zip(names, (baseline, selected), ("baseline_only", "candidate_only")):
            wins = int(paired["both_win"]) + int(paired[exclusive])
            if (wins, runs) != (int(arm["wins"]), int(arm["runs"])):
                raise ValueError(f"{panel} counts disagree for {name}")
            change = "Reference"
            if exclusive == "candidate_only":
                change = (f"+{100 * float(paired['difference']):.2f} "
                          f"[{100 * float(paired['lower_95']):.2f}, {100 * float(paired['upper_95']):.2f}]")
            yield (f"{name} {wins:,} / {runs:,} {wins/runs:.2%} "
                   f"{100 * float(arm['wilson_low_95']):.2f}–{100 * float(arm['wilson_high_95']):.2f}% {change}")


def check(path):
    text = subprocess.check_output(["pdftotext", "-layout", path, "-"], encoding="utf-8")
    if "??" in text or "[?]" in text:
        raise ValueError(f"Unresolved reference in {path.name}")
    lines = [" ".join(line.split()) for line in text.splitlines()]
    for row in final_rows():
        if sum(line.endswith(row) for line in lines) != 1:
            raise ValueError(f"Missing or duplicated in {path.name}: {row}")
    example = json.loads((EVIDENCE / "decision-example.json").read_text(encoding="utf-8"))
    front = " ".join(text.partition("\f")[0].split())
    for move in example["top_three"]:
        label = f"{move['action']} {move['probability']:.2%}"
        if label not in front:
            raise ValueError(f"Figure 1 does not match the demonstration: {label}")
    if f"Top 3 of {example['legal_choices']} legal actions" not in front:
        raise ValueError("Missing legal action count on the title page")
    print(f"{path.name} passed the Figure 1 and held-out table checks")


def check_companion():
    """Check each displayed row against the corresponding matched outcomes."""
    path = HERE / "figures" / "held-out.pdf"
    text = subprocess.check_output(["pdftotext", "-layout", path, "-"], encoding="utf-8")
    lines = [" ".join(line.split()) for line in text.splitlines()]
    if "2,048 unseen seeds" not in text or re.search(r"\bv[0-9]", text):
        raise ValueError("Unexpected seed count or version identifier in the results table")
    for panel, labels in (("checkpoint", ("Earlier policy (raw)", "Selected EMA")),
                          ("search", ("Direct policy", "Selective search"))):
        pair, = [r for r in records("paired.csv") if r["panel"] == panel]
        for name, key in zip(labels, ("baseline_only", "candidate_only")):
            wins = int(pair["both_win"]) + int(pair[key])
            rate = wins / int(pair["pairs"])
            gain = "Reference"
            if key == "candidate_only":
                delta, lo, hi = [100 * float(pair[k]) for k in ("difference", "lower_95", "upper_95")]
                gain = f"{delta:+.2f} [{lo:+.2f}, {hi:+.2f}]"
            if lines.count(f"{name} {wins:,} {rate:.2%} {gain}") != 1:
                raise ValueError(f"Incorrect result for {name} in {path.name}")
    search, = [r for r in records("paired.csv") if r["panel"] == "search"]
    net = int(search["candidate_only"]) - int(search["baseline_only"])
    if f"{net:+,} net wins" not in text:
        raise ValueError("Incorrect change in wins in the companion table")
    print(f"{path.name} passed the stand-alone table checks")


def export_figures(target):
    # An explicit list keeps player captures and the signed report out of the archive.
    target.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(target, "w", compression=ZIP_DEFLATED) as archive:
        items = [(name, f"Figure-{i:02d}-{name}") for i, name in enumerate(FIGURES, 1)]
        items.append(("held-out", "Table-held-out"))
        for name, stem in items:
            source = HERE / "figures" / f"{name}.pdf"
            png = subprocess.check_output(["pdftocairo", "-png", "-singlefile", "-r", "400", source, "-"])
            archive.write(source, stem + ".pdf")
            archive.writestr(stem + ".png", png)
    print(f"Wrote {len(FIGURES)} figures and the results table as PDF and PNG pairs to {target}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("papers", type=Path, nargs="*", default=[HERE / "report.pdf", HERE / "short.pdf"])
    parser.add_argument("--figures-zip", type=Path, help="Write vector PDFs and 400 dpi PNGs")
    args = parser.parse_args()
    for paper in args.papers:
        check(paper)
    check_companion()
    if args.figures_zip:
        export_figures(args.figures_zip)
