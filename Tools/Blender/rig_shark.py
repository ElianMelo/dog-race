"""Rig the ithappy Shark_01 plush (static mesh) for use as the dog's rider.
Usage: blender -b --factory-startup --python rig_shark.py -- <in.fbx> <out.fbx>
Mesh is unchanged; only an armature + skin weights are added."""
import bpy, sys, bmesh, mathutils
from mathutils import Vector
argv = sys.argv[sys.argv.index("--")+1:]
src, dst = argv[0], argv[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
mesh = [o for o in bpy.data.objects if o.type == 'MESH'][0]
bpy.context.view_layer.objects.active = mesh
mesh.select_set(True)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

# Bones (Blender space: Z up, shark faces -Y). (head, tail, parent)
B = {
 "Root":        ((0, 0.03, 0.00), (0, 0.03, 0.06), None),
 "Hips":        ((0, 0.03, 0.06), (0, 0.02, 0.18), "Root"),
 "Spine":       ((0, 0.02, 0.18), (0, 0.00, 0.30), "Hips"),
 "Head":        ((0, 0.00, 0.30), (0, -0.03, 0.45), "Spine"),
 "Dorsal":      ((0, -0.03, 0.40), (0, -0.03, 0.48), "Head"),
 "Fin.L":       ((0.13, -0.05, 0.17), (0.22, -0.05, 0.10), "Spine"),
 "Fin.R":       ((-0.13, -0.05, 0.17), (-0.22, -0.05, 0.10), "Spine"),
 "Leg.L":       ((0.10, -0.03, 0.06), (0.10, -0.21, 0.05), "Hips"),
 "Leg.R":       ((-0.10, -0.03, 0.06), (-0.10, -0.21, 0.05), "Hips"),
 "Tail":        ((0, 0.17, 0.08), (0, 0.24, 0.10), "Hips"),
 "TailTip":     ((0, 0.24, 0.10), (0, 0.30, 0.11), "Tail"),
}
arm_data = bpy.data.armatures.new("SharkRig")
arm = bpy.data.objects.new("SharkRig", arm_data)
bpy.context.scene.collection.objects.link(arm)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='EDIT')
for name, (h, t, p) in B.items():
    eb = arm_data.edit_bones.new(name)
    eb.head, eb.tail = Vector(h), Vector(t)
    eb.roll = 0
for name, (h, t, p) in B.items():
    if p: arm_data.edit_bones[name].parent = arm_data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')

# Loose parts -> rigid bone assignment, body -> smooth gradient.
bm = bmesh.new(); bm.from_mesh(mesh.data); bm.verts.ensure_lookup_table()
seen, parts = set(), []
for v in bm.verts:
    if v.index in seen: continue
    stack, comp = [v], []
    while stack:
        x = stack.pop()
        if x.index in seen: continue
        seen.add(x.index); comp.append(x.index)
        stack.extend(e.other_vert(x) for e in x.link_edges)
    parts.append(comp)
co = [v.co.copy() for v in mesh.data.vertices]
groups = {n: mesh.vertex_groups.new(name=n) for n in B if n != "Root"}
def centroid(p): return sum((co[i] for i in p), Vector()) / len(p)
def smooth(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a))); return t * t * (3 - 2 * t)
body = max(parts, key=len)
for p in parts:
    if p is body: continue
    c = centroid(p)
    if c.z > 0.36: g = "Dorsal"
    elif c.y > 0.2: g = "TailTip"
    elif abs(c.x) > 0.12 and c.z > 0.07 and c.y > -0.12: g = "Fin.L" if c.x > 0 else "Fin.R"
    elif c.z < 0.13 and abs(c.x) > 0.04: g = "Leg.L" if c.x > 0 else "Leg.R"
    else: g = "Head"              # eyes + teeth ride the head
    groups[g].add(p, 1.0, 'REPLACE')
for i in body:
    v = co[i]
    tail = smooth(0.13, 0.22, v.y) * (1 - smooth(0.16, 0.24, v.z))
    head = smooth(0.24, 0.34, v.z)
    spine = smooth(0.12, 0.22, v.z) * (1 - head)
    hips = 1 - spine - head
    w = {"Hips": hips * (1 - tail), "Spine": spine * (1 - tail), "Head": head * (1 - tail), "Tail": tail}
    s = sum(w.values()) or 1
    for n, x in w.items():
        if x / s > 0.001: groups[n].add([i], x / s, 'REPLACE')

mesh.parent = arm
mod = mesh.modifiers.new("Armature", 'ARMATURE'); mod.object = arm
bpy.ops.object.select_all(action='DESELECT')
mesh.select_set(True); arm.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(filepath=dst, use_selection=True, object_types={'ARMATURE', 'MESH'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, use_armature_deform_only=True, bake_anim=False, mesh_smooth_type='FACE')
print("EXPORTED", dst, {n: len([1 for v in mesh.data.vertices if any(g.group == groups[n].index for g in v.groups)]) for n in groups})
