"""Makes the figures and the Markdown report from the finished analyses in the output folder.

usage: python report.py <output folder> [<options JSON file with the dashboard inputs>]
Reads SavoniusRotor_TSR*.json (written by solve.py), writes the Report folder. Only data from finished analyses is plotted.
"""
import datetime, glob, json, math, os, sys
import flow_images

RHO, MU = 998.2, 1.003e-3
BLUE, INK, MUTED, GRID = "#257de0", "#191919", "#555555", "#e7e7e7"
SERIES = ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17"]
RESIDUALS = ["continuity", "x-velocity", "y-velocity", "z-velocity", "k", "omega"]
STYLES = ["-", "--", "-.", ":", (0, (5, 1, 1, 1, 1, 1)), (0, (8, 2))]
MM = 1 / 25.4
INPUTS = [("N", "Number of buckets", ""), ("Dmm", "Rotor diameter D", "mm"), ("AR", "Aspect ratio H/D", ""), ("ov", "Overlap ratio e/d", ""),
          ("tw", "Bucket twist", "°"), ("t", "Bucket thickness", "mm"), ("bore", "Shaft bore", "mm"), ("hd", "Hub diameter (input)", "mm"),
          ("bd", "Bottom plate diameter", "mm"), ("bt", "Bottom plate thickness", "mm"), ("bb", "Bottom plate hole (0 = closed)", "mm"),
          ("td", "Top plate diameter", "mm"), ("tt", "Top plate thickness", "mm"), ("tb", "Top plate hole (0 = closed)", "mm")]
DOMAIN = [("UP", "Upstream clearance"), ("DN", "Downstream clearance"), ("SL", "Left side clearance"), ("SR", "Right side clearance"),
          ("BC", "Bottom clearance"), ("TC", "Top clearance"), ("RZC", "Rotating zone radial clearance"), ("RZA", "Rotating zone axial clearance")]


def log(text): print("LOG " + text, flush=True)


def load(folder):
    """The newest analysis and all others made with the same mesh, water speed and sizes, sorted by tip speed ratio."""
    runs = []
    for path in glob.glob(os.path.join(folder, "SavoniusRotor_TSR*.json")):
        with open(path, encoding="utf-8") as f: run = json.load(f)
        run["path"] = path
        runs.append(run)
    if not runs: raise ValueError("No finished analysis found in the output folder. Use Run analysis first.")
    key = lambda r: (r["mesh"]["sha256"], *(round(r["options"][k], 9) for k in ("V", "D", "H", "plate", "total")))
    newest = max(runs, key=lambda r: r["finished"])
    same = sorted((r for r in runs if key(r) == key(newest)), key=lambda r: r["result"]["tsr"])
    return same, [os.path.basename(r["path"]) for r in runs if key(r) != key(newest)]


def flow_file(run):
    path = run["path"][:-len(".json")] + ".flow.npz"
    return path if os.path.exists(path) else None


def ct_of(r, o): return r["torque"] / (0.25 * RHO * o["D"] ** 2 * o["H"] * o["V"] ** 2)


def figures(runs, folder):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    plt.rcParams.update({"font.family": "sans-serif", "font.sans-serif": ["Arial", "DejaVu Sans"], "font.size": 8, "axes.labelsize": 8, "xtick.labelsize": 7,
        "ytick.labelsize": 7, "legend.fontsize": 7, "axes.linewidth": 0.6, "axes.edgecolor": INK, "text.color": INK, "axes.labelcolor": INK, "xtick.color": INK,
        "ytick.color": INK, "xtick.major.width": 0.6, "ytick.major.width": 0.6, "axes.spines.top": False, "axes.spines.right": False, "axes.grid": True,
        "grid.color": GRID, "grid.linewidth": 0.5, "axes.axisbelow": True, "lines.linewidth": 1.4, "pdf.fonttype": 42, "axes.unicode_minus": True})
    made = []

    def save(fig, name, caption):
        for ext in ("png", "pdf"): fig.savefig(os.path.join(folder, f"{name}.{ext}"), dpi=600, facecolor="white")
        plt.close(fig)
        made.append((name, caption))

    o = runs[0]["options"]
    note = ("The rotor is frozen at one angular position (steady MRF). Bars show half the range of the torque over the averaged iterations, not experimental uncertainty.")
    if len(runs) >= 2:
        tsr = [r["result"]["tsr"] for r in runs]
        ct_scale = 0.25 * RHO * o["D"] ** 2 * o["H"] * o["V"] ** 2
        for name, label, what, factor in (
            ("Fig_Cp_vs_TSR", "Power coefficient, $C_P$", "Power coefficient", lambda t: t / ct_scale),
            ("Fig_Ct_vs_TSR", "Torque coefficient, $C_T$", "Torque coefficient", lambda t: 1 / ct_scale),
            ("Fig_Torque_vs_TSR", "Torque (N·m)", "Rotor torque", lambda t: 1),
            ("Fig_Power_vs_TSR", "Power (W)", "Rotor power", lambda t: 2 * t * o["V"] / o["D"])):
            y = [r["result"]["torque"] * factor(t) for r, t in zip(runs, tsr)]
            bar = [r["result"]["spread"] * factor(t) for r, t in zip(runs, tsr)]
            fig, ax = plt.subplots(figsize=(90 * MM, 68 * MM), layout="constrained")
            ax.axhline(0, color=MUTED, lw=0.6)
            ax.plot(tsr, y, color=BLUE, zorder=2)
            ax.errorbar(tsr, y, yerr=bar, fmt="none", ecolor=INK, elinewidth=0.7, capsize=2, zorder=3)
            done = [r["result"]["settled"] for r in runs]
            for want, face, text in ((True, BLUE, "Settled"), (False, "white", "Not settled")):
                pts = [(a, b) for a, b, d in zip(tsr, y, done) if d == want]
                if pts: ax.plot(*zip(*pts), ls="none", marker="o", ms=5, mfc=face, mec=BLUE, mew=1.2, label=text, zorder=4)
            if not all(done): ax.legend(frameon=False)
            ax.set_xlabel("Tip speed ratio, $\\lambda$"); ax.set_ylabel(label)
            ax.margins(x=0.06, y=0.12)
            save(fig, name, f"{what} against tip speed ratio at a water speed of {o['V']:g} m/s. {note}" + ("" if all(done) else " Hollow markers did not settle."))

    def panels(n, height):
        cols = 1 if n == 1 else 2
        rows = math.ceil(n / cols)
        fig, axes = plt.subplots(rows, cols, figsize=((90 if n == 1 else 180) * MM, (68 if n == 1 else height * rows) * MM), layout="constrained", squeeze=False)
        flat = list(axes.flat)
        for ax in flat[n:]: ax.remove()
        return fig, flat[:n]

    fig, axes = panels(len(runs), 55)
    for ax, r in zip(axes, runs):
        step, h = r["step"], r["history"]
        x = [step * (i + 1) for i in range(len(h))]
        first = x[-min(r["window"], len(x))]
        ax.axvspan(first, x[-1], color="#cce3fd", lw=0)
        ax.axhline(0, color=MUTED, lw=0.6)
        ax.plot(x, h, color=BLUE, marker="o", ms=2.5)
        ax.set_xlabel("Iteration"); ax.set_ylabel("Torque (N·m)")
        ax.set_title(f"$\\lambda$ = {r['result']['tsr']:g}", loc="left", fontsize=8)
        ax.set_xlim(0, x[-1] * 1.02)
    save(fig, "Fig_Torque_convergence", "Rotor torque during the steady solution. The shaded iterations are averaged for the reported torque.")

    shown = [r for r in runs if flow_file(r)]
    for r in shown:
        log(f"Drawing the flow images for tip speed ratio {r['result']['tsr']:g}...")
        flow_images.draw(plt, r, flow_file(r), save, r is shown[0])

    runs = [r for r in runs if r.get("residuals")]
    if runs:
        fig, axes = panels(len(runs), 60)
        for ax, r in zip(axes, runs):
            for i, name in enumerate(RESIDUALS):
                ax.semilogy([row[0] for row in r["residuals"]], [row[i + 1] for row in r["residuals"]], color=SERIES[i], ls=STYLES[i], lw=1.1, label=name)
            ax.set_xlabel("Iteration"); ax.set_ylabel("Scaled residual")
            ax.set_title(f"$\\lambda$ = {r['result']['tsr']:g}", loc="left", fontsize=8)
        handles, labels = axes[0].get_legend_handles_labels()
        fig.legend(handles, labels, loc="outside upper center", ncols=3 if len(runs) == 1 else 6, frameon=False, handlelength=2.6)
        save(fig, "Fig_Residuals", "Scaled residuals of the steady solution.")
    return made


def table(head, rows):
    cell = lambda v: str(v).replace("|", "\\|")
    return "\n".join(["| " + " | ".join(head) + " |", "|" + " --- |" * len(head)] + ["| " + " | ".join(map(cell, r)) + " |" for r in rows])


def markdown(runs, left_out, made, dashboard, problem):
    o, mesh = runs[-1]["options"], runs[-1]["mesh"]
    p, from_run = next(((r["parameters"], True) for r in sorted(runs, key=lambda r: r["finished"], reverse=True) if r.get("parameters")), (None, False))
    if p is None and dashboard:
        near = lambda a, b: abs(a - b) <= 1e-6 * max(abs(a), abs(b))
        if near(dashboard["Dmm"] / 1000, o["D"]) and near(dashboard["AR"] * dashboard["Dmm"] / 1000, o["H"]) and near(dashboard["V"], o["V"]) and \
           near(max(dashboard["bd"], dashboard["td"]) / 1000, o["plate"]): p = dashboard
    results = [r["result"] for r in runs]
    out = ["# Savonius rotor: CFD parameters and results", "", f"Created {datetime.datetime.now():%d %B %Y, %H:%M} by Savonius Rotor Builder from {len(runs)} finished analysis run(s).", ""]

    warn = []
    bad = [f"{r['tsr']:g}" for r in results if not r["settled"]]
    if bad: warn.append(f"The torque had **not settled** at tip speed ratio {', '.join(bad)}. Run again with a higher iteration limit before using these values.")
    bad = [f"{r['tsr']:g}" for r in results if r["torque"] <= 0]
    if bad: warn.append(f"The torque is **zero or negative** at tip speed ratio {', '.join(bad)}: there the water brakes the rotor, so no useful power is produced.")
    last = [(r["result"]["tsr"], r["residuals"][-1][1]) for r in runs if r.get("residuals")]
    bad = [f"{t:g} ({c:.1e})" for t, c in last if c > 1e-3]
    if bad: warn.append(f"The final continuity residual is above the common target of 1e-3 at tip speed ratio {', '.join(bad)}.")
    if len(runs) < 2: warn.append("Only one tip speed ratio has been analysed, so there are no performance curves yet. Run all six tip speed ratios to get them.")
    warn += ["The steady frozen-rotor method turns the passing water inside the whole rotating zone, which is not physical for a cross-flow rotor. It can be seen as a ring in the vorticity image. Treat torque and flow images as a check of the setup, not as results.",
             "The rotor is frozen at **one** angular position. The torque of a Savonius rotor changes strongly with angle, so these values are not cycle averages. A transient sliding-mesh run is the usual basis for published performance values.",
             "This report does not show mesh independence or a comparison with experiments. Both are normally expected in a paper."]
    out += ["## Check before publishing", ""] + ["- " + w for w in warn] + [""]

    out += ["## Results", "", table(["Tip speed ratio", "Rotor speed (rad/s)", "Rotor speed (rpm)", "Torque (N·m)", "± half range (N·m)", "Power (W)", "C_T", "C_P", "Iterations", "Settled"],
        [[f"{r['tsr']:g}", f"{r['omega']:.3f}", f"{r['omega']*30/math.pi:.1f}", f"{r['torque']:.5f}", f"{r['spread']:.5f}", f"{r['power']:.4f}", f"{ct_of(r, o):.4f}", f"{r['cp']:.4f}",
          r["iterations"], "yes" if r["settled"] else "**no**"] for r in results]), "",
        f"Torque is the mean of the last {runs[-1]['window']} readings, taken every {runs[-1]['step']} iterations. Positive torque drives the rotor.", "",
        "- Rotor speed: ω = 2 λ V / D", "- Power: P = T ω", "- Torque coefficient: C_T = T / (0.25 ρ D² H V²)", "- Power coefficient: C_P = P / (0.5 ρ D H V³) = λ C_T", ""]

    out += ["## Rotor geometry", ""]
    rows = []
    if p:
        d = p["Dmm"] / (2 - p["ov"])
        rows = [[a, f"{p[k]:g} {u}".replace(" °", "°").strip()] for k, a, u in INPUTS]
        rows += [["Bucket diameter d = D / (2 - e/d)", f"{d:.3f} mm"], ["Overlap distance e", f"{p['ov']*d:.3f} mm"]]
    else: rows = [["Rotor diameter D", f"{o['D']*1000:g} mm"]]
    rows += [["Blade height H", f"{o['H']*1000:g} mm"], ["Height including plates", f"{o['total']*1000:g} mm"], ["Swept area D × H", f"{o['D']*o['H']:.6f} m²"]]
    out += [table(["Parameter", "Value"], rows), ""]
    if p and not from_run: out += ["These inputs were read from the dashboard when this report was made; the analysis itself recorded only D, H, the plate diameter and the full height.", ""]
    elif not p: out += ["The other rotor inputs were not recorded with this analysis, and the dashboard inputs at the time of this report are for a different design.", ""]
    if p: out += ["The mesh was checked against the plate diameter and full height only. Confirm that the other inputs are those of the model that was meshed.", ""]

    out += ["## Fluid and operating conditions", "", table(["Parameter", "Value"], [["Fluid", "Water, incompressible, single phase"], ["Density ρ", f"{RHO} kg/m³"], ["Dynamic viscosity μ", f"{MU} Pa·s"],
        ["Water speed V", f"{o['V']:g} m/s along +X"], ["Reynolds number ρ V D / μ", f"{RHO*o['V']*o['D']/MU:.3e}"], ["Power in the water stream 0.5 ρ D H V³", f"{0.5*RHO*o['D']*o['H']*o['V']**3:.4f} W"]]), ""]

    out += ["## Fluid domain and boundaries", ""]
    if p:
        ro, hgt = max(p["bd"], p["td"]) / 2, p["AR"] * p["Dmm"] + p["bt"] + p["tt"]
        length, width, height = 2 * ro + p["UP"] + p["DN"], 2 * ro + p["SL"] + p["SR"], hgt + p["BC"] + p["TC"]
        out += [table(["Parameter", "Value"], [[a, f"{p[k]:g} mm"] for k, a in DOMAIN] + [["Domain length × width × height", f"{length:g} × {width:g} × {height:g} mm"],
            ["Rotating zone diameter", f"{2*(ro+p['RZC']):g} mm"], ["Rotating zone height", f"{hgt+2*p['RZA']:g} mm"], ["Blockage ratio D H / (width × height)", f"{100*p['Dmm']**2*p['AR']/(width*height):.3f} %"]]), ""]
    out += [table(["Boundary", "Condition"], [["Inlet", f"Velocity inlet, {o['V']:g} m/s, Fluent default turbulence (5 % intensity, viscosity ratio 10)"], ["Outlet", "Pressure outlet, Fluent default (0 Pa gauge)"],
        ["Sides, top and bottom", "Symmetry"], ["Rotor", "No-slip wall, rotating with the inner zone"], ["Between the zones", "Interior faces (shared mesh)"]]), ""]

    known = lambda k, f="{}": f.format(mesh[k]) if mesh.get(k) is not None else "not recorded"
    out += ["## Mesh", "", table(["Parameter", "Value"], [["Type", "Poly-hexcore"], ["Cells", known("cells", "{:,}")], ["Minimum orthogonal quality", known("quality", "{:.3f}")], ["Preset", known("preset")],
        ["Rotor surface size", known("rotor_mm", "{} mm")], ["Interface surface size", known("interface_mm", "{} mm")], ["Largest cell size", known("max_mm", "{} mm")], ["Boundary layers on the rotor", "3, smooth transition"],
        ["y+ on the rotor, mean / largest", "; ".join(f"{a:.1f} / {b:.1f} (λ = {t:g})" for t, (a, b) in ((r["result"]["tsr"], flow_images.yplus(flow_file(r))) for r in runs if flow_file(r))) or "not recorded"]]), ""]

    out += ["## Solver", "", table(["Setting", "Value"], [["Program", "Ansys Fluent 2025 R2 Student, double precision, 4 processes"], ["Time", "Steady"], ["Rotation", "Moving reference frame (frozen rotor), axis −Y"],
        ["Turbulence model", "SST k-ω"], ["Schemes and relaxation", "Fluent defaults, not changed"], ["Start", "Hybrid initialization; each further tip speed ratio in the same run starts from the previous solution"],
        ["Stop rule", f"At least 120 iterations and torque within 2 % over {runs[-1]['window']} readings, or the iteration limit"], ["Iteration limit", ", ".join(sorted({f"{r['options']['iterations']:g}" for r in runs}))]]), ""]

    if last:
        out += ["### Final scaled residuals", "", table(["Tip speed ratio"] + RESIDUALS, [[f"{r['result']['tsr']:g}"] + [f"{v:.2e}" for v in r["residuals"][-1][1:]] for r in runs if r.get("residuals")]), ""]
    if made:
        out += ["## Figures", "", "PNG files are 600 dpi. The PDF files with the same names are vector graphics, which most journals prefer; the coloured areas of the flow images are 600 dpi inside them.", ""]
        for i, (name, caption) in enumerate(made, 1): out += [f"![Figure {i}]({name}.png)", "", f"**Figure {i}.** {caption}", ""]
    if problem: out += ["## Figures", "", problem, ""]
    out += ["## Torque history (N·m)", ""]
    n = max(len(r["history"]) for r in runs)
    out += [table(["Iteration"] + [f"λ = {r['result']['tsr']:g}" for r in runs], [[runs[0]["step"] * (i + 1)] + [f"{r['history'][i]:.5f}" if i < len(r["history"]) else "" for r in runs] for i in range(n)]), ""]
    if any(r.get("recovered") for r in runs): out += ["The history of at least one run was recovered from its Fluent transcript.", ""]
    if left_out: out += ["Left out because the mesh, water speed or rotor size differs: " + ", ".join(sorted(left_out)) + ".", ""]
    return "\n".join(out)


def create(out, dashboard=None):
    runs, left_out = load(out)
    folder = os.path.join(out, "Report")
    os.makedirs(folder, exist_ok=True)
    for old in glob.glob(os.path.join(folder, "Fig_*.p*")) + glob.glob(os.path.join(folder, "Img_*.p*")): os.remove(old)
    made, problem = [], ""
    try: made = figures(runs, folder)
    except ImportError:
        problem = "Figures need matplotlib. Run: python -m pip install matplotlib"
        log(problem)
    path = os.path.join(folder, "SavoniusRotor_results.md")
    with open(path, "w", encoding="utf-8") as f: f.write(markdown(runs, left_out, made, dashboard, problem))
    print("RESULT " + json.dumps({"kind": "report", "file": path, "figures": len(made), "runs": len(runs), "unsettled": sum(not r["result"]["settled"] for r in runs)}), flush=True)


def main():
    try:
        dashboard = None
        if len(sys.argv) > 2:
            with open(sys.argv[2], encoding="utf-8") as f: dashboard = json.load(f).get("parameters")
        create(sys.argv[1], dashboard)
        return 0
    except Exception as ex:
        print("ERROR " + (" ".join(str(ex).split())[:500] or type(ex).__name__), flush=True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
