"""CFD images for the report. solve.py saves the flow on two planes and the rotor (capture); report.py draws them (draw)."""
import numpy as np

FIELDS = {"speed": "velocity-magnitude", "u": "x-velocity", "v": "y-velocity", "w": "z-velocity", "p": "pressure", "vort": "y-vorticity"}
UP, DOWN, SIDE = 2.0, 8.0, 2.5      # saved region around the rotor, in rotor diameters


def capture(session, path, diameter):
    """Saves a horizontal plane at mid-height, a vertical plane through the axis and the rotor surface."""
    from ansys.fluent.core.fields.field_data.requests import ScalarFieldDataRequest, SurfaceDataType, SurfaceFieldDataRequest
    data = session.fields.field_data
    planes = session.settings.results.surfaces.plane_surface

    def shape(name):
        s = data.get_field_data(SurfaceFieldDataRequest(surfaces=[name], data_types=[SurfaceDataType.Vertices, SurfaceDataType.FacesConnectivity], flatten_connectivity=True))[name]
        return np.asarray(s.vertices, float), np.asarray(s.connectivity)

    def scalar(name, field, node=True):
        return np.asarray(data.get_field_data(ScalarFieldDataRequest(surfaces=[name], field_name=field, node_value=node))[name], float)

    out = {}
    points, faces = shape("rotor_wall")
    middle = (points[:, 1].min() + points[:, 1].max()) / 2
    out.update(wall_points=points, wall_faces=faces, wall_p=scalar("rotor_wall", "pressure"), wall_yplus=scalar("rotor_wall", "y-plus", False), middle=middle)
    for name, state in (("horizontal", {"method": "zx-plane", "y": float(middle)}), ("vertical", {"method": "xy-plane", "z": 0.0})):
        surface = "report_" + name
        if surface not in planes.keys(): planes.create(surface)
        planes[surface].set_state(state)
        points, faces = shape(surface)
        side = points[:, 2] if name == "horizontal" else points[:, 1] - middle
        near = (points[:, 0] > -UP * diameter) & (points[:, 0] < DOWN * diameter) & (abs(side) < SIDE * diameter)
        polygons = [f for f in split(faces) if near[f].any()]
        used = np.unique(np.concatenate(polygons))
        new = np.full(len(points), -1); new[used] = np.arange(len(used))
        out[name + "_points"] = points[used]
        out[name + "_faces"] = np.concatenate([np.r_[len(f), new[f]] for f in polygons])
        for key, field in FIELDS.items(): out[name + "_" + key] = scalar(surface, field)[used]
    np.savez_compressed(path, **{k: v.astype("float32") if np.asarray(v).dtype.kind == "f" else v for k, v in out.items()})


def split(flat):
    """Polygons from Fluent's flat list: count, node, node, ..., count, ..."""
    polygons, i = [], 0
    while i < len(flat):
        polygons.append(flat[i + 1:i + 1 + flat[i]]); i += 1 + flat[i]
    return polygons


def yplus(path):
    with np.load(path) as f: return float(f["wall_yplus"].mean()), float(f["wall_yplus"].max())


def draw(plt, run, path, save, first):
    from matplotlib.collections import PolyCollection
    from matplotlib.path import Path
    from matplotlib.tri import LinearTriInterpolator, Triangulation
    from mpl_toolkits.mplot3d.art3d import Poly3DCollection
    with np.load(path) as f: d = {k: f[k] for k in f.files}
    o, tsr = run["options"], run["result"]["tsr"]
    D, V, q = o["D"], o["V"], 0.5 * 998.2 * o["V"] ** 2
    tag = f"_TSR{tsr:g}"
    state = f" λ = {tsr:g}, V = {V:g} m/s, steady frozen rotor." + ("" if run["result"]["settled"] else " The solution had not settled, so this is not a final flow field.")
    mm = 1 / 25.4

    def plane(name):
        pts = d[name + "_points"]
        polygons = split(d[name + "_faces"])
        xy = np.c_[pts[:, 0], pts[:, 2] if name == "horizontal" else pts[:, 1] - d["middle"]] / D
        tris = np.array([(f[0], f[i], f[i + 1]) for f in polygons for i in range(1, len(f) - 1)])
        a, b, c = xy[tris[:, 0]], xy[tris[:, 1]], xy[tris[:, 2]]
        area = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (b[:, 1] - a[:, 1])
        return xy, polygons, Triangulation(xy[:, 0], xy[:, 1], tris[abs(area) > 1e-12])

    def field(name, tri, values, limits, window, label, cmap, extend, file, caption, streams=None, height=76):
        fig, ax = plt.subplots(figsize=(120 * mm, height * mm), layout="constrained")
        ax.set_facecolor("#8a8a8a"); ax.grid(False)     # the solid rotor is empty in the mesh and shows as grey
        image = ax.tripcolor(tri, values, shading="gouraud", cmap=cmap, vmin=limits[0], vmax=limits[1], rasterized=True)
        x0, x1, y0, y1 = window
        if streams is not None:
            gx, gy = np.meshgrid(np.linspace(x0, x1, 260), np.linspace(y0, y1, 200))
            water = np.zeros(gx.shape, bool)        # grid points inside a water polygon, not in the solid rotor
            for f in polygons:
                low, high = xy[f].min(0), xy[f].max(0)
                i0, i1 = np.searchsorted(gx[0], (low[0], high[0])); j0, j1 = np.searchsorted(gy[:, 0], (low[1], high[1]))
                if i1 > i0 and j1 > j0:
                    box = np.s_[j0:j1, i0:i1]
                    water[box] |= Path(xy[f]).contains_points(np.c_[gx[box].ravel(), gy[box].ravel()]).reshape(j1 - j0, i1 - i0)
            whole = Triangulation(xy[:, 0], xy[:, 1])   # Fluent's cut polygons can overlap slightly, which the interpolator does not accept
            a, b = (np.ma.array(LinearTriInterpolator(whole, s)(gx, gy), mask=~water) for s in streams)
            ax.streamplot(gx[0], gy[:, 0], a, b, color=(1, 1, 1, 0.75), linewidth=0.45, arrowsize=0.5, density=1.2, broken_streamlines=False)
        ax.set_xlim(x0, x1); ax.set_aspect("equal")
        ax.set_xlabel("$x/D$")
        if name == "horizontal": ax.set_ylim(y1, y0); ax.set_ylabel("$z/D$")    # seen from above: +z points down
        else: ax.set_ylim(y0, y1); ax.set_ylabel("$y/D$")
        for side in ("top", "right"): ax.spines[side].set_visible(True)
        bar = fig.colorbar(image, ax=ax, extend=extend, shrink=0.9, aspect=22, pad=0.02); bar.set_label(label); bar.outline.set_linewidth(0.6)
        save(fig, file + tag, caption + state)

    above = " Seen from above; the flow is from left to right, the rotor turns clockwise and the solid rotor is grey."
    xy, polygons, tri = plane("horizontal")
    near, wake = (-1.2, 1.8, -1.1, 1.1), (-1.5, 7.0, -1.8, 1.8)
    speed = "Velocity magnitude, $|V|/V_\\infty$"
    field("horizontal", tri, d["horizontal_speed"] / V, (0, 1.8), near, speed, "viridis", "max", "Img_Velocity", "Velocity magnitude and streamlines at rotor mid-height." + above,
          (d["horizontal_u"], d["horizontal_w"]))
    field("horizontal", tri, d["horizontal_p"] / q, (-2, 2), near, "Pressure coefficient, $C_p$", "RdBu_r", "both", "Img_Pressure",
          "Pressure coefficient p / (0.5 ρ V²), gauge pressure relative to the outlet, at rotor mid-height." + above)
    field("horizontal", tri, d["horizontal_vort"] * D / V, (-20, 20), near, "Vorticity, $\\omega_y D/V_\\infty$", "PuOr_r", "both", "Img_Vorticity", "Vorticity about the rotor axis at rotor mid-height." + above + " A ring at the edge of the rotating zone comes from the frozen-rotor method, not from the real flow.")
    field("horizontal", tri, d["horizontal_speed"] / V, (0, 1.8), wake, speed, "viridis", "max", "Img_Wake", "Wake behind the rotor: velocity magnitude at rotor mid-height." + above, height=58)
    vxy, _, vtri = plane("vertical")
    field("vertical", vtri, d["vertical_speed"] / V, (0, 1.8), (-1.5, 4.0, -1.6, 1.6), speed, "viridis", "max", "Img_Velocity_vertical",
          "Velocity magnitude on the vertical plane through the rotor axis (z = 0). The flow is from left to right; the solid rotor is grey.", height=72)

    # Rotor surface, with Y up
    pts = d["wall_points"]; pts = np.c_[pts[:, 0], -pts[:, 2], pts[:, 1] - d["middle"]] / D
    wall = split(d["wall_faces"])
    shapes = [pts[f] for f in wall]

    def rotor(ax, azimuth, **style):
        ax.add_collection3d(Poly3DCollection(shapes, rasterized=True, **style))
        half = abs(pts).max(0)
        ax.set_xlim(-half[0], half[0]); ax.set_ylim(-half[1], half[1]); ax.set_zlim(-half[2], half[2])
        ax.set_box_aspect(half, zoom=1.05); ax.set_proj_type("ortho"); ax.view_init(elev=18, azim=azimuth); ax.set_axis_off()

    from matplotlib import cm, colors
    norm, cmap = colors.Normalize(-3, 3), plt.get_cmap("RdBu_r")
    value = np.array([d["wall_p"][f].mean() for f in wall]) / q
    fig, axes = plt.subplots(1, 2, figsize=(150 * mm, 88 * mm), subplot_kw={"projection": "3d"}, layout="constrained")
    for ax, azimuth, title in zip(axes, (-150, 30), ("(a) Upstream side", "(b) Downstream side")):
        rotor(ax, azimuth, facecolors=cmap(norm(value)), edgecolors=cmap(norm(value)), linewidths=0.15)
        ax.set_title(title, fontsize=8, y=1.09)
    bar = fig.colorbar(cm.ScalarMappable(norm, cmap), ax=axes, extend="both", shrink=0.8, aspect=24); bar.set_label("Pressure coefficient, $C_p$")
    save(fig, "Img_Rotor_pressure" + tag, "Pressure coefficient on the rotor surface." + state)

    if first:
        fig = plt.figure(figsize=(180 * mm, 84 * mm), layout="constrained")
        grid = fig.add_gridspec(1, 2, width_ratios=(1, 1.5))
        ax = fig.add_subplot(grid[0], projection="3d")
        rotor(ax, -150, facecolors="#dfe7ef", edgecolors="#33414f", linewidths=0.12)
        ax.set_title("(a) Rotor surface", fontsize=8, y=1.09)
        ax = fig.add_subplot(grid[1]); ax.grid(False)
        ax.add_collection(PolyCollection([xy[f] for f in polygons], facecolors="white", edgecolors="#33414f", linewidths=0.18))
        ax.set_facecolor("#b9c4cf"); ax.set_aspect("equal"); ax.set_xlim(-1.2, 1.4); ax.set_ylim(1.1, -1.1)
        ax.set_xlabel("$x/D$"); ax.set_ylabel("$z/D$"); ax.set_title("(b) Section at rotor mid-height", fontsize=8)
        save(fig, "Img_Mesh", "Computational mesh: (a) rotor surface and (b) section at rotor mid-height, seen from above. The solid rotor is grey.")
