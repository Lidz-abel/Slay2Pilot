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


def export_figures(target):
    # An explicit list keeps player captures and the signed report out of the archive.
    target.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(target, "w", compression=ZIP_DEFLATED) as archive:
        for index, name in enumerate(FIGURES, start=1):
            source = HERE / "figures" / f"{name}.pdf"
            stem = f"Figure-{index:02d}-{name}"
            png = subprocess.check_output(["pdftocairo", "-png", "-singlefile", "-r", "400", source, "-"])
            archive.write(source, stem + ".pdf")
            archive.writestr(stem + ".png", png)
    print(f"Wrote {len(FIGURES)} PDF and PNG pairs to {target}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("papers", type=Path, nargs="*", default=[HERE / "report.pdf", HERE / "short.pdf"])
    parser.add_argument("--figures-zip", type=Path, help="Write vector PDFs and 400 dpi PNGs")
    args = parser.parse_args()
    for paper in args.papers:
        check(paper)
    if args.figures_zip:
        export_figures(args.figures_zip)
