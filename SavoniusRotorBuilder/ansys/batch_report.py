"""Compares the designs of a batch. usage: python batch_report.py <batch folder>
Writes Batch_report.md and Batch_*.png/.pdf in <batch folder>/Comparison from the finished analyses
of the designs marked + in <batch folder>/batch_designs.txt."""
import datetime, glob, json, os, sys
import report
from report import BLUE, INK, MUTED, SERIES, STYLES, ct_of, log, table

MM = 1 / 25.4
MARKS = "os^Dv<>P"
SHAPE = [("N", "Buckets"), ("tw", "Twist (°)"), ("ov", "Overlap e/d"), ("AR", "H/D"), ("t", "Bucket thickness (mm)"), ("Dmm", "D (mm)")]


def main():
    try:
        root = sys.argv[1]
        out = os.path.join(root, "Comparison"); os.makedirs(out, exist_ok=True)
        for old in glob.glob(os.path.join(out, "Batch_*.p*")): os.remove(old)
        with open(os.path.join(root, "batch_designs.txt"), encoding="utf-8") as f: names = [n.strip() for n in f if n.strip()]
        designs, empty = [], []
        for line in names:
            ok, name = line[0] == "+", line[1:]
            if not ok: empty.append(name); continue
            try: designs.append((name, report.load(os.path.join(root, name))[0]))
            except (ValueError, OSError): empty.append(name)
        if not designs: raise ValueError("No design of this batch has a finished analysis.")
        made = figures(designs, out)
        path = os.path.join(out, "Batch_report.md")
        with open(path, "w", encoding="utf-8") as f: f.write(text(designs, empty, made))
        print("RESULT " + json.dumps({"kind": "batch", "file": path}), flush=True)
        return 0
    except Exception as ex:
        print("ERROR " + (" ".join(str(ex).split())[:500] or type(ex).__name__), flush=True)
        return 1


def figures(designs, out):
    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
    except ImportError:
        log("Figures need matplotlib. Run: python -m pip install matplotlib"); return []
    plt.rcParams.update({"font.family": "sans-serif", "font.sans-serif": ["Arial", "DejaVu Sans"], "font.size": 8, "axes.linewidth": 0.6, "axes.spines.top": False, "axes.spines.right": False,
        "axes.grid": True, "grid.color": "#e7e7e7", "grid.linewidth": 0.5, "axes.axisbelow": True, "axes.edgecolor": INK, "pdf.fonttype": 42, "legend.fontsize": 7, "xtick.labelsize": 7, "ytick.labelsize": 7})
    made = []

    def save(fig, name, caption):
        for ext in ("png", "pdf"): fig.savefig(os.path.join(out, f"{name}.{ext}"), dpi=600, facecolor="white")
        plt.close(fig); made.append((name, caption))

    quantities = (("Cp", "Power coefficient", "Power coefficient, $C_P$", "cp"), ("Torque", "Torque", "Torque (N·m)", "torque"))
    if any(len(runs) > 1 for _, runs in designs):
        for part in range(0, len(designs), 6):      # at most six lines in one graph
            some, tag = designs[part:part + 6], "" if len(designs) <= 6 else f"_{part // 6 + 1}"
            for key, title, label, value in quantities:
                fig, ax = plt.subplots(figsize=(140 * MM, 80 * MM), layout="constrained"); ax.axhline(0, color=MUTED, lw=0.6)
                for i, (name, runs) in enumerate(some):
                    x, y = [r["result"]["tsr"] for r in runs], [r["result"][value] for r in runs]
                    ax.plot(x, y, color=SERIES[i], ls=STYLES[i], lw=1.3, label=name, marker=MARKS[i], ms=4.5)
                    bad = [(a, b) for a, b, r in zip(x, y, runs) if not r["result"]["settled"]]
                    if bad: ax.plot(*zip(*bad), ls="none", marker=MARKS[i], ms=4.5, mfc="white", mec=SERIES[i], zorder=5)
                ax.set_xlabel("Tip speed ratio, $\\lambda$"); ax.set_ylabel(label)
                fig.legend(loc="outside right upper", frameon=False)
                save(fig, f"Batch_{key}_vs_TSR{tag}", f"{title} of each design against tip speed ratio. Hollow markers did not settle.")
    else:
        for key, title, label, value in quantities:
            fig, ax = plt.subplots(figsize=(140 * MM, max(40, 14 + 8 * len(designs)) * MM), layout="constrained")
            for i, (name, runs) in enumerate(designs):
                v, ok = runs[0]["result"][value], runs[0]["result"]["settled"]
                ax.barh(i, v, height=0.6, color=BLUE if ok else "white", edgecolor=BLUE, hatch=None if ok else "////", lw=0.8)
                ax.annotate(f"{v:.4f}", (v, i), xytext=(4 if v >= 0 else -4, 0), textcoords="offset points", va="center", ha="left" if v >= 0 else "right", fontsize=7, color=INK)
            ax.axvline(0, color=MUTED, lw=0.6); ax.set_yticks(range(len(designs)), [f"{n}, TSR {r[0]['result']['tsr']:g}" for n, r in designs])
            ax.invert_yaxis(); ax.grid(False, axis="y"); ax.margins(x=0.18); ax.set_xlabel(label)
            save(fig, f"Batch_{key}", f"{title} of each design. Hatched bars did not settle.")
    return made


def text(designs, empty, made):
    lines = ["# Savonius rotor: batch comparison", "", f"Created {datetime.datetime.now():%d %B %Y, %H:%M} from {len(designs)} design(s).", "", "## Check before using these values", "",
             "- These results come from the steady frozen-rotor method, which is not physical for a cross-flow rotor. They check that the process works; they are **not** suitable for choosing the best design or for publishing."]
    bad = [f"{n} (TSR {r['result']['tsr']:g})" for n, runs in designs for r in runs if not r["result"]["settled"]]
    if bad: lines.append("- The torque had **not settled** for: " + ", ".join(bad) + ".")
    if empty: lines.append("- No finished analysis for: " + ", ".join(empty) + ".")
    if len({round(r["options"]["V"], 6) for _, runs in designs for r in runs}) > 1: lines.append("- The designs were run at different water speeds.")
    known = [(k, t) for k, t in SHAPE if all(k in (runs[-1].get("parameters") or {}) for _, runs in designs)]
    lines += ["", "## Designs", "", table(["Design"] + [t for _, t in known] + ["Cells"], [[n] + [f"{float(runs[-1]['parameters'][k]):g}" for k, _ in known] + [f"{runs[-1]['mesh'].get('cells') or 0:,}"] for n, runs in designs]), "",
              "## Results", "", table(["Design", "TSR", "Torque (N·m)", "± half range", "Power (W)", "C_T", "C_P", "Iterations", "Settled"],
              [[n, f"{r['tsr']:g}", f"{r['torque']:.5f}", f"{r['spread']:.5f}", f"{r['power']:.4f}", f"{ct_of(r, x['options']):.4f}", f"{r['cp']:.4f}", r["iterations"], "yes" if r["settled"] else "**no**"]
               for n, runs in designs for x in runs for r in [x["result"]]]), ""]
    if made: lines += ["## Figures", ""]
    for i, (name, caption) in enumerate(made, 1): lines += [f"![Figure {i}]({name}.png)", "", f"**Figure {i}.** {caption}", ""]
    lines += ["Each design folder has its own Report folder with all parameters, graphs and CFD images.", ""]
    return "\n".join(lines)


if __name__ == "__main__":
    sys.exit(main())
