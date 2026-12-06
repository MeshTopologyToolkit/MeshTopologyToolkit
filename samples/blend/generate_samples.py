"""Generates the small .blend fixtures used by MeshTopologyToolkit.Tests/Blend.

Usage (headless):
    blender -b --factory-startup --python samples/blend/generate_samples.py -- <output dir> [file name suffix]

The committed files were produced by Blender 5.2 (no suffix). With a suffix the files are meant for older Blender versions (for example "_293"
for 2.93 or "_33" for 3.3), which store meshes, UVs and actions in layouts the reader also supports. All files but ngon_materials.blend are
saved compressed, to keep the repository small; ngon_materials_compressed.blend is the compression test.

The expected contents of each file are asserted by BlendFileFormatTests, so keep both in sync.
"""
import math
import sys

import bpy
from mathutils import Vector


def script_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    return (args[0] if args else "."), (args[1] if len(args) > 1 else "")


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def new_material(name, color):
    """A material whose viewport color and Principled base color agree."""
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = color
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = color
    return mat


def add_object(name, mesh, collection=None):
    obj = bpy.data.objects.new(name, mesh)
    (collection or bpy.context.scene.collection).objects.link(obj)
    return obj


def save(path, compress=False):
    bpy.context.preferences.filepaths.save_version = 0  # no .blend1 backup files next to the fixtures
    bpy.ops.wm.save_as_mainfile(filepath=path, compress=compress)
    print("saved", path)


def build_ngon_scene():
    """Cube (6 quads, material 0) + pentagon (1 n-gon, material 1), 2 UV maps, a color layer, a parented child."""
    reset()
    verts = [
        (-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1),
        (-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1),
    ]
    faces = [
        (0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
        (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7),
    ]
    # pentagon, 5 vertices, lying in the plane z = 3
    for i in range(5):
        a = 2 * math.pi * i / 5
        verts.append((4 + math.cos(a), math.sin(a), 3))
    faces.append((8, 9, 10, 11, 12))

    mesh = bpy.data.meshes.new("MainMesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    mesh.materials.append(new_material("Red", (1.0, 0.0, 0.0, 1.0)))
    mesh.materials.append(new_material("Green", (0.0, 1.0, 0.0, 1.0)))
    for p in mesh.polygons:
        p.material_index = 1 if p.index == 6 else 0
        p.use_smooth = p.index in (0, 1)  # two smooth faces, the rest flat

    for uv_name, scale in (("UVMap", 1.0), ("UV2", 0.5)):
        layer = mesh.uv_layers.new(name=uv_name)
        for loop in mesh.loops:
            v = mesh.vertices[loop.vertex_index].co
            layer.data[loop.index].uv = (v.x * scale * 0.25 + 0.5, v.y * scale * 0.25 + 0.5)

    if hasattr(mesh, "color_attributes"):
        col = mesh.color_attributes.new("Col", "BYTE_COLOR", "CORNER")
        for i in range(len(mesh.loops)):
            col.data[i].color = (1.0, 0.5, 0.25, 1.0)
    else:
        col = mesh.vertex_colors.new(name="Col")
        for i in range(len(mesh.loops)):
            col.data[i].color = (1.0, 0.5, 0.25, 1.0)

    main = add_object("Main", mesh)
    main.location = (1, 2, 3)

    child_mesh = bpy.data.meshes.new("ChildMesh")
    child_mesh.from_pydata([(0, 0, 0), (1, 0, 0), (0, 1, 0)], [], [(0, 1, 2)])
    child_mesh.update()
    child = add_object("Child", child_mesh)
    child.parent = main
    child.location = (1, 0, 0)
    child.rotation_euler = (0.0, 0.0, math.radians(90))
    child.scale = (1, 2, 3)
    return main


def build_textured_scene():
    reset()
    mesh = bpy.data.meshes.new("QuadMesh")
    mesh.from_pydata([(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [], [(0, 1, 2, 3)])
    mesh.update()
    uv = mesh.uv_layers.new(name="UVMap")
    for i, c in enumerate(((0, 0), (1, 0), (1, 1), (0, 1))):
        uv.data[i].uv = c

    img = bpy.data.images.new("checker", 4, 4)
    pixels = []
    for y in range(4):
        for x in range(4):
            on = (x + y) % 2 == 0
            pixels += [1.0, 0.0, 0.0, 1.0] if on else [0.0, 0.0, 1.0, 1.0]
    img.pixels = pixels
    img.file_format = "PNG"
    img.pack()

    mat = bpy.data.materials.new("Textured")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    bsdf.inputs["Metallic"].default_value = 0.25
    bsdf.inputs["Roughness"].default_value = 0.75
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    ntex = nt.nodes.new("ShaderNodeTexImage")
    ntex.image = img
    nt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    mesh.materials.append(mat)
    add_object("Quad", mesh)


def build_shape_key_scene():
    reset()
    verts = [(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)]
    mesh = bpy.data.meshes.new("KeyedMesh")
    mesh.from_pydata(verts, [], [(0, 1, 2, 3)])
    mesh.update()
    obj = add_object("Keyed", mesh)
    obj.shape_key_add(name="Basis")
    up = obj.shape_key_add(name="Up")
    for i, v in enumerate(verts):
        up.data[i].co = (v[0], v[1], 1.0)
    up.value = 0.5
    wide = obj.shape_key_add(name="Wide")
    for i, v in enumerate(verts):
        wide.data[i].co = (v[0] * 2.0, v[1], 0.0)
    wide.value = 0.0
    up.value = 0.5
    sk = mesh.shape_keys
    sk.use_relative = True
    # Animate "Wide": 0 at frame 1, 1 at frame 25
    wide.value = 0.0
    wide.keyframe_insert("value", frame=1)
    wide.value = 1.0
    wide.keyframe_insert("value", frame=25)
    wide.value = 0.0
    scene = bpy.context.scene
    scene.render.fps = 24
    scene.render.fps_base = 1.0
    scene.frame_start, scene.frame_end = 1, 25
    scene.frame_set(1)


def build_armature_scene():
    reset()
    arm_data = bpy.data.armatures.new("Rig")
    arm = add_object("Rig", arm_data)
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    parent = None
    for i in range(3):
        b = arm_data.edit_bones.new("Bone" if i == 0 else "Bone.%03d" % i)
        b.head = (0, 0, i)
        b.tail = (0, 0, i + 1)
        if parent:
            b.parent = parent
            b.use_connect = True
        parent = b
    bpy.ops.object.mode_set(mode="OBJECT")

    # A column of 4 rings (3 segments), 4 vertices per ring
    verts, faces = [], []
    for z in range(4):
        for k in range(4):
            a = math.pi / 2 * k
            verts.append((0.25 * math.cos(a), 0.25 * math.sin(a), float(z)))
    for z in range(3):
        for k in range(4):
            a, b = z * 4 + k, z * 4 + (k + 1) % 4
            faces.append((a, b, b + 4, a + 4))
    mesh = bpy.data.meshes.new("Column")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = add_object("Skin", mesh)
    groups = [obj.vertex_groups.new(name=n) for n in ("Bone", "Bone.001", "Bone.002")]
    for idx, v in enumerate(verts):
        z = v[2]
        if z <= 1.0:
            groups[0].add([idx], 1.0 - 0.5 * z, "REPLACE")
            if z > 0:
                groups[1].add([idx], 0.5 * z, "REPLACE")
        elif z <= 2.0:
            groups[1].add([idx], 1.0 - 0.5 * (z - 1.0), "REPLACE")
            groups[2].add([idx], 0.5 * (z - 1.0), "REPLACE")
        else:
            groups[2].add([idx], 1.0, "REPLACE")
    obj.parent = arm
    mod = obj.modifiers.new("Armature", "ARMATURE")
    mod.object = arm

    scene = bpy.context.scene
    scene.render.fps = 24
    scene.render.fps_base = 1.0
    scene.frame_start, scene.frame_end = 1, 25

    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="POSE")
    pb = arm.pose.bones["Bone.001"]
    pb.rotation_mode = "QUATERNION"
    pb.rotation_quaternion = (1, 0, 0, 0)
    pb.keyframe_insert("rotation_quaternion", frame=1)
    pb.rotation_quaternion = (math.cos(math.radians(45)), math.sin(math.radians(45)), 0, 0)
    pb.keyframe_insert("rotation_quaternion", frame=25)
    bpy.ops.object.mode_set(mode="OBJECT")

    arm.location = (0, 0, 0)
    arm.keyframe_insert("location", frame=1)
    arm.location = (2, 0, 0)
    arm.keyframe_insert("location", frame=25)
    scene.frame_set(1)


def main():
    out, suffix = script_args()
    legacy = suffix != ""

    def path(name):
        return "%s/%s%s.blend" % (out, name, suffix)

    build_ngon_scene()
    save(path("ngon_materials"), compress=legacy)
    if not legacy:
        save(path("ngon_materials_compressed"), compress=True)
    build_textured_scene()
    save(path("textured_packed"), compress=True)
    build_shape_key_scene()
    save(path("shape_keys"), compress=True)
    build_armature_scene()
    save(path("armature_anim"), compress=True)


main()
