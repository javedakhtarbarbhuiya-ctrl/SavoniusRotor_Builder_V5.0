"""Runs the rotor in Ansys Fluent 2025 R2 as a steady frozen-rotor (MRF) case, started by the Savonius Rotor Builder.

usage: python solve.py <mesh .msh.h5> <work folder> <output folder> <options JSON file>
options: V (m/s), D, H (m, rotor diameter and blade height), plate, total (m, largest plate and full rotor height),
         tsr (list), iterations (limit per tip speed ratio), parameters (all dashboard inputs, for the report)
Prints LOG / RESULT / ERROR lines. Creating cancel.flag in the work folder stops the run.
"""
import datetime, glob, json, math, os, re, shutil, sys, threading, time
import flow_images, report
from mesh import Stop, digest, launch, log

RHO, MU = 998.2, 1.003e-3
STEP = 10        # iterations between torque readings
WINDOW = 6       # readings averaged for the result
SETTLED = 0.02   # torque spread over the window, relative to its mean


def setup(session, o):
    s = session.settings
    s.file.read_mesh(file_name="SavoniusRotor.msh.h5")
    bc, fluid = s.setup.boundary_conditions, s.setup.cell_zone_conditions.fluid
    zones = list(fluid.keys())
    rotating = [z for z in zones if "rotating_fluid" in z]
    if len(zones) != 2 or len(rotating) != 1: raise Stop("The mesh must have one rotating and one stationary water zone. Create the mesh again.")

    # The mesh must belong to the design on the dashboard, otherwise torque and Cp would be wrong.
    wall = [bc.wall["rotor_wall"]]
    size = lambda axis: session.fields.reduction.maximum(expression=axis, locations=wall) - session.fields.reduction.minimum(expression=axis, locations=wall)
    plate, total = size("x"), size("y")
    if abs(plate - o["plate"]) > 0.02 * o["plate"] or abs(total - o["total"]) > 0.02 * o["total"]:
        raise Stop(f"The mesh is for a rotor {plate*1000:.0f} mm across and {total*1000:.0f} mm high, but the dashboard inputs give "
                   f"{o['plate']*1000:.0f} x {o['total']*1000:.0f} mm. Set the matching inputs, or build and mesh the new design.")

    # Fluent imports the surface between the zones as a wall. Water has to pass through it.
    walls = [z for z in bc.wall.keys() if z.startswith("interface")]
    if walls: bc.set_zone_type(zone_list=[z for z in walls if not z.endswith("-shadow")], new_type="interior")
    if any(z.startswith("interface") for z in bc.wall.keys()): raise Stop("The surface between the rotating and stationary water is still closed.")
    bc.set_zone_type(zone_list=["side_left", "side_right", "top", "bottom"], new_type="symmetry")

    s.setup.models.viscous.model = "k-omega"
    s.setup.models.viscous.k_omega_model = "sst"
    s.setup.materials.database.copy_by_name(type="fluid", name="water-liquid")
    water = s.setup.materials.fluid["water-liquid"]
    water.density.value = RHO
    water.viscosity.value = MU
    for z in zones: fluid[z].general.material = "water-liquid"
    bc.velocity_inlet["inlet"].momentum.velocity_magnitude.value = o["V"]   # 5 % turbulence, viscosity ratio 10 (Fluent defaults)

    frame = fluid[rotating[0]].reference_frame
    frame.frame_motion = True
    # Flow is +X and the hollow side of each bucket faces it when the rotor turns from X towards Z, which is about -Y.
    frame.reference_frame_axis_direction = [0, -1, 0]
    torque = s.solution.report_definitions.moment
    torque.create("rotor_torque")
    torque["rotor_torque"].set_state({"zones": ["rotor_wall"], "mom_center": [0, 0, 0], "mom_axis": [0, -1, 0], "report_output_type": "Moment"})
    return s, frame


def mesh_info(mesh):
    info = {"sha256": digest(mesh)}
    try:
        with open(mesh + ".json", encoding="utf-8") as f: saved = json.load(f)
        if saved.get("sha256") == info["sha256"]: info = saved
    except (OSError, ValueError): pass   # mesh from an older version
    return info


def residuals(work):
    """Iteration and the six scaled residuals from the newest Fluent transcript."""
    rows = {}
    files = glob.glob(os.path.join(work, "*.trn"))
    if files:
        with open(max(files, key=os.path.getmtime), errors="replace") as f:
            for line in f:
                m = re.match(r"\s+(\d+)((?:\s+\d\.\d+e[+-]\d+){6})\s+\d+:\d\d:\d\d", line)
                if m: rows[int(m[1])] = [float(v) for v in m[2].split()]
    return rows


def solve(s, frame, o, tsr):
    omega = 2 * tsr * o["V"] / o["D"]
    frame.mrf_omega.value = omega
    limit = o["iterations"]
    log(f"TSR {tsr:g}: rotor speed {omega:.2f} rad/s ({omega*30/math.pi:.0f} rpm), up to {limit} iterations...")
    history, started, settled = [], time.time(), False
    stream = 0.5 * RHO * o["D"] * o["H"] * o["V"] ** 3
    while len(history) * STEP < limit:
        s.solution.run_calculation.iterate(iter_count=STEP)
        value = s.solution.report_definitions.compute(report_defs=["rotor_torque"])[0]["rotor_torque"][0]
        if not math.isfinite(value): raise Stop("The solution diverged. Try a finer mesh or a lower tip speed ratio.")
        history.append(value)
        n = len(history) * STEP
        log(f"  iteration {n}: torque {value:.5f} N·m, Cp {value*omega/stream:.3f} ({(time.time()-started)/n:.1f} s per iteration)")
        last = history[-WINDOW:]
        mean = sum(last) / len(last)
        settled = n >= 120 and max(last) - min(last) <= SETTLED * max(abs(mean), 0.01 * stream / omega)
        if settled: break
    last = history[-WINDOW:]
    mean = sum(last) / len(last)
    power = mean * omega
    return {"kind": "solve", "tsr": tsr, "omega": omega, "torque": mean, "spread": (max(last) - min(last)) / 2, "power": power, "cp": power / stream,
            "iterations": len(history) * STEP, "settled": settled, "minutes": round((time.time() - started) / 60, 1)}, history


def main():
    mesh, work, out, options = sys.argv[1:5]
    os.makedirs(work, exist_ok=True); os.chdir(work)
    flag = os.path.join(work, "cancel.flag")
    for old in [flag] + glob.glob("*.trn"):
        if os.path.exists(old): os.remove(old)
    cancelled = lambda: os.path.exists(flag)
    session = None
    try:
        with open(options, encoding="utf-8") as f: o = json.load(f)
        local = os.path.join(work, "SavoniusRotor.msh.h5")
        if os.path.normcase(os.path.abspath(mesh)) != os.path.normcase(local): shutil.copyfile(mesh, local)
        log("Starting the Fluent solver (about 2 minutes)...")
        session = launch(work, cancelled, "solver")

        def watch():
            while True:
                time.sleep(2)
                if cancelled():
                    print("ERROR Cancelled.", flush=True)
                    try: session.force_exit()
                    finally: os._exit(2)
        threading.Thread(target=watch, daemon=True).start()

        log("Setting up water, inlet, outlet and rotor...")
        s, frame = setup(session, o)
        s.solution.initialization.hybrid_initialize()
        info, before = mesh_info(mesh), 0
        for tsr in o["tsr"]:
            result, history = solve(s, frame, o, tsr)
            name = f"SavoniusRotor_TSR{tsr:g}"
            s.file.write_case_data(file_name=name + ".cas.h5")
            for ext in (".cas.h5", ".dat.h5"): shutil.move(os.path.join(work, name + ext), os.path.join(out, name + ext))
            result["file"] = os.path.join(out, name + ".cas.h5")
            flow = os.path.join(out, name + ".flow.npz")
            if os.path.exists(flow): os.remove(flow)
            try: flow_images.capture(session, flow, o["D"])
            except Exception as ex: log("The flow images could not be saved: " + " ".join(str(ex).split())[:300])
            rows = residuals(work)
            record = {"finished": datetime.datetime.now().isoformat(timespec="seconds"), "result": result, "step": STEP, "window": WINDOW, "history": history,
                      "residuals": [[n - before] + rows[n] for n in sorted(rows) if before < n <= before + result["iterations"]], "mesh": info,
                      "options": {k: o[k] for k in ("V", "D", "H", "plate", "total", "iterations")}, "parameters": o.get("parameters")}
            before += result["iterations"]
            with open(os.path.join(out, name + ".json"), "w", encoding="utf-8") as f: json.dump(record, f)
            print("RESULT " + json.dumps(result), flush=True)
        log("Making the figures, images and report...")
        try: report.create(out)
        except Exception as ex: log("The report could not be made: " + " ".join(str(ex).split())[:300])
        return 0
    except Exception as ex:
        print("ERROR " + (" ".join(str(ex).split())[:500] or type(ex).__name__), flush=True)
        return 1
    finally:
        if session is not None:
            try: session.exit()
            except Exception: pass


if __name__ == "__main__":
    sys.exit(main())
