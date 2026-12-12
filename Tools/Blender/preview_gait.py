"""Preview a semantic gait JSON on the RSG German Shepherd in Blender (headless).

blender -b --factory-startup --python preview_gait.py -- <gait.json> <out_prefix> [view=side|car|front] [frames=17] [fps=30] [mirror=0]

Mirrors the math in Assets/DogRace/Editor/GaitMath.cs:
  model axes: forward, up, left.  R = Yaw * Roll * Pitch.
  bone basis rotation = W^-1 * R * W   (W = rest orientation in model space)
  abs pitch -> relative = abs - sum(ancestor effective pitch)
Also applies the tail skin-weight fix (each tail group shifted to its proper joint).
"""
import bpy, sys, json, math, mathutils
from mathutils import Vector, Quaternion, Matrix

MESH = "D:/PersonalProjects/dog-race/Assets/RSG_DogsPack/HDRP/Models/SK_GermanShepherd_01.fbx"
TAIL_FIX = {"DEF-spine.003": "DEF-spine.004", "DEF-spine.002": "DEF-spine.003",
            "DEF-spine.001": "DEF-spine.002", "DEF-spine": "DEF-spine.001"}


def catmull(pts, t):
    """cyclic Catmull-Rom over [0,1)"""
    if len(pts) == 1:
        return pts[0][1]
    t %= 1.0
    n = len(pts)
    i = max(k for k in range(n) if pts[k][0] <= t) if t >= pts[0][0] else n - 1
    def P(k):
        k2 = k % n
        wrap = (k - k2) // n
        return pts[k2][0] + wrap, pts[k2][1]
    t0, v0 = P(i - 1); t1, v1 = P(i); t2, v2 = P(i + 1); t3, v3 = P(i + 2)
    tt = t if t >= t1 else t + 1
    u = (tt - t1) / (t2 - t1) if t2 != t1 else 0
    # non-uniform tangents
    m1 = (v2 - v0) / (t2 - t0) * (t2 - t1)
    m2 = (v3 - v1) / (t3 - t1) * (t2 - t1)
    u2, u3 = u * u, u * u * u
    return (2*u3 - 3*u2 + 1)*v1 + (u3 - 2*u2 + u)*m1 + (-2*u3 + 3*u2)*v2 + (u3 - u2)*m2


def eval_terms(curves, terms, p):
    return sum(sc * catmull(curves[c], p - off) for c, off, sc in terms) if terms else 0.0


def mirror_name(n):
    return n[:-2] + (".R" if n.endswith(".L") else ".L") if n.endswith((".L", ".R")) else n


def load_gait(path):
    """Same overlay rules as GaitDefinition.Load (base / curves / channels / replace / add)."""
    import os
    src = json.load(open(path))
    if "base" in src:
        g = load_gait(os.path.join(os.path.dirname(path), src["base"]))
    else:
        g = {"period": 0.2857, "curves": {}, "channels": {}}
    if "period" in src: g["period"] = src["period"]
    g["curves"].update(src.get("curves", {}))
    def merge(block, replace):
        for bone, o in block.items():
            dst = g["channels"].setdefault(bone, {})
            if "abs" in o: dst["abs"] = o["abs"]
            for n in ("pitch", "roll", "yaw", "up", "fwd"):
                if n in o:
                    dst[n] = list(o[n]) if replace else dst.get(n, []) + list(o[n])
    merge(src.get("channels", {}), True)
    merge(src.get("replace", {}), True)
    merge(src.get("add", {}), False)
    return g


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    gait = load_gait(argv[0])
    out = argv[1]
    opts = dict(a.split("=") for a in argv[2:])
    view = opts.get("view", "side"); frames = int(opts.get("frames", 17)); fps = float(opts.get("fps", 30))
    mirror = opts.get("mirror", "0") == "1"
    cycles = float(opts.get("cycles", 2))

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=MESH)
    rig = [o for o in bpy.data.objects if o.type == 'ARMATURE'][0]
    mesh = [o for o in bpy.data.objects if o.type == 'MESH'][0]
    # tail weight fix
    vg = mesh.vertex_groups
    for v in mesh.data.vertices:
        moved = []
        for g in v.groups:
            n = vg[g.group].name
            if n in TAIL_FIX:
                moved.append((n, g.weight))
        for n, w in moved:
            vg[n].remove([v.index]); vg[TAIL_FIX[n]].add([v.index], w, 'ADD')
    # flank fix: hind-thigh influence on high verts far (fore/aft) from the hip joint -> pelvis
    s = rig.matrix_world.to_scale()[0]
    inv = rig.matrix_world.inverted() @ mesh.matrix_world
    def sstep(a, b, x):
        t = max(0.0, min(1.0, (x - a) / (b - a))); return t * t * (3 - 2 * t)
    for bn in ("DEF-thigh.L", "DEF-thigh.R"):
        j = rig.data.bones[bn].head_local
        gi = vg[bn].index
        for v in mesh.data.vertices:
            for g in v.groups:
                if g.group != gi or g.weight <= 0: continue
                co = inv @ v.co
                dz = (co.z - j.z) * s; dh = abs(co.y - j.y) * s
                k = sstep(-0.10, -0.02, dz) * sstep(0.03, 0.09, dh)
                if k > 0:
                    w = g.weight
                    vg[bn].add([v.index], w * (1 - k), 'REPLACE')
                    vg["DEF-spine.004"].add([v.index], w * k, 'ADD')

    # model axes in armature space: forward=-Y, up=+Z, left=+X
    AX_P, AX_R, AX_Y = Vector((-1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))
    UP, FWD = Vector((0, 0, 1)), Vector((0, -1, 0))
    to_arm = rig.matrix_world.inverted().to_3x3()
    curves, chans = gait["curves"], gait["channels"]
    bones = rig.data.bones
    order = []
    def visit(b):
        order.append(b); [visit(c) for c in b.children]
    [visit(b) for b in bones if b.parent is None]

    def pose_at(p):
        eff_pitch = {}
        for b in order:
            src = mirror_name(b.name) if mirror else b.name
            ch = chans.get(src, {})
            sgn = -1.0 if mirror else 1.0
            pitch = eval_terms(curves, ch.get("pitch"), p)
            roll = sgn * eval_terms(curves, ch.get("roll"), p)
            yaw = sgn * eval_terms(curves, ch.get("yaw"), p)
            anc = eff_pitch.get(b.parent.name, 0.0) if b.parent else 0.0
            if ch.get("abs"):
                pitch -= anc
            eff_pitch[b.name] = anc + pitch
            R = (Quaternion(AX_Y, math.radians(yaw)) @ Quaternion(AX_R, math.radians(roll))
                 @ Quaternion(AX_P, math.radians(pitch)))
            W = b.matrix_local.to_quaternion()
            pb = rig.pose.bones[b.name]
            pb.rotation_mode = 'QUATERNION'
            pb.rotation_quaternion = W.inverted() @ R @ W
            if b.parent is None:
                off = UP * eval_terms(curves, ch.get("up"), p) + FWD * eval_terms(curves, ch.get("fwd"), p)
                pb.location = W.inverted() @ (to_arm @ off)

    scn = bpy.context.scene
    scn.render.engine = 'BLENDER_WORKBENCH'
    scn.render.resolution_x, scn.render.resolution_y = 300, 240
    scn.display.shading.light = 'STUDIO'
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); scn.collection.objects.link(cam); scn.camera = cam
    cam.data.type = 'ORTHO'; cam.data.ortho_scale = 1.5
    d = {"side": (1, 0, 0.02), "car": (1, 0.55, 0.45), "front": (0.15, -1, 0.2), "rear": (0.3, 1, 0.5), "video": (-1, 0.45, 0.42)}[view]
    dv = Vector(d).normalized(); c = Vector((0, 0, 0.38))
    cam.location = c + dv * 5; cam.rotation_euler = (-dv).to_track_quat('-Z', 'Y').to_euler()
    bpy.ops.mesh.primitive_plane_add(size=6, location=(0, 0, 0))
    period = gait["period"]
    for f in range(frames):
        p = (f / fps) / period if frames > 1 else 0
        if "phases" in opts:
            p = float(opts.get("p0", 0)) + f / frames * cycles
        pose_at(p)
        bpy.context.view_layer.update()
        scn.render.filepath = f"{out}_{f:03d}.png"
        bpy.ops.render.render(write_still=True)
    print("PREVIEW_DONE", frames)


main()
