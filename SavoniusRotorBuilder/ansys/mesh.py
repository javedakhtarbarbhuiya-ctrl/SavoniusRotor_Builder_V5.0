"""Meshes the CFD Parasolid in Ansys Fluent 2025 R2, started by the Savonius Rotor Builder.

usage: python mesh.py <CFD .x_t> <work folder> <output .msh.h5> <wall thickness mm> <coarse|medium|fine>
Prints LOG / RESULT / ERROR lines for the dashboard. Creating cancel.flag in the work folder stops the run.
"""
import glob, hashlib, json, os, re, shutil, subprocess, sys, threading, time

VERSION = "25.2"
ROOT = os.environ.get("AWP_ROOT252", "")
CELL_LIMIT = 1_000_000          # Ansys Student limit for Fluent
HERE = os.path.dirname(os.path.abspath(__file__))


def log(text): print("LOG " + text, flush=True)


class Stop(Exception): pass


def prepare(src, work, cancelled):
    """Returns the named geometry file and the sizes measured by SpaceClaim (metres)."""
    script, out, logfile, done = (os.path.join(work, n) for n in ("prep_run.py", "cfd.scdocx", "prep.log", "prepared.txt"))
    with open(os.path.join(HERE, "prep_geometry.py"), encoding="utf-8") as f: body = f.read()
    with open(src, "rb") as f: key = hashlib.sha256(f.read() + body.encode()).hexdigest()
    measured = lambda: [float(v) for v in next(l for l in open(logfile, encoding="utf-8") if l.startswith("DIM")).split()[1:]]
    if all(map(os.path.exists, (out, logfile, done))) and open(done).read() == key:
        log("This model is already prepared, continuing from there.")
        return out, measured()
    for old in (out, logfile, done):
        if os.path.exists(old): os.remove(old)
    copy = os.path.join(work, "source.x_t")     # SpaceClaim gets a path without spaces
    shutil.copyfile(src, copy); src = copy
    log("Preparing the geometry in SpaceClaim (about 2 minutes)...")
    with open(script, "w", encoding="utf-8") as f: f.write(f"SRC={src!r}\nOUT={out!r}\nLOG={logfile!r}\n" + body)
    exe = os.path.join(ROOT, "scdm", "SpaceClaim.exe")
    if not os.path.exists(exe): raise Stop("SpaceClaim was not found in " + (ROOT or "AWP_ROOT252 (not set)") + ".")
    p = subprocess.Popen([exe, "/RunScript=" + script, "/Headless=True", "/Splash=False", "/Welcome=False", "/ExitAfterScript=True"],
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    end = time.time() + 900
    while p.poll() is None:
        if cancelled() or time.time() > end:
            p.kill(); raise Stop("Cancelled." if cancelled() else "SpaceClaim did not finish within 15 minutes.")
        time.sleep(1)
    lines = open(logfile, encoding="utf-8").read().splitlines() if os.path.exists(logfile) else []
    if not lines or lines[-1] != "OK" or not os.path.exists(out):
        raise Stop("Geometry preparation failed: " + (lines[-1].replace("FAILED ", "") if lines else "SpaceClaim wrote no log."))
    with open(done, "w") as f: f.write(key)
    return out, measured()


def launch(work, cancelled, mode="meshing"):
    """Starts Fluent. The shared web licence is sometimes not ready, so a failed start is tried again."""
    import ansys.fluent.core as pyfluent
    for attempt in range(3):
        try:
            return pyfluent.launch_fluent(product_version=VERSION, mode=mode, precision="double", processor_count=4,
                                          ui_mode="no_gui_or_graphics", start_timeout=240, cwd=work, start_transcript=False)
        except Exception as ex:
            # Stop only the Fluent that this attempt started, found by its unique server-info file.
            tag = re.search(r"serverinfo-[\w-]+\.txt", str(ex))
            if tag:
                find = f"Get-CimInstance Win32_Process | ? {{ $_.Name -ne 'powershell.exe' -and $_.CommandLine -like '*{tag.group(0)}*' }} | % {{ $_.ProcessId }}"
                pids = subprocess.run(["powershell", "-NoProfile", "-Command", find], capture_output=True, text=True).stdout.split()
                for pid in pids: subprocess.run(["taskkill", "/PID", pid, "/T", "/F"], capture_output=True)
            reason = "\n".join(open(f, errors="replace").read() for f in glob.glob(os.path.join(work, "*.trn")))
            cause = "the Ansys licence was not available, possibly because another Ansys program is using it" if "licens" in reason.lower() else "it did not respond"
            if cancelled(): raise Stop("Cancelled.")
            if attempt == 2: raise Stop(f"Fluent did not start after 3 tries: {cause}. Check your internet connection and the Student licence.")
            log(f"Fluent did not start ({cause}). Waiting a minute, then trying again...")
            for _ in range(60):
                if cancelled(): raise Stop("Cancelled.")
                time.sleep(1)


def digest(path):
    with open(path, "rb") as f: return hashlib.file_digest(f, "sha256").hexdigest()


def sizes(dim, wall_mm, scale):
    d, _, volume, _, gap, _ = dim
    rotor = 0.0192 * d * 1000 * scale
    return {"rotor": rotor, "interface": max(1.2 * rotor, min(2.4 * rotor, 800 * gap)), "cage": 1.2 * rotor, "floater": 4 * rotor, "min": min(0.8 * rotor, 0.8 * wall_mm),
            "max": max(400 * d, 1000 * (volume / 150_000) ** (1 / 3)) * scale}


def mesh(session, geometry, z, text, walls):
    w = session.workflow
    w.InitializeWorkflow(WorkflowType="Watertight Geometry")
    task = w.TaskObject

    def run(name, **args):
        if args: task[name].Arguments.set_state(args)
        if task[name].Execute() is False: raise Stop(f"Fluent could not complete the step '{name}'. See the fluent .trn file in the Ansys folder.")

    log("Importing the geometry into Fluent...")
    run("Import Geometry", FileName=geometry.replace("\\", "/"), LengthUnit="mm")
    for label in walls + ["interface"]:
        t = task["Add Local Sizing"]
        t.Arguments.set_state({"AddChild": "yes", "BOIControlName": "size_" + label, "BOIExecution": "Face Size", "BOIFaceLabelList": [label],
                               "BOIGrowthRate": 1.2, "BOISize": z[label.split("_")[0]], "BOIZoneorLabel": "label"})
        if t.AddChildAndUpdate() is False: raise Stop("Fluent rejected the size for " + label + ".")
    log("Surface mesh: rotor {rotor:.1f} mm, interface {interface:.1f} mm, channel up to {max:.0f} mm...".format(**z))
    run("Generate the Surface Mesh", CFDSurfaceMeshControls={"MinSize": z["min"], "MaxSize": z["max"], "GrowthRate": 1.2,
        "SizeFunctions": "Curvature & Proximity", "CurvatureNormalAngle": 18, "CellsPerGap": 1})
    t = task["Describe Geometry"]
    t.UpdateChildTasks(SetupTypeChanged=False)
    t.Arguments.set_state({"SetupType": "The geometry consists of both fluid and solid regions and/or voids", "InvokeShareTopology": "No", "WallToInternal": "No"})
    t.UpdateChildTasks(SetupTypeChanged=True)
    run("Describe Geometry"); run("Update Boundaries")
    # No extra flow volumes: the closed space where the solid rotor was must stay empty.
    run("Create Regions", NumberOfFlowVolumes=0); run("Update Regions")
    t = task["Add Boundary Layers"]
    t.Arguments.set_state({"AddChild": "yes", "BLControlName": "bl_rotor", "OffsetMethodType": "smooth-transition", "NumberOfLayers": 3,
                           "FaceScope": {"GrowOn": "selected-labels", "RegionsType": "fluid-regions"}, "BlLabelList": walls})
    if t.AddChildAndUpdate() is False: raise Stop("Fluent rejected the boundary layers.")
    log("Volume mesh (this is the longest step)...")
    text.clear()
    run("Generate the Volume Mesh", VolumeFill="poly-hexcore", VolumeFillControls={"HexMaxCellLength": z["max"]})


def main():
    src, work, out, wall, quality = sys.argv[1], sys.argv[2], sys.argv[3], float(sys.argv[4]), sys.argv[5]
    os.makedirs(work, exist_ok=True); os.chdir(work)
    flag = os.path.join(work, "cancel.flag")
    for old in [flag] + glob.glob("*.trn"):
        if os.path.exists(old): os.remove(old)
    cancelled = lambda: os.path.exists(flag)
    started, session = time.time(), None
    try:
        geometry, dim = prepare(src, work, cancelled)
        log(f"Geometry ready: rotor {dim[0]*1000:.0f} mm across, {dim[1]*1000:.0f} mm high.")
        log("Starting Fluent (about 2 minutes)...")
        session = launch(work, cancelled)
        text = []
        session.transcript.register_callback(lambda s: text.append(s)); session.transcript.start(write_to_stdout=False)

        def watch():
            while True:
                time.sleep(2)
                if cancelled():
                    print("ERROR Cancelled.", flush=True)
                    try: session.force_exit()
                    finally: os._exit(2)
        threading.Thread(target=watch, daemon=True).start()

        walls = ["rotor_wall"] + (["cage_wall", "floater_wall"] if dim[5] else [])
        scale = {"coarse": 1.3, "medium": 1.0, "fine": 0.8}[quality]
        for attempt in range(3):
            z = sizes(dim, wall, scale)
            mesh(session, geometry, z, text, walls)
            time.sleep(2)
            report = "\n".join(text)
            open("volume_report.txt", "w", encoding="utf-8").write(report)
            found = re.findall(r"([\d,]+)\s+cells", report)
            cells = int(found[-1].replace(",", "")) if found else 0
            zones = set(re.findall(r"^\s*(\S+)\s+\d+\s+\d+\s+[\d.]+\s+\d+\s*$", report, re.M))
            if len(zones) != 2 or not all(any(n in x for x in zones) for n in ("rotating_fluid", "stationary_fluid")):
                raise Stop("The mesh should contain only the rotating and stationary water zones, but Fluent made: " + (", ".join(sorted(zones)) or "none") + ".")
            if cells <= CELL_LIMIT * 0.98: break
            scale *= 1.25
            if attempt == 2: raise Stop(f"The mesh still has {cells:,} cells, over the Student limit. Use Coarse or a smaller channel.")
            log(f"{cells:,} cells is over the Student limit of 1,000,000. Trying again with larger cells...")
        q = re.findall(r"orthogonal quality[^\d]*([\d.]+\d)", report, re.I)
        local = os.path.join(work, "SavoniusRotor.msh.h5")
        if os.path.exists(local): os.remove(local)
        session.tui.file.write_mesh("SavoniusRotor.msh.h5")
        if not os.path.exists(local): raise Stop("Fluent did not write the mesh file.")
        shutil.copyfile(local, out)
        with open(out + ".json", "w", encoding="utf-8") as f:   # read by solve.py for the report
            json.dump({"sha256": digest(out), "cells": cells, "quality": float(q[-1]) if q else None, "preset": quality,
                       "rotor_mm": round(z["rotor"], 2), "interface_mm": round(z["interface"], 2), "max_mm": round(z["max"], 1)}, f)
        print("RESULT " + json.dumps({"cells": cells, "quality": float(q[-1]) if q else None, "minutes": round((time.time() - started) / 60, 1),
              "rotor_mm": round(z["rotor"], 2), "file": out, "source_time": os.path.getmtime(src)}), flush=True)
        return 0
    except Exception as ex:
        message = " ".join(str(ex).split())[:500]
        if "licens" in message.lower(): message += " Check that the Ansys Student licence is valid and no other Ansys program is using it."
        print("ERROR " + (message or type(ex).__name__), flush=True)
        return 1
    finally:
        if session is not None:
            try: session.exit()
            except Exception: pass


if __name__ == "__main__":
    sys.exit(main())
