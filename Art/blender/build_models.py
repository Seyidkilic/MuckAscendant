"""Builds every Skyrealm model (low-poly, one shared palette texture, armature animations) and exports FBX files.

    blender -b --factory-startup -P build_models.py -- <output folder> [preview folder or -] [part/parts]

"0/2" and "1/2" build one half each, so two Blender processes can share the work.

Conventions: 1 unit = 1 game unit, up is +Z, models face -Y (forward, +Z, in Unity). Objects ending in "_col" become
colliders without a renderer. Empties are markers the mod looks up by name (chest and guard positions).
"""
import math
import os
import random
import sys

import bpy
from mathutils import Euler, Matrix, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT = ARGS[0]
PREVIEW = ARGS[1] if len(ARGS) > 1 and ARGS[1] != "-" else None
PART, PARTS = (int(n) for n in ARGS[2].split("/")) if len(ARGS) > 2 else (0, 1)
FPS = 30

# name: (r, g, b, glow)
PALETTE = {
    "wood": (0.50, 0.31, 0.17, 0), "wood_dark": (0.33, 0.19, 0.11, 0), "wood_light": (0.66, 0.44, 0.25, 0),
    "iron": (0.55, 0.58, 0.64, 0), "iron_dark": (0.30, 0.32, 0.38, 0), "steel": (0.76, 0.80, 0.87, 0),
    "gold": (1.00, 0.74, 0.20, 0.12), "gold_dark": (0.72, 0.46, 0.10, 0), "gold_glow": (1.00, 0.82, 0.32, 0.9),
    "purple": (0.47, 0.20, 0.78, 0), "purple_dark": (0.24, 0.10, 0.42, 0), "purple_glow": (0.78, 0.36, 1.00, 1.0),
    "phasium": (0.36, 0.78, 0.98, 0.1), "phasium_dark": (0.40, 0.24, 0.82, 0), "phasium_glow": (0.35, 0.98, 1.00, 1.0),
    "stone": (0.66, 0.68, 0.76, 0), "stone_dark": (0.45, 0.47, 0.57, 0), "stone_light": (0.84, 0.85, 0.91, 0),
    "marble": (0.93, 0.92, 0.96, 0), "marble_shade": (0.77, 0.77, 0.86, 0), "roof": (0.27, 0.40, 0.72, 0),
    "roof_dark": (0.19, 0.28, 0.54, 0), "sky_glow": (0.45, 0.86, 1.00, 1.0), "sky": (0.42, 0.72, 0.96, 0.1),
    "sky_deep": (0.18, 0.36, 0.72, 0), "white_glow": (1.00, 0.98, 0.90, 1.0), "feather": (0.97, 0.96, 1.00, 0.05),
    "feather_shade": (0.72, 0.80, 0.96, 0), "grass": (0.44, 0.80, 0.56, 0), "grass_light": (0.58, 0.90, 0.62, 0),
    "grass_dark": (0.31, 0.64, 0.50, 0), "dirt": (0.55, 0.43, 0.45, 0), "rock": (0.52, 0.49, 0.62, 0),
    "rock_dark": (0.36, 0.33, 0.48, 0), "bark": (0.62, 0.52, 0.60, 0), "leaf": (0.98, 0.62, 0.80, 0.05),
    "leaf_light": (1.00, 0.78, 0.88, 0.08), "leaf_dark": (0.80, 0.44, 0.74, 0), "shadow": (0.16, 0.13, 0.27, 0),
    "shadow_light": (0.29, 0.23, 0.46, 0), "crystal": (0.62, 0.38, 1.00, 0.45), "crystal_light": (0.86, 0.72, 1.00, 0.7),
    "eye": (1.00, 0.35, 0.28, 1.0), "cloud": (0.96, 0.97, 1.00, 0.15), "cloud_shade": (0.80, 0.85, 0.97, 0.05),
    "black": (0.07, 0.07, 0.10, 0),
}
NAMES = list(PALETTE)
CELLS = 8


def cell_uv(color):
    index = NAMES.index(color)
    return ((index % CELLS + 0.5) / CELLS, (index // CELLS + 0.5) / CELLS)


class Model:
    """Collects flat-coloured faces; every face belongs to one bone."""

    def __init__(self):
        self.verts, self.faces, self.colors, self.bones = [], [], [], []
        self.bone = None
        self.matrix = Matrix.Identity(4)

    def add(self, points, faces, colors):
        base = len(self.verts)
        self.verts += [tuple(self.matrix @ Vector(p)) for p in points]
        flip = self.matrix.determinant() < 0
        for i, face in enumerate(faces):
            face = tuple(base + v for v in face)
            self.faces.append(tuple(reversed(face)) if flip else face)
            self.colors.append(colors if isinstance(colors, str) else colors[i % len(colors)])
            self.bones.append(self.bone)

    def box(self, center, size, color, rot=(0, 0, 0), taper=1.0, top=None):
        """taper scales the top face; top is an optional colour for it."""
        turn = Euler([math.radians(a) for a in rot]).to_matrix()
        x, y, z = (s / 2 for s in size)
        points = []
        for sz, k in ((-z, 1.0), (z, taper)):
            for sx, sy in ((-x, -y), (x, -y), (x, y), (-x, y)):
                points.append(Vector(center) + turn @ Vector((sx * k, sy * k, sz)))
        faces = [(3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        self.add(points, faces, [color, top or color, color, color, color, color])

    def prism(self, start, end, r1, r2, sides, color, spin=0.0, cap=None):
        start, end = Vector(start), Vector(end)
        axis = (end - start).normalized()
        side = axis.orthogonal().normalized()
        if abs(axis.z) > 0.99:
            side = Vector((1, 0, 0))
        other = axis.cross(side)
        points = []
        for center, radius in ((start, r1), (end, r2)):
            for i in range(sides):
                a = 2 * math.pi * i / sides + math.radians(spin)
                points.append(center + (side * math.cos(a) + other * math.sin(a)) * radius)
        faces = [(i, (i + 1) % sides, sides + (i + 1) % sides, sides + i) for i in range(sides)]
        colors = [color] * sides if isinstance(color, str) else [color[i % len(color)] for i in range(sides)]
        if r1 > 1e-4:
            faces.append(tuple(reversed(range(sides))))
            colors.append(cap or colors[0])
        if r2 > 1e-4:
            faces.append(tuple(range(sides, 2 * sides)))
            colors.append(cap or colors[0])
        self.add(points, faces, colors)

    def crystal(self, base, tip, radius, colors, sides=5):
        base, tip = Vector(base), Vector(tip)
        middle = base.lerp(tip, 0.62)
        self.prism(base, middle, radius * 0.72, radius, sides, colors)
        self.prism(middle, tip, radius, 0.0, sides, colors)

    def gem(self, center, radius, height, colors, sides=6):
        center = Vector(center)
        self.prism(center, center + Vector((0, 0, height)), radius, 0.0, sides, colors)
        self.prism(center, center - Vector((0, 0, height)), radius, 0.0, sides, colors)

    def ring(self, center, radius, width, depth, segments, colors, axis="Y", arc=360.0, start=0.0):
        """Flat ring with a square cross-section around the given axis."""
        turn = {"Y": Matrix.Identity(3), "Z": Euler((math.pi / 2, 0, 0)).to_matrix(), "X": Euler((0, 0, math.pi / 2)).to_matrix()}[axis]
        closed = arc >= 359.9
        count = segments if closed else segments + 1
        points = []
        for i in range(count):
            a = math.radians(start + arc * i / segments)
            for r, d in ((radius - width / 2, -depth / 2), (radius + width / 2, -depth / 2), (radius + width / 2, depth / 2), (radius - width / 2, depth / 2)):
                points.append(Vector(center) + turn @ Vector((math.cos(a) * r, d, math.sin(a) * r)))
        faces, tints = [], []
        for i in range(segments):
            a, b = i * 4, ((i + 1) % count) * 4
            tint = colors if isinstance(colors, str) else colors[i % len(colors)]
            for k in range(4):
                faces.append((a + k, a + (k + 1) % 4, b + (k + 1) % 4, b + k))
                tints.append(tint)
        if not closed:
            faces += [(3, 2, 1, 0), tuple((count - 1) * 4 + k for k in range(4))]
            tints += [tints[0], tints[-1]]
        self.add(points, faces, tints)

    def blob(self, center, radius, colors, squash=1.0, seed=0, rough=0.12):
        """Low-poly sphere for foliage and clouds."""
        rng = random.Random(seed)
        rings, sides = 4, 7
        points = [Vector((0, 0, -radius * squash))]
        for r in range(1, rings):
            polar = math.pi * r / rings
            for s in range(sides):
                a = 2 * math.pi * (s + 0.5 * (r % 2)) / sides
                k = radius * (1 + rng.uniform(-rough, rough))
                points.append(Vector((math.sin(polar) * math.cos(a) * k, math.sin(polar) * math.sin(a) * k, -math.cos(polar) * k * squash)))
        points.append(Vector((0, 0, radius * squash)))
        points = [Vector(center) + p for p in points]
        faces, tints = [], []
        def ring_index(r, s):
            return 1 + (r - 1) * sides + s % sides
        for s in range(sides):
            faces.append((0, ring_index(1, s + 1), ring_index(1, s)))
            tints.append(colors[0])
            for r in range(1, rings - 1):
                off = r % 2
                a, b = ring_index(r, s), ring_index(r, s + 1)
                c, d = ring_index(r + 1, s), ring_index(r + 1, s + 1)
                if off:
                    faces += [(a, b, d), (a, d, c)]
                else:
                    faces += [(a, b, c), (b, d, c)]
                shade = colors[min(len(colors) - 1, r)]
                tints += [shade, shade]
            faces.append((ring_index(rings - 1, s), ring_index(rings - 1, s + 1), len(points) - 1))
            tints.append(colors[-1])
        self.add(points, faces, tints)

    def plate(self, outline, thickness, color, back=None, bulge=0.0):
        """Extruded polygon in the XZ plane facing -Y; bulge pushes the middle forward (shields, feathers)."""
        n = len(outline)
        cx, cz = sum(p[0] for p in outline) / n, sum(p[1] for p in outline) / n
        points = [(x, -thickness / 2, z) for x, z in outline] + [(x, thickness / 2, z) for x, z in outline]
        points += [(cx, -thickness / 2 - bulge, cz), (cx, thickness / 2 - bulge, cz)]
        area = sum(outline[i][0] * outline[(i + 1) % n][1] - outline[(i + 1) % n][0] * outline[i][1] for i in range(n))
        faces, tints = [], []
        for i in range(n):
            j = (i + 1) % n
            group = [(i, j, 2 * n), (n + j, n + i, 2 * n + 1), (j, i, n + i, n + j)]
            if area < 0:
                group = [tuple(reversed(f)) for f in group]
            faces += group
            tints += [color if isinstance(color, str) else color[i % len(color)], back or (color if isinstance(color, str) else color[0]), back or (color if isinstance(color, str) else color[0])]
        self.add(points, faces, tints)

    def object(self, name, armature=None):
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(self.verts, [], self.faces)
        layer = mesh.uv_layers.new(name="UVMap")
        for polygon in mesh.polygons:
            uv = cell_uv(self.colors[polygon.index])
            for loop in polygon.loop_indices:
                layer.data[loop].uv = uv
            polygon.use_smooth = False
        mesh.materials.append(material())
        mesh.update()
        result = bpy.data.objects.new(name, mesh)
        bpy.context.scene.collection.objects.link(result)
        if armature is not None:
            groups = {}
            for polygon in mesh.polygons:
                bone = self.bones[polygon.index] or "Root"
                groups.setdefault(bone, set()).update(polygon.vertices)
            for bone, vertices in groups.items():
                result.vertex_groups.new(name=bone).add(list(vertices), 1.0, "REPLACE")
            result.parent = armature
            result.modifiers.new("Armature", "ARMATURE").object = armature
        return result


_material = None


def material():
    global _material
    if _material is None:
        _material = bpy.data.materials.new("SkyPalette")
        _material.use_nodes = True
        nodes, links = _material.node_tree.nodes, _material.node_tree.links
        shader = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        shader.inputs["Roughness"].default_value = 0.75
        for file, socket in (("sky_palette", "Base Color"), ("sky_glow", "Emission Color")):
            texture = nodes.new("ShaderNodeTexImage")
            texture.image = bpy.data.images[file]
            texture.interpolation = "Closest"
            links.new(texture.outputs["Color"], shader.inputs[socket])
        shader.inputs["Emission Strength"].default_value = 1.6
    return _material


def make_palette():
    size = CELLS * 4
    for file, glowing in (("sky_palette", False), ("sky_glow", True)):
        image = bpy.data.images.new(file, size, size)
        pixels = [0.0, 0.0, 0.0, 1.0] * (size * size)
        for index, name in enumerate(NAMES):
            r, g, b, glow = PALETTE[name]
            k = glow if glowing else 1.0
            for y in range(4):
                for x in range(4):
                    at = ((index // CELLS * 4 + y) * size + index % CELLS * 4 + x) * 4
                    pixels[at:at + 3] = [r * k, g * k, b * k]
        image.pixels = pixels
        image.filepath_raw = os.path.join(OUT, file + ".png")
        image.file_format = "PNG"
        image.save()


def make_armature(name, bones):
    """bones: name -> (head, parent). All bones point up, so rotations are in model axes."""
    data = bpy.data.armatures.new(name)
    rig = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    for bone, (head, parent) in bones.items():
        edit = data.edit_bones.new(bone)
        edit.head = head
        edit.tail = Vector(head) + Vector((0, 0.5, 0))
        edit.roll = 0
        if parent:
            edit.parent = data.edit_bones[parent]
    bpy.ops.object.mode_set(mode="OBJECT")
    for pose in rig.pose.bones:
        pose.rotation_mode = "XYZ"
    return rig


def animate(rig, name, frames, keys, step=2):
    """keys(t, set) is called for t in 0..1; set(bone, rot=(x, y, z) degrees, loc=(x, y, z), scale=k)."""
    rig.animation_data_create()
    action = bpy.data.actions.new(name)
    action.use_fake_user = True
    rig.animation_data.action = action
    for frame in list(range(0, frames, step)) + [frames]:
        for pose in rig.pose.bones:
            pose.rotation_euler, pose.location, pose.scale = (0, 0, 0), (0, 0, 0), (1, 1, 1)

        def put(bone, rot=(0, 0, 0), loc=(0, 0, 0), scale=1.0):
            pose = rig.pose.bones[bone]
            pose.rotation_euler = [math.radians(a) for a in rot]
            pose.location = loc
            pose.scale = (scale, scale, scale) if isinstance(scale, (int, float)) else scale

        keys(frame / frames, put)
        for pose in rig.pose.bones:
            for path in ("rotation_euler", "location", "scale"):
                pose.keyframe_insert(path, frame=frame)
    for pose in rig.pose.bones:
        pose.rotation_euler, pose.location, pose.scale = (0, 0, 0), (0, 0, 0), (1, 1, 1)


def marker(name, position):
    empty = bpy.data.objects.new(name, None)
    empty.location = position
    bpy.context.scene.collection.objects.link(empty)


def wave(t, turns=1.0, phase=0.0):
    return math.sin(2 * math.pi * (t * turns + phase))


def ease(t, a, b):
    """0 before a, 1 after b, smooth between."""
    k = max(0.0, min(1.0, (t - a) / (b - a)))
    return k * k * (3 - 2 * k)


# ---------------------------------------------------------------- shields

def circle(radius, sides, spin=0.0):
    return [(math.cos(2 * math.pi * i / sides + spin) * radius, math.sin(2 * math.pi * i / sides + spin) * radius) for i in range(sides)]


def shield_wooden():
    m = Model()
    for i, width in enumerate((0.50, 0.74, 0.80, 0.74, 0.50)):
        m.box(((i - 2) * 0.33, 0, 0), (0.31, 0.12, width * 2.05), ("wood", "wood_light", "wood", "wood_dark", "wood")[i])
    m.ring((0, -0.02, 0), 0.92, 0.15, 0.2, 14, ("iron", "iron_dark"))
    m.box((0, -0.09, 0), (1.75, 0.06, 0.16), "iron_dark")
    m.prism((0, -0.05, 0), (0, -0.30, 0), 0.30, 0.13, 8, ("iron", "steel"), cap="steel")
    for x, z in circle(0.92, 6, 0.3):
        m.prism((x, -0.10, z), (x, -0.18, z), 0.06, 0.04, 5, "steel")
    m.box((0, 0.14, 0), (0.12, 0.10, 0.6), "wood_dark")
    m.object("shield_wooden")


def kite(w, top, bottom):
    return [(0, top), (-w * 0.62, top * 0.90), (-w, top * 0.55), (-w * 0.86, -bottom * 0.30), (0, -bottom), (w * 0.86, -bottom * 0.30), (w, top * 0.55), (w * 0.62, top * 0.90)]


def shield_phasium():
    m = Model()
    m.plate(kite(0.95, 1.10, 1.35), 0.14, "phasium_dark", "iron_dark", 0.16)
    m.matrix = Matrix.Translation((0, -0.10, 0.02))
    m.plate(kite(0.74, 0.88, 1.08), 0.10, ("phasium", "sky"), "phasium_dark", 0.18)
    m.matrix = Matrix.Identity(4)
    m.gem((0, -0.36, 0.10), 0.17, 0.30, ("phasium_glow", "white_glow"))
    for side in (-1, 1):
        m.box((side * 0.42, -0.27, 0.12), (0.46, 0.06, 0.07), "phasium_glow", (0, side * 24, 0))
        m.box((side * 0.30, -0.27, -0.42), (0.07, 0.06, 0.52), "phasium_glow", (0, side * 22, 0))
    m.box((0, 0.14, 0), (0.12, 0.12, 0.6), "iron_dark")
    m.object("shield_phasium")


def shield_celestial():
    m = Model()
    m.plate(kite(1.02, 1.22, 1.50), 0.14, "gold", "gold_dark", 0.16)
    m.matrix = Matrix.Translation((0, -0.10, 0.02))
    m.plate(kite(0.82, 1.00, 1.22), 0.10, ("marble", "marble_shade"), "gold_dark", 0.18)
    m.matrix = Matrix.Identity(4)
    m.ring((0, -0.32, 0.12), 0.40, 0.09, 0.08, 12, ("gold_glow", "gold"))
    m.gem((0, -0.38, 0.12), 0.19, 0.27, ("sky_glow", "white_glow"))
    for i in range(8):
        a = 2 * math.pi * i / 8
        m.prism((math.cos(a) * 0.46, -0.31, 0.12 + math.sin(a) * 0.46), (math.cos(a) * 0.68, -0.27, 0.12 + math.sin(a) * 0.68), 0.05, 0.0, 4, "gold_glow")
    for side in (-1, 1):
        for i in range(3):
            m.matrix = Matrix.Translation((side * (0.92 + i * 0.05), 0.02, 0.72 - i * 0.30)) @ Euler((0, math.radians(side * (28 + i * 18)), 0)).to_matrix().to_4x4()
            m.plate([(-0.10, 0), (-0.13, 0.42), (0, 0.72 - i * 0.12), (0.13, 0.42), (0.10, 0)], 0.06, ("feather", "feather_shade"))
        m.matrix = Matrix.Identity(4)
    m.box((0, 0.14, 0), (0.12, 0.12, 0.6), "gold_dark")
    m.object("shield_celestial")


# ---------------------------------------------------------------- small items

def celestial_key():
    m = Model()
    m.ring((0, 0, 0.62), 0.30, 0.10, 0.12, 10, ("gold", "gold_dark"))
    m.gem((0, 0, 0.62), 0.13, 0.20, ("purple_glow", "crystal_light"))
    m.prism((0, 0, 0.34), (0, 0, -0.80), 0.065, 0.065, 6, "gold")
    m.box((0, 0, 0.26), (0.22, 0.16, 0.08), "gold_dark")
    for z, w in ((-0.72, 0.34), (-0.52, 0.24)):
        m.box((w / 2, 0, z), (w, 0.09, 0.11), "gold")
    m.box((0.34, 0, -0.66), (0.08, 0.09, 0.10), "purple_glow")
    m.object("celestial_key")


def sky_shard():
    m = Model()
    m.crystal((0, 0, -0.55), (0.05, 0, 0.70), 0.26, ("sky", "sky_glow", "sky_deep"))
    m.crystal((0.16, 0, -0.52), (0.52, 0.05, 0.28), 0.15, ("sky_glow", "sky"))
    m.crystal((-0.14, 0, -0.52), (-0.46, -0.08, 0.18), 0.14, ("sky", "sky_deep"))
    m.object("sky_shard")


def warden_core():
    m = Model()
    m.gem((0, 0, 0), 0.40, 0.55, ("sky_glow", "white_glow", "sky"))
    m.ring((0, 0, 0), 0.62, 0.10, 0.10, 12, ("gold", "gold_dark"), axis="Z")
    m.ring((0, 0, 0), 0.62, 0.08, 0.08, 12, ("gold_glow", "gold"))
    m.object("warden_core")


# ---------------------------------------------------------------- OP-Up chest and portal

def op_chest():
    rig = make_armature("op_chest_rig", {"Root": ((0, 0, 0), None), "Lid": ((0, 1.35, 1.9), "Root"), "Core": ((0, 0, 2.2), "Root")})
    m = Model()
    m.bone = "Root"
    m.box((0, 0, 0.2), (4.9, 3.3, 0.4), "gold_dark", top="gold")
    m.box((0, 0, 1.1), (4.4, 2.8, 1.5), "purple_dark", top="black")
    for x in (-2.15, 2.15):
        for y in (-1.32, 1.32):
            m.box((x, y, 1.15), (0.42, 0.42, 1.7), "gold")
            m.gem((x, y, 0.42), 0.34, 0.2, ("gold", "gold_dark"), 4)
    m.box((0, 0, 1.82), (4.7, 3.05, 0.18), "gold")
    m.box((0, 0, 1.92), (3.7, 2.2, 0.06), "purple_glow")
    for i in range(5):
        x = -1.5 + i * 0.75
        m.box((x, -1.43, 1.12), (0.13, 0.06, 0.62), "purple_glow", (0, (-20, 25, 0, -25, 20)[i], 0))
        m.box((x + 0.12, -1.43, 1.24 if i % 2 else 1.0), (0.30, 0.06, 0.10), "gold_glow")
        m.box((x, 1.43, 1.12), (0.13, 0.06, 0.62), "purple_glow", (0, (20, -25, 0, 25, -20)[i], 0))
    for side in (-1, 1):
        for i in range(7):
            m.ring((side * 2.32, -1.05 + i * 0.35, 1.32 - 0.22 * math.sin(math.pi * i / 6)), 0.17, 0.07, 0.07, 6, "gold", axis="X" if i % 2 else "Z")
        m.crystal((side * 2.45, 1.3, 0.3), (side * 3.0, 1.6, 1.7), 0.26, ("crystal", "crystal_light", "purple_glow"))
        m.crystal((side * 2.4, -1.4, 0.3), (side * 2.75, -1.75, 1.1), 0.2, ("crystal_light", "crystal"))
    m.bone = "Lid"
    profile = [(-1.45, 1.92), (-1.45, 2.35), (-0.95, 2.95), (0, 3.2), (0.95, 2.95), (1.45, 2.35), (1.45, 1.92)]
    for x0, x1, grow, tint in ((-2.2, 2.2, 1.0, "purple"), (-2.35, -1.95, 1.05, "gold"), (1.95, 2.35, 1.05, "gold"), (-0.28, 0.28, 1.05, "gold")):
        points = [(x, y * grow, 1.92 + (z - 1.92) * grow) for x in (x0, x1) for y, z in profile]
        n = len(profile)
        faces = [(i, i + 1, n + i + 1, n + i) for i in range(n - 1)] + [(n - 1, 0, n, 2 * n - 1), tuple(reversed(range(n))), tuple(range(n, 2 * n))]
        m.add(points, [tuple(reversed(f)) for f in faces], tint)
    m.box((0, -1.55, 2.12), (0.85, 0.22, 0.75), "gold_dark")
    m.gem((0, -1.70, 2.12), 0.24, 0.32, ("purple_glow", "crystal_light"))
    for side in (-1, 1):
        m.prism((side * 2.15, -0.9, 2.95), (side * 2.6, -1.25, 3.95), 0.18, 0.0, 5, ("gold", "gold_dark"))
        m.prism((side * 2.15, 0.9, 2.95), (side * 2.6, 1.25, 3.95), 0.18, 0.0, 5, ("gold", "gold_dark"))
        m.box((side * 1.1, -0.1, 3.13), (0.9, 0.10, 0.08), "purple_glow")
    m.bone = "Core"
    m.gem((0, 0, 2.2), 0.34, 0.5, ("gold_glow", "white_glow", "purple_glow"))
    m.object("op_chest", rig)

    def idle(t, put):
        put("Lid", (1.2 * max(0.0, wave(t, 2)), 0, 0))
        put("Core", (0, 0, 360 * t), scale=0.01)

    def opening(t, put):
        rattle = (1 - ease(t, 0.25, 0.3)) * wave(t, 14) * 2.5
        put("Lid", (rattle + -112 * ease(t, 0.28, 0.55) + 8 * math.exp(-12 * max(0, t - 0.55)) * wave(t, 6), 0, 0))
        rise = ease(t, 0.35, 0.75)
        put("Core", (0, 0, 720 * t), (0, 0, 2.4 * rise), max(0.01, rise * (1 - ease(t, 0.88, 1.0))) * 1.6)

    animate(rig, "Idle", 60, idle)
    animate(rig, "Open", 45, opening, 1)


def sky_portal():
    center = 8.4
    rig = make_armature("sky_portal_rig", {
        "Root": ((0, 0, 0), None), "RingOuter": ((0, 0, center), "Root"), "RingInner": ((0, 0, center), "Root"), "Shards": ((0, 0, center), "Root")})
    m = Model()
    c = Model()
    m.bone = "Root"
    for i, (r, z) in enumerate(((9.0, 0.35), (7.6, 1.05), (6.2, 1.75))):
        m.prism((0, 0, z - 0.35), (0, 0, z + 0.35), r, r - 0.2, 12, ("stone", "stone_dark"), cap=("stone_dark", "stone", "stone_light")[i])
        c.prism((0, 0, z - 0.35), (0, 0, z + 0.35), r, r - 0.2, 12, "stone")
    m.ring((0, 0, 2.12), 4.9, 0.35, 0.06, 24, ("sky_glow", "stone_dark", "stone_dark"), axis="Z")
    for side in (-1, 1):
        for z, w in ((3.0, 2.6), (5.2, 2.2), (7.4, 2.0), (9.6, 2.0)):
            m.box((side * 7.0, 0, z), (w, w, 2.15), ("stone", "stone_light")[int(z) % 2], (0, 0, side * z * 2), 0.94)
        m.box((side * 7.0, 0, 11.1), (2.7, 2.7, 0.8), "gold_dark", top="gold")
        m.crystal((side * 7.0, 0, 11.4), (side * 7.0, 0, 14.2), 0.75, ("sky_glow", "sky", "white_glow"), 6)
        for z in (3.4, 5.6, 7.8):
            m.box((side * 7.0, -1.22, z), (0.18, 0.12, 1.1), "sky_glow", (0, side * 22, 0))
            m.box((side * 7.0, -1.22, z), (0.7, 0.12, 0.16), "sky_glow", (0, side * -14, 0))
        c.box((side * 7.0, 0, 7.0), (2.4, 2.4, 10), "stone")
    m.ring((0, 0, center), 5.7, 1.1, 1.2, 16, ("stone", "stone_light", "stone_dark"))
    m.bone = "RingOuter"
    m.ring((0, 0, center), 4.75, 0.45, 0.9, 20, ("gold", "gold_dark"))
    for i in range(10):
        a = 2 * math.pi * i / 10
        m.box((math.cos(a) * 4.75, -0.5, center + math.sin(a) * 4.75), (0.20, 0.14, 0.62), "sky_glow" if i % 2 else "purple_glow", (0, -math.degrees(a) + 90 + (20 if i % 2 else -20), 0))
    m.bone = "RingInner"
    m.ring((0, 0, center), 4.05, 0.32, 0.6, 16, ("purple", "purple_dark"))
    for i in range(6):
        a = 2 * math.pi * i / 6
        m.gem((math.cos(a) * 4.05, 0, center + math.sin(a) * 4.05), 0.34, 0.5, ("purple_glow", "crystal_light"), 4)
    m.bone = "Shards"
    for i in range(5):
        a = 2 * math.pi * i / 5 + 0.4
        x, z = math.cos(a) * 7.6, center + math.sin(a) * 7.6
        m.crystal((x, 0.9, z - 0.6), (x, 0.9, z + 0.8), 0.32, ("crystal", "crystal_light", "purple_glow"))
    m.object("sky_portal", rig)
    c.object("sky_portal_col")
    s = Model()
    s.prism((0, 0.05, center), (0, -0.05, center), 3.9, 3.9, 20, "sky_glow")
    s.object("portal_surface")
    marker("arrival", (0, -6.5, 1.5))

    def spin(speed, bob):
        def keys(t, put):
            put("RingOuter", (0, 360 * t * speed, 0))
            put("RingInner", (0, -360 * t * speed * 2, 0))
            put("Shards", (0, 72 * t * speed, 0), (0, 0, bob * wave(t)))
        return keys

    animate(rig, "Active", 180, spin(1, 0.25), 3)
    animate(rig, "Travel", 90, spin(2, 0.5), 2)


# ---------------------------------------------------------------- architecture

def sky_pillar():
    m, c = Model(), Model()
    m.box((0, 0, 0.4), (3.0, 3.0, 0.8), "marble_shade", top="marble")
    m.prism((0, 0, 0.8), (0, 0, 10.2), 1.05, 0.9, 8, ("marble", "marble_shade"))
    m.ring((0, 0, 3.0), 1.05, 0.25, 0.35, 8, "gold", axis="Z")
    m.ring((0, 0, 8.4), 0.98, 0.25, 0.35, 8, "gold", axis="Z")
    m.box((0, 0, 10.6), (2.8, 2.8, 0.8), "marble_shade", top="marble")
    m.crystal((0, 0, 11.0), (0, 0, 13.6), 0.6, ("sky_glow", "sky", "white_glow"), 6)
    c.box((0, 0, 5.5), (2.1, 2.1, 11), "stone")
    m.object("sky_pillar")
    c.object("sky_pillar_col")


def sky_wall():
    m, c = Model(), Model()
    for row in range(4):
        for i in range(4):
            m.box((-4.5 + i * 3 + (0.6 if row % 2 else -0.6), 0, 0.9 + row * 1.8), (2.9, 1.5, 1.7), ("marble", "marble_shade", "stone_light")[(row * 2 + i) % 3])
    m.box((0, 0, 7.6), (13.4, 2.0, 0.7), "gold_dark", top="gold")
    for x in (-5, -2.5, 0, 2.5, 5):
        m.box((x, 0, 8.5), (1.4, 1.4, 1.2), "marble")
    c.box((0, 0, 4.4), (13, 1.6, 8.8), "stone")
    m.object("sky_wall")
    c.object("sky_wall_col")


def sky_roof():
    m, c = Model(), Model()
    for i in range(3):
        m.prism((0, 0, i * 2.6), (0, 0, i * 2.6 + 3.0), 9 - i * 2.7, 6.0 - i * 2.4, 8, ("roof", "roof_dark"), spin=22.5)
        m.ring((0, 0, i * 2.6 + 0.1), 9 - i * 2.7, 0.4, 0.4, 8, "gold", axis="Z", start=22.5)
    m.crystal((0, 0, 7.8), (0, 0, 11.5), 0.8, ("gold_glow", "gold", "white_glow"), 6)
    c.prism((0, 0, 0), (0, 0, 8.2), 9, 0.6, 8, "stone", spin=22.5)
    m.object("sky_roof")
    c.object("sky_roof_col")


def ramp(m, c, start, end, width, tint="marble"):
    """Stairs for the eye, a smooth ramp for the feet. Runs along X."""
    (x0, y, z0), (x1, _, z1) = start, end
    steps = max(4, round(abs(z1 - z0) / 0.55))
    for i in range(steps):
        x, z = x0 + (x1 - x0) * (i + 0.5) / steps, z0 + (z1 - z0) * (i + 1) / steps
        m.box((x, y, z - 0.45), (abs(x1 - x0) / steps, width, 0.9), tint if i % 2 else "marble_shade", top="stone_light")
    w = width / 2
    points = [(x0, y - w, z0), (x0, y + w, z0), (x1, y + w, z1), (x1, y - w, z1)]
    points += [(x, yy, z - 0.9) for x, yy, z in points]
    faces = [(0, 1, 2, 3), (7, 6, 5, 4), (0, 3, 7, 4), (1, 0, 4, 5), (2, 1, 5, 6), (3, 2, 6, 7)]
    if x1 > x0:
        faces = [tuple(reversed(f)) for f in faces]
    c.add(points, faces, "stone")


def sky_stairs():
    m, c = Model(), Model()
    ramp(m, c, (-6, 0, 0), (6, 0, 6), 6)
    for y in (-3.3, 3.3):
        for i in range(4):
            m.box((-4.5 + i * 3, y, 0.9 + i * 1.5), (0.8, 0.6, 2.4), "gold" if i % 2 else "marble")
    m.object("sky_stairs")
    c.object("sky_stairs_col")


def sky_tower():
    m, c = Model(), Model()
    half, thick, height, levels = 13.0, 1.4, 11.0, 3

    def solid(center, size, tint, top=None):
        m.box(center, size, tint, top=top)
        c.box(center, size, "stone")

    solid((0, 0, 0.15), (30, 30, 1.1), "stone", "stone_light")
    base = 0.7
    m.box((0, -14.6, 0.2), (8, 3.0, 0.7), "marble_shade", top="marble")
    points = [(-4, -18, -0.4), (4, -18, -0.4), (4, -15, base), (-4, -15, base)]
    points += [(x, y, -1.2) for x, y, z in points]
    c.add(points, [(0, 1, 2, 3), (7, 6, 5, 4), (4, 5, 1, 0), (5, 6, 2, 1), (6, 7, 3, 2), (7, 4, 0, 3)], "stone")
    m.add(points, [(0, 1, 2, 3), (4, 5, 1, 0), (5, 6, 2, 1), (7, 4, 0, 3)], "marble_shade")

    for level in range(levels):
        z = base + level * height
        mid, tint = z + height / 2, ("marble", "stone_light", "marble")[level]
        inner = half - thick / 2
        # Side and back walls with two window slits each; the ground floor front has the gate.
        for side in (-1, 1):
            for y, w in ((-9.5, 7), (0, 7), (9.5, 7)):
                solid((side * inner, y, mid), (thick, w, height), tint)
            for y in (-4.75, 4.75):
                solid((side * inner, y, z + 1.6), (thick, 2.5, 3.2), "marble_shade")
                solid((side * inner, y, z + height - 1.6), (thick, 2.5, 3.2), "marble_shade")
        for x, w in ((-9.5, 7), (0, 7), (9.5, 7)):
            solid((x, inner, mid), (w, thick, height), tint)
        for x in (-4.75, 4.75):
            solid((x, inner, z + 1.6), (2.5, thick, 3.2), "marble_shade")
            solid((x, inner, z + height - 1.6), (2.5, thick, 3.2), "marble_shade")
        if level == 0:
            solid((-8.25, -inner, mid), (9.5, thick, height), tint)
            solid((8.25, -inner, mid), (9.5, thick, height), tint)
            solid((0, -inner, z + height - 1.25), (7, thick, 2.5), "marble_shade")
            m.ring((0, -half - 0.1, z + 5.0), 3.9, 0.7, 0.6, 10, ("gold", "gold_dark"), arc=180)
            m.gem((0, -half - 0.5, z + 9.3), 0.6, 0.9, ("sky_glow", "white_glow"))
        else:
            for x, w in ((-9.5, 7), (0, 7), (9.5, 7)):
                solid((x, -inner, mid), (w, thick, height), tint)
            for x in (-4.75, 4.75):
                solid((x, -inner, z + 1.6), (2.5, thick, 3.2), "marble_shade")
                solid((x, -inner, z + height - 1.6), (2.5, thick, 3.2), "marble_shade")

        # Ramps alternate between the back and the front wall; the slab above has a hole over each one.
        back = level % 2 == 0
        y = 8.9 if back else -8.9
        first, last = (-9.0, 9.6) if back else (9.0, -9.6)
        ramp(m, c, (first, y, z), (last, y, z + height), 5.2)
        low, high = (-1.6, 9.6) if back else (-9.6, 1.6)
        top, inside = z + height - 0.35, half - thick
        edge = 6.2                                          # the slab strip that holds the hole starts here
        main_y = (edge - inside) / 2 * (1 if back else -1)   # the rest of the storey, from the far wall to the strip
        solid((0, main_y, top), (2 * inside, inside + edge, 0.7), "stone", "stone_light")
        strip = (edge + inside) / 2 * (1 if back else -1)
        solid(((-inside + low) / 2, strip, top), (low + inside, inside - edge, 0.7), "stone", "stone_light")
        solid(((high + inside) / 2, strip, top), (inside - high, inside - edge, 0.7), "stone", "stone_light")
        for x in (-inside + 1, inside - 1):
            m.crystal((x, -strip * 1.12, z), (x, -strip * 1.12, z + 2.6), 0.45, ("sky_glow", "sky", "white_glow"))
        m.ring((0, 0, z + height + 0.2), 18.6, 0.8, 0.8, 4, ("gold", "gold_dark"), axis="Z", start=45)
        if level:
            marker("guard_%d" % level, (0, 0, z + 0.4))

    roof = base + levels * height
    for side in (-1, 1):
        solid((side * (half - 0.5), 0, roof + 1.1), (1.0, 2 * half, 2.2), "marble")
        solid((0, side * (half - 0.5), roof + 1.1), (2 * half, 1.0, 2.2), "marble")
        for other in (-1, 1):
            x, y = side * (half - 0.4), other * (half - 0.4)
            solid((x, y, roof + 3.2), (2.4, 2.4, 6.4), "marble_shade")
            m.box((x, y, roof + 6.7), (3.1, 3.1, 0.7), "gold")
            m.crystal((x, y, roof + 7.0), (x, y, roof + 12.0), 1.05, ("sky_glow", "sky", "white_glow"), 6)
            m.prism((side * 12.9, other * 12.9, -0.4), (side * 12.9, other * 12.9, roof), 1.7, 1.25, 6, ("marble", "marble_shade"))
    m.ring((0, -4.0, roof + 0.05), 3.4, 0.35, 0.06, 20, ("purple_glow", "gold"), axis="Z")
    marker("chest", (0, -4.0, roof))
    marker("guard_top", (5.0, 0.5, roof + 0.4))
    marker("trap_1", (0, 0, base + height))
    marker("trap_2", (0, 0, base + 2 * height))
    m.object("sky_tower")
    c.object("sky_tower_col")


def sky_altar():
    m, c = Model(), Model()
    for i, (r, z) in enumerate(((8.0, 0.3), (6.4, 0.9), (4.8, 1.5))):
        m.prism((0, 0, z - 0.3), (0, 0, z + 0.3), r, r - 0.15, 8, ("marble", "marble_shade"), cap=("marble_shade", "marble", "stone_light")[i], spin=22.5)
        c.prism((0, 0, z - 0.3), (0, 0, z + 0.3), r, r - 0.15, 8, "stone", spin=22.5)
    m.ring((0, 0, 1.84), 3.6, 0.3, 0.06, 16, ("gold_glow", "gold"), axis="Z")
    m.prism((0, 0, 1.8), (0, 0, 4.0), 1.5, 1.0, 6, ("stone", "stone_light"))
    m.box((0, 0, 4.2), (3.0, 3.0, 0.5), "gold", top="gold_dark")
    m.gem((0, 0, 6.2), 0.75, 1.3, ("sky_glow", "white_glow", "sky"))
    c.box((0, 0, 3.2), (2.4, 2.4, 2.8), "stone")
    for i in range(4):
        a = math.pi / 4 + math.pi / 2 * i
        x, y = math.cos(a) * 6.0, math.sin(a) * 6.0
        m.box((x, y, 3.4), (1.0, 1.0, 5.6), "marble", (0, 0, 45), 0.6)
        m.crystal((x, y, 6.0), (x * 0.9, y * 0.9, 8.6), 0.5, ("gold_glow", "gold", "white_glow"))
        c.box((x, y, 3.4), (1.0, 1.0, 5.6), "stone", (0, 0, 45))
    m.object("sky_altar")
    c.object("sky_altar_col")


def sky_bridge():
    m, c = Model(), Model()
    for i in range(6):
        m.box((0, -5 + i * 2, -0.35), (7.0, 1.85, 0.7), ("marble", "marble_shade")[i % 2], top="stone_light")
    for side in (-1, 1):
        m.box((side * 3.4, 0, 0.3), (0.5, 12, 0.6), "gold_dark", top="gold")
        for y in (-5, 0, 5):
            m.box((side * 3.4, y, 1.1), (0.6, 0.6, 1.6), "marble")
            m.gem((side * 3.4, y, 2.3), 0.28, 0.42, ("sky_glow", "white_glow"), 5)
        c.box((side * 3.4, 0, 1.0), (0.6, 12, 2.6), "stone")
    m.crystal((0, 0, -0.6), (0, 0, -3.8), 0.9, ("sky", "sky_deep", "sky_glow"))
    c.box((0, 0, -0.35), (7.2, 12.05, 0.7), "stone")
    m.object("sky_bridge")
    c.object("sky_bridge_col")


def island(name, radius, depth, rings, sides, seed, flat):
    """Gently rolling top, jagged underside. The middle (radius * flat) and the rim are level for buildings and bridges."""
    rng = random.Random(seed)
    phase = [rng.uniform(0, 6.28) for _ in range(4)]
    edge = [1 + 0.07 * math.sin(3 * 2 * math.pi * s / sides + phase[0]) + 0.04 * math.sin(7 * 2 * math.pi * s / sides + phase[1]) for s in range(sides)]

    def height(x, y, k):
        hills = math.sin(x * 0.075 + phase[2]) * math.cos(y * 0.066 + phase[3]) * 1.8 + math.sin(x * 0.17 + y * 0.13) * 0.45
        level = ease(k, flat, flat + 0.18) * (1 - ease(k, 0.80, 0.92))
        return hills * level

    points = [(0, 0, 0)]
    for r in range(1, rings + 1):
        k = r / rings
        for s in range(sides):
            a = 2 * math.pi * s / sides
            x, y = math.cos(a) * radius * k * edge[s], math.sin(a) * radius * k * edge[s]
            points.append((x, y, height(x, y, k)))
    under = len(points)
    layers = [(1.015, -1.6), (0.93, -depth * 0.14), (0.74, -depth * 0.36), (0.50, -depth * 0.60), (0.24, -depth * 0.84)]
    for scale, z in layers:
        for s in range(sides):
            a = 2 * math.pi * s / sides
            jag = 1 + rng.uniform(-0.09, 0.09) if z < -2 else 1
            points.append((math.cos(a) * radius * scale * edge[s] * jag, math.sin(a) * radius * scale * edge[s] * jag, z + (rng.uniform(-0.05, 0.05) * depth if z < -2 else 0)))
    points.append((0, 0, -depth))
    faces, tints = [], []

    def at(r, s):
        return 1 + (r - 1) * sides + s % sides

    for s in range(sides):
        faces.append((0, at(1, s), at(1, s + 1)))
        tints.append("grass")
        for r in range(1, rings):
            a, b, d, e = at(r, s), at(r, s + 1), at(r + 1, s), at(r + 1, s + 1)
            for face in ((a, d, e), (a, e, b)):
                faces.append(face)
                tints.append(rng.choice(("grass", "grass", "grass_light", "grass_dark")))
    count = len(layers)
    for s in range(sides):
        above, below = [at(rings, s), at(rings, s + 1)], [under + s, under + (s + 1) % sides]
        faces.append((above[0], below[0], below[1], above[1]))
        tints.append("dirt")
        for layer in range(count - 1):
            a, b = under + layer * sides + s, under + layer * sides + (s + 1) % sides
            d, e = a + sides, b + sides
            for face in ((a, d, e), (a, e, b)):
                faces.append(face)
                tints.append(rng.choice(("rock", "rock_dark", "rock") if layer else ("dirt", "rock")))
        a, b = under + (count - 1) * sides + s, under + (count - 1) * sides + (s + 1) % sides
        faces.append((a, len(points) - 1, b))
        tints.append("rock_dark")
    m = Model()
    m.add(points, faces, tints)
    for i in range(9):
        a, k = rng.uniform(0, 6.28), rng.uniform(0.25, 0.7)
        x, y = math.cos(a) * radius * k, math.sin(a) * radius * k
        z = -depth * (1 - k) * 0.80
        m.crystal((x, y, z + 3), (x * 1.05, y * 1.05, z - rng.uniform(5, 11)), rng.uniform(1.0, 2.2), ("sky", "sky_glow", "crystal"))
    c = Model()
    c.add(points, faces, "stone")
    m.object(name)
    c.object(name + "_col")


def sky_tree():
    m, c = Model(), Model()
    m.prism((0, 0, -0.6), (0.3, 0.1, 3.4), 0.85, 0.55, 6, ("bark", "stone_dark"))
    m.prism((0.3, 0.1, 3.4), (-0.2, 0.3, 7.0), 0.55, 0.34, 6, ("bark", "stone_dark"))
    m.prism((0.2, 0.1, 4.4), (2.6, 0.4, 6.6), 0.30, 0.16, 5, "bark")
    m.prism((0.1, 0.2, 5.0), (-2.4, -0.7, 7.0), 0.28, 0.15, 5, "bark")
    shades = ("leaf_dark", "leaf", "leaf_light")
    for i, (x, y, z, r) in enumerate(((-0.2, 0.3, 8.6, 2.9), (2.9, 0.5, 7.4, 1.9), (-2.7, -0.8, 7.7, 2.0), (0.4, -1.6, 7.2, 1.7), (0.0, 2.2, 7.6, 1.7))):
        m.blob((x, y, z), r, shades, 0.72, i)
    for x, y, z in ((2.9, 0.5, 5.7), (-2.6, -0.9, 5.9), (0.5, -1.8, 5.6)):
        m.gem((x, y, z), 0.14, 0.24, ("white_glow", "gold_glow"), 5)
    c.box((0.1, 0.1, 3.2), (1.4, 1.4, 7.6), "stone")
    m.object("sky_tree")
    c.object("sky_tree_col")


def sky_crystal():
    m, c = Model(), Model()
    tints = ("sky", "sky_glow", "sky_deep", "sky_glow", "white_glow")
    m.crystal((0, 0, -0.5), (0.4, 0, 6.4), 1.15, tints, 6)
    for i in range(5):
        a = 2 * math.pi * i / 5 + 0.3
        k = 1.0 + 0.35 * (i % 3)
        m.crystal((math.cos(a) * 0.9, math.sin(a) * 0.9, -0.4), (math.cos(a) * 2.3 * k, math.sin(a) * 2.3 * k, 2.2 * k), 0.5, ("crystal", "crystal_light", "purple_glow") if i % 2 else tints)
    c.box((0.2, 0, 2.4), (2.4, 2.4, 5.4), "stone")
    m.object("sky_crystal")
    c.object("sky_crystal_col")


def sky_cloud():
    m = Model()
    for i, (x, y, z, r) in enumerate(((0, 0, 0, 9), (9, 2, -1, 6.5), (-9, -1, -1, 7), (4, -6, -1.5, 6), (-4, 6, -1.5, 6), (15, -1, -2, 4), (-15, 2, -2, 4))):
        m.blob((x, y, z), r, ("cloud_shade", "cloud", "cloud"), 0.42, 40 + i, 0.08)
    m.object("sky_cloud")


# ---------------------------------------------------------------- enemies

def feather_wing(m, side, root, length, count, tints, drop=0.35):
    """A fan of feathers from the shoulder outwards."""
    x, y, z = root
    m.prism(root, (x + side * length * 0.55, y + 0.1, z + length * 0.28), 0.14 * length / 3, 0.08 * length / 3, 5, "gold")
    for i in range(count):
        k = i / (count - 1)
        angle = 70 - 105 * k
        size = length * (1.0 - 0.45 * k)
        bx, bz = x + side * length * 0.5 * (1 - k), z + length * 0.25 * (1 - k)
        m.matrix = Matrix.Translation((bx, y + 0.05 + 0.03 * i, bz)) @ Euler((0, math.radians(side * (90 - angle)), 0)).to_matrix().to_4x4()
        w = length * 0.11
        m.plate([(-w * 0.6, 0), (-w, size * 0.6), (0, size), (w, size * 0.6), (w * 0.6, 0)], 0.07, tints[i % len(tints)])
    m.matrix = Matrix.Identity(4)


def sky_seraph():
    rig = make_armature("sky_seraph_rig", {
        "Root": ((0, 0, 0), None), "Body": ((0, 0, 3.0), "Root"), "Head": ((0, -0.1, 4.2), "Body"), "Halo": ((0, 0, 3.0), "Body"),
        "WingL": ((0.45, 0.3, 3.7), "Body"), "WingR": ((-0.45, 0.3, 3.7), "Body"), "ArmL": ((0.75, 0, 3.7), "Body"), "ArmR": ((-0.75, 0, 3.7), "Body")})
    m = Model()
    m.bone = "Body"
    m.prism((0, 0, 3.0), (0, 0, 4.0), 0.40, 0.75, 6, ("marble", "marble_shade"))
    m.prism((0, 0, 3.0), (0, 0.15, 1.2), 0.42, 0.05, 6, ("sky", "sky_deep", "sky_glow"))
    m.gem((0, -0.55, 3.55), 0.24, 0.34, ("sky_glow", "white_glow"))
    m.ring((0, 0, 3.0), 0.48, 0.16, 0.18, 6, "gold", axis="Z")
    for side in (-1, 1):
        m.gem((side * 0.78, 0, 3.95), 0.34, 0.24, ("gold", "gold_dark"))
        m.box((side * 0.32, -0.12, 2.3), (0.36, 0.10, 1.2), "feather", (8, side * 8, 0), 1.2)
    m.bone = "Head"
    m.prism((0, -0.05, 4.1), (0, -0.05, 4.95), 0.30, 0.42, 6, ("marble", "marble_shade"))
    m.box((0, -0.42, 4.6), (0.50, 0.12, 0.12), "sky_glow")
    for i in range(5):
        a = math.radians(-60 + i * 30)
        m.prism((math.sin(a) * 0.38, 0.05, 4.9), (math.sin(a) * 0.72, 0.1, 5.15 + math.cos(a) * 0.55), 0.09, 0, 4, "gold_glow")
    m.bone = "Halo"
    m.ring((0, 0.0, 3.0), 1.75, 0.16, 0.12, 16, ("gold_glow", "gold", "gold"), axis="Z")
    for i in range(4):
        a = math.pi / 2 * i
        m.gem((math.cos(a) * 1.75, math.sin(a) * 1.75, 3.0), 0.16, 0.42, ("sky_glow", "white_glow"), 4)
    for side, bone in ((1, "WingL"), (-1, "WingR")):
        m.bone = bone
        feather_wing(m, side, (side * 0.45, 0.3, 3.7), 2.9, 6, ("feather", "feather_shade"))
    for side, bone in ((1, "ArmL"), (-1, "ArmR")):
        m.bone = bone
        m.prism((side * 0.8, 0, 3.7), (side * 1.1, -0.15, 2.7), 0.17, 0.13, 5, "marble_shade")
        m.prism((side * 1.1, -0.15, 2.7), (side * 1.05, -0.8, 2.2), 0.17, 0.12, 5, "gold")
        m.gem((side * 1.05, -0.95, 2.15), 0.18, 0.26, ("sky_glow", "white_glow"))
    m.object("sky_seraph", rig)

    def idle(t, put):
        put("Body", (0, 0, 0), (0, 0, 0.22 * wave(t)))
        put("Halo", (6 * wave(t), 0, 90 * t))
        put("WingL", (0, -14 * wave(t, 2), 10 * wave(t, 2)))
        put("WingR", (0, 14 * wave(t, 2), -10 * wave(t, 2)))
        put("ArmL", (6 * wave(t, 1, 0.2), 0, 0))
        put("ArmR", (6 * wave(t, 1, 0.4), 0, 0))
        put("Head", (3 * wave(t, 1, 0.3), 0, 5 * wave(t)))

    def fly(t, put):
        put("Body", (18, 0, 0), (0, 0, 0.18 * wave(t)))
        put("Halo", (0, 0, 180 * t))
        put("WingL", (0, -32 * wave(t), 18 * wave(t, 1, 0.1)))
        put("WingR", (0, 32 * wave(t), -18 * wave(t, 1, 0.1)))
        put("ArmL", (-25, 0, 0))
        put("ArmR", (-25, 0, 0))
        put("Head", (-14, 0, 0))

    def attack(t, put):
        charge, release = ease(t, 0, 0.45), ease(t, 0.5, 0.6)
        k = charge * (1 - release)
        fade = 1 - ease(t, 0.75, 1)
        put("Body", (-14 * k + 22 * release * fade, 0, 0), (0, 0, 0.5 * k))
        put("ArmL", (-120 * charge * fade + 30 * release * fade, 0, 0))
        put("ArmR", (-120 * charge * fade + 30 * release * fade, 0, 0))
        put("WingL", (0, -40 * k, -25 * release * fade))
        put("WingR", (0, 40 * k, 25 * release * fade))
        put("Halo", (0, 0, 360 * t), scale=1 + 0.35 * k)

    def death(t, put):
        fall = ease(t, 0.25, 0.8)
        put("Root", (0, 0, 0), (0, 0, -1.4 * fall))
        put("Body", (-70 * fall, 20 * fall, 0), scale=1 - 0.35 * ease(t, 0.8, 1))
        put("WingL", (0, 60 * fall, 0))
        put("WingR", (0, -60 * fall, 0))
        put("Halo", (40 * fall, 30 * fall, 400 * t), scale=max(0.01, 1 - ease(t, 0.3, 0.7)))

    animate(rig, "Idle", 60, idle)
    animate(rig, "Walk", 24, fly)
    animate(rig, "Attack", 36, attack)
    animate(rig, "Death", 40, death)


def humanoid_walk(put, t, swing, bounce):
    put("Body", (4, 0, 4 * wave(t)), (0, 0, bounce * abs(wave(t))))
    put("LegL", (swing * wave(t), 0, 0))
    put("LegR", (-swing * wave(t), 0, 0))
    put("ArmL", (-swing * 0.6 * wave(t), 0, 0))
    put("ArmR", (swing * 0.35 * wave(t), 0, 0))


def tower_sentinel():
    rig = make_armature("tower_sentinel_rig", {
        "Root": ((0, 0, 0), None), "Body": ((0, 0, 2.2), "Root"), "Head": ((0, -0.1, 4.5), "Body"),
        "ArmL": ((1.25, 0, 4.0), "Body"), "ArmR": ((-1.25, 0, 4.0), "Body"), "LegL": ((0.55, 0, 2.2), "Root"), "LegR": ((-0.55, 0, 2.2), "Root")})
    m = Model()
    m.bone = "Body"
    m.box((0, 0, 2.35), (1.5, 0.95, 0.6), "iron_dark")
    m.box((0, 0, 3.5), (1.75, 1.15, 1.9), "stone", taper=1.28)
    m.box((0, -0.68, 3.65), (1.35, 0.22, 1.3), "gold_dark", (-6, 0, 0), 1.15)
    m.gem((0, -0.86, 3.75), 0.28, 0.40, ("sky_glow", "white_glow"))
    m.ring((0, 0, 2.7), 0.95, 0.18, 0.2, 8, "gold", axis="Z")
    for side in (-1, 1):
        m.box((side * 1.3, 0, 4.5), (1.05, 1.25, 0.65), "gold", (0, side * 14, 0), 0.75)
        m.prism((side * 1.4, 0, 4.75), (side * 1.75, 0, 5.6), 0.18, 0, 4, "gold_glow")
        m.box((side * 0.4, -0.55, 1.75), (0.55, 0.12, 0.9), "purple", (-6, 0, 0))
    m.box((0, 0.72, 3.0), (1.7, 0.12, 2.9), "purple", (-6, 0, 0), 0.8)
    m.bone = "Head"
    m.box((0, -0.1, 4.95), (0.85, 0.9, 0.95), "iron", taper=0.8)
    m.box((0, -0.56, 4.92), (0.62, 0.10, 0.14), "sky_glow")
    m.box((0, -0.1, 5.55), (0.14, 1.0, 0.45), "purple_glow", taper=0.6)
    for side, bone in ((1, "ArmL"), (-1, "ArmR")):
        m.bone = bone
        m.prism((side * 1.4, 0, 4.1), (side * 1.6, 0, 3.0), 0.30, 0.26, 6, "iron_dark")
        m.prism((side * 1.6, 0, 3.05), (side * 1.55, -0.45, 2.0), 0.38, 0.30, 6, ("stone", "stone_light"))
        m.box((side * 1.55, -0.5, 1.85), (0.48, 0.48, 0.45), "gold_dark")
    m.bone = "ArmR"
    m.prism((-1.55, -0.55, -0.2), (-1.55, -0.55, 5.4), 0.10, 0.10, 6, "wood_dark")
    m.crystal((-1.55, -0.55, 5.2), (-1.55, -0.55, 7.0), 0.26, ("sky_glow", "steel"), 4)
    for side in (-1, 1):
        m.matrix = Matrix.Translation((-1.55, -0.55, 5.3)) @ Euler((0, math.radians(side * 62), 0)).to_matrix().to_4x4()
        m.plate([(-0.18, 0), (-0.30, 0.7), (0, 1.35), (0.30, 0.7), (0.18, 0)], 0.12, "steel")
    m.matrix = Matrix.Identity(4)
    m.bone = "ArmL"
    m.matrix = Matrix.Translation((1.62, -0.92, 2.6))
    m.plate(kite(0.85, 1.05, 1.25), 0.16, "gold", "gold_dark", 0.14)
    m.matrix = Matrix.Translation((1.62, -1.03, 2.6))
    m.plate(kite(0.62, 0.80, 0.98), 0.10, ("marble", "marble_shade"), "gold_dark", 0.16)
    m.matrix = Matrix.Identity(4)
    for side, bone in ((1, "LegL"), (-1, "LegR")):
        m.bone = bone
        m.prism((side * 0.55, 0, 2.3), (side * 0.6, 0, 1.1), 0.36, 0.32, 6, "iron_dark")
        m.box((side * 0.6, -0.05, 0.75), (0.75, 0.85, 1.0), "stone", taper=0.85)
        m.box((side * 0.6, -0.2, 0.17), (0.85, 1.25, 0.34), "gold_dark")
    m.object("tower_sentinel", rig)

    def idle(t, put):
        put("Body", (0, 0, 0), (0, 0, 0.05 * wave(t)))
        put("Head", (0, 0, 12 * wave(t, 1)))
        put("ArmL", (2 * wave(t), 0, 0))
        put("ArmR", (2 * wave(t, 1, 0.3), 0, 0))

    def attack(t, put):
        lift, strike = ease(t, 0, 0.4), ease(t, 0.46, 0.58)
        fade = 1 - ease(t, 0.75, 1)
        put("Body", (-12 * lift * (1 - strike) + 24 * strike * fade, 0, (-28 * lift + 56 * strike) * fade), (0, 0, -0.15 * strike * fade))
        put("ArmR", ((-105 * lift + 35 * strike) * fade, 0, (-20 * lift + 45 * strike) * fade))
        put("ArmL", (-35 * lift * fade, 0, 0))
        put("LegL", (-22 * lift * fade, 0, 0))
        put("LegR", (18 * lift * fade, 0, 0))

    def death(t, put):
        kneel, fall = ease(t, 0, 0.4), ease(t, 0.45, 0.85)
        put("Root", (85 * fall, 0, 0), (0, 0, -0.9 * kneel * (1 - fall) + 0.3 * fall))
        put("Body", (14 * kneel, 0, 0))
        put("Head", (28 * kneel, 0, 0))
        put("LegL", (-50 * kneel * (1 - fall), 0, 0))
        put("LegR", (45 * kneel * (1 - fall), 0, 0))
        put("ArmL", (30 * kneel, 0, 0))
        put("ArmR", (-40 * kneel, 0, 0))

    animate(rig, "Idle", 60, idle)
    animate(rig, "Walk", 32, lambda t, put: humanoid_walk(put, t, 28, 0.14))
    animate(rig, "Attack", 40, attack)
    animate(rig, "Death", 45, death)


def crystal_stalker():
    rig = make_armature("crystal_stalker_rig", {
        "Root": ((0, 0, 0), None), "Body": ((0, 0, 1.7), "Root"), "Head": ((0, -1.15, 2.1), "Body"), "Jaw": ((0, -1.4, 1.95), "Head"), "Tail": ((0, 1.1, 1.9), "Body"),
        "FL": ((0.5, -0.8, 1.7), "Root"), "FR": ((-0.5, -0.8, 1.7), "Root"), "BL": ((0.5, 0.9, 1.7), "Root"), "BR": ((-0.5, 0.9, 1.7), "Root")})
    m = Model()
    m.bone = "Body"
    m.prism((0, 1.25, 1.75), (0, 0.1, 1.75), 0.42, 0.62, 6, ("shadow", "shadow_light"))
    m.prism((0, 0.1, 1.75), (0, -1.15, 2.0), 0.62, 0.46, 6, ("shadow", "shadow_light"))
    for i, (y, h, r) in enumerate(((-0.9, 0.9, 0.20), (-0.35, 1.4, 0.26), (0.25, 1.2, 0.24), (0.8, 0.8, 0.18))):
        m.crystal((0, y, 2.1), (0, y + 0.45, 2.3 + h), r, ("crystal", "crystal_light", "purple_glow"))
        for side in (-1, 1):
            m.crystal((side * 0.25, y + 0.1, 2.05), (side * 0.75, y + 0.45, 2.15 + h * 0.55), r * 0.65, ("crystal_light", "crystal"))
    m.bone = "Head"
    m.prism((0, -1.05, 2.1), (0, -1.65, 2.2), 0.40, 0.44, 6, ("shadow_light", "shadow"))
    m.box((0, -2.05, 2.24), (0.55, 0.95, 0.34), "shadow", (6, 0, 0), 0.7)
    for side in (-1, 1):
        m.box((side * 0.25, -1.88, 2.42), (0.16, 0.28, 0.10), "eye", (0, side * 24, side * 12))
        m.crystal((side * 0.28, -1.45, 2.4), (side * 0.62, -0.75, 3.25), 0.14, ("crystal", "purple_glow"))
        for i in range(3):
            m.prism((side * 0.2, -1.95 - i * 0.2, 2.08), (side * 0.2, -1.95 - i * 0.2, 1.86), 0.05, 0, 4, "crystal_light")
    m.bone = "Jaw"
    m.box((0, -1.95, 1.90), (0.44, 0.90, 0.16), "shadow_light")
    m.bone = "Tail"
    m.prism((0, 1.15, 1.8), (0, 2.1, 2.05), 0.28, 0.17, 5, "shadow")
    m.prism((0, 2.1, 2.05), (0, 2.9, 2.6), 0.17, 0.08, 5, "shadow_light")
    m.crystal((0, 2.8, 2.5), (0, 3.6, 3.3), 0.22, ("crystal", "purple_glow", "crystal_light"))
    for bone, side, y in (("FL", 1, -0.8), ("FR", -1, -0.8), ("BL", 1, 0.9), ("BR", -1, 0.9)):
        m.bone = bone
        bend = 0.25 if y < 0 else -0.3
        m.prism((side * 0.5, y, 1.8), (side * 0.68, y + bend, 0.95), 0.25, 0.17, 5, "shadow_light")
        m.prism((side * 0.68, y + bend, 0.98), (side * 0.68, y - 0.05, 0.12), 0.15, 0.10, 5, "shadow")
        m.box((side * 0.68, y - 0.2, 0.09), (0.28, 0.5, 0.18), "shadow_light")
        for k in (-0.09, 0.09):
            m.prism((side * 0.68 + k, y - 0.42, 0.1), (side * 0.68 + k, y - 0.7, 0.02), 0.05, 0, 4, "purple_glow")
    m.object("crystal_stalker", rig)

    def idle(t, put):
        put("Body", (1.5 * wave(t), 0, 0), (0, 0, 0.05 * wave(t)))
        put("Head", (3 * wave(t, 1, 0.2), 0, 8 * wave(t, 1, 0.1)))
        put("Tail", (4 * wave(t), 0, 14 * wave(t, 1, 0.4)))
        put("Jaw", (6 + 5 * wave(t, 2), 0, 0))

    def run(t, put):
        put("Body", (7 * wave(t), 0, 0), (0, 0, 0.22 * wave(t, 1, 0.25)))
        put("FL", (44 * wave(t), 0, 0))
        put("FR", (44 * wave(t, 1, -0.08), 0, 0))
        put("BL", (-44 * wave(t, 1, 0.05), 0, 0))
        put("BR", (-44 * wave(t, 1, -0.03), 0, 0))
        put("Head", (-6 * wave(t), 0, 0))
        put("Tail", (-14 * wave(t), 0, 10 * wave(t)))

    def attack(t, put):
        crouch, leap = ease(t, 0, 0.3), ease(t, 0.34, 0.5)
        fade = 1 - ease(t, 0.7, 1)
        k = crouch * (1 - leap)
        put("Root", (0, 0, 0), (0, (0.35 * k - 1.3 * leap * fade), 0.45 * leap * fade * (1 - ease(t, 0.5, 0.7))))
        put("Body", (10 * k - 16 * leap * fade, 0, 0), (0, 0, -0.4 * k))
        put("Head", (-22 * leap * fade, 0, 0))
        put("Jaw", (42 * crouch * (1 - ease(t, 0.5, 0.58)), 0, 0))
        put("FL", (-58 * leap * fade + 16 * k, 0, 0))
        put("FR", (-58 * leap * fade + 16 * k, 0, 0))
        put("BL", (30 * leap * fade - 16 * k, 0, 0))
        put("BR", (30 * leap * fade - 16 * k, 0, 0))
        put("Tail", (-30 * k + 20 * leap * fade, 0, 0))

    def death(t, put):
        fall = ease(t, 0.05, 0.55)
        put("Root", (0, 88 * fall, 0), (0, 0, 0.45 * fall))
        put("Head", (-20 * fall, 0, 16 * fall))
        put("Jaw", (35 * fall, 0, 0))
        put("Tail", (18 * fall, 0, 25 * fall))
        for i, bone in enumerate(("FL", "FR", "BL", "BR")):
            put(bone, (28 * fall * (1 if i % 2 else -1), 0, 0))

    animate(rig, "Idle", 50, idle)
    animate(rig, "Walk", 16, run, 1)
    animate(rig, "Attack", 26, attack, 1)
    animate(rig, "Death", 30, death)


def sky_warden():
    rig = make_armature("sky_warden_rig", {
        "Root": ((0, 0, 0), None), "Body": ((0, 0, 4.4), "Root"), "Head": ((0, -0.1, 7.7), "Body"), "Halo": ((0, 0.9, 8.4), "Body"),
        "ArmL": ((1.75, 0, 7.0), "Body"), "ArmR": ((-1.75, 0, 7.0), "Body"), "Sword": ((-2.5, -0.9, 4.2), "ArmR"),
        "WingUL": ((0.7, 0.8, 6.9), "Body"), "WingUR": ((-0.7, 0.8, 6.9), "Body"), "WingDL": ((0.6, 0.8, 5.6), "Body"), "WingDR": ((-0.6, 0.8, 5.6), "Body"),
        "Shards": ((0, 0, 3.4), "Root")})
    m = Model()
    m.bone = "Body"
    m.prism((0, 0, 4.4), (0, 0, 5.6), 0.80, 1.05, 8, ("marble", "marble_shade"))
    m.box((0, 0, 6.5), (2.5, 1.6, 2.0), "marble", taper=1.25)
    m.box((0, -0.92, 6.7), (2.0, 0.3, 1.5), "gold", (-5, 0, 0), 1.2)
    m.gem((0, -1.18, 6.75), 0.42, 0.62, ("sky_glow", "white_glow", "sky"))
    m.ring((0, 0, 4.7), 1.02, 0.28, 0.35, 8, ("gold", "gold_dark"), axis="Z")
    for i in range(8):
        a = 2 * math.pi * i / 8
        x, y = math.cos(a), math.sin(a)
        m.matrix = Matrix.Translation((x * 0.85, y * 0.75, 4.6)) @ Euler((0, 0, a + math.pi / 2)).to_matrix().to_4x4() @ Euler((math.radians(-14), 0, 0)).to_matrix().to_4x4()
        m.plate([(-0.38, 0), (-0.55, -1.9), (0, -2.9), (0.55, -1.9), (0.38, 0)], 0.12, ("sky_deep", "sky") if i % 2 else ("marble", "marble_shade"))
    m.matrix = Matrix.Identity(4)
    m.crystal((0, 0, 4.2), (0, 0.1, 0.9), 0.62, ("sky_glow", "sky", "white_glow"), 6)
    for side in (-1, 1):
        m.box((side * 1.95, 0, 7.75), (1.7, 1.9, 0.9), "gold", (0, side * 16, 0), 0.7)
        for i in range(3):
            m.prism((side * (1.6 + i * 0.45), 0, 8.0), (side * (1.9 + i * 0.75), 0.1, 9.3 - i * 0.35), 0.22, 0, 5, ("gold_glow", "gold"))
    m.bone = "Head"
    m.prism((0, -0.1, 7.7), (0, -0.1, 8.95), 0.50, 0.66, 8, ("marble", "marble_shade"))
    m.box((0, -0.70, 8.45), (0.85, 0.16, 0.18), "sky_glow")
    m.box((0, -0.74, 8.05), (0.14, 0.12, 0.6), "gold")
    for i in range(7):
        a = math.radians(-78 + i * 26)
        m.prism((math.sin(a) * 0.60, 0, 8.9), (math.sin(a) * 1.15, 0.1, 9.3 + math.cos(a) * 1.1), 0.15, 0, 4, ("gold_glow", "gold"))
    m.bone = "Halo"
    m.ring((0, 0.9, 8.4), 2.1, 0.24, 0.16, 20, ("gold_glow", "gold"))
    for i in range(10):
        a = 2 * math.pi * i / 10
        m.prism((math.cos(a) * 2.2, 0.9, 8.4 + math.sin(a) * 2.2), (math.cos(a) * 2.95, 0.9, 8.4 + math.sin(a) * 2.95), 0.14, 0, 4, "white_glow" if i % 2 else "gold_glow")
    for side, bone in ((1, "ArmL"), (-1, "ArmR")):
        m.bone = bone
        m.prism((side * 1.95, 0, 7.2), (side * 2.4, 0, 5.6), 0.42, 0.34, 6, "marble_shade")
        m.prism((side * 2.4, 0, 5.7), (side * 2.5, -0.75, 4.4), 0.52, 0.38, 6, ("gold", "gold_dark"))
        m.box((side * 2.5, -0.88, 4.2), (0.6, 0.6, 0.6), "marble")
    m.bone = "ArmL"
    m.gem((2.5, -1.5, 4.2), 0.42, 0.6, ("sky_glow", "white_glow"))
    m.bone = "Sword"
    m.prism((-2.5, -0.9, 3.4), (-2.5, -0.9, 5.0), 0.12, 0.12, 6, "purple_dark")
    m.box((-2.5, -0.9, 5.1), (1.6, 0.35, 0.3), "gold")
    m.matrix = Matrix.Translation((-2.5, -0.9, 5.2))
    m.plate([(-0.34, 0), (-0.42, 3.4), (0, 5.0), (0.42, 3.4), (0.34, 0)], 0.16, ("sky", "steel"), "steel", 0.06)
    m.box((0, -0.12, 1.8), (0.12, 0.12, 3.0), "sky_glow")
    m.matrix = Matrix.Identity(4)
    for side, up, down in ((1, "WingUL", "WingDL"), (-1, "WingUR", "WingDR")):
        m.bone = up
        feather_wing(m, side, (side * 0.7, 0.8, 6.9), 6.2, 8, ("feather", "feather_shade", "feather"))
        m.bone = down
        m.matrix = Matrix.Identity(4)
        feather_wing(m, side, (side * 0.6, 0.95, 5.6), 4.0, 6, ("sky", "feather_shade"))
    m.bone = "Shards"
    for i in range(6):
        a = 2 * math.pi * i / 6
        x, y = math.cos(a) * 3.3, math.sin(a) * 3.3
        m.crystal((x, y, 2.7), (x, y, 4.3), 0.28, ("sky_glow", "crystal_light", "sky"))
    m.object("sky_warden", rig)

    def wings(put, lift, sway=0.0):
        put("WingUL", (0, -lift, sway))
        put("WingUR", (0, lift, -sway))
        put("WingDL", (0, -lift * 0.7, sway))
        put("WingDR", (0, lift * 0.7, -sway))

    def idle(t, put):
        put("Body", (0, 0, 0), (0, 0, 0.3 * wave(t)))
        put("Head", (2 * wave(t, 1, 0.2), 0, 0))
        put("Halo", (0, 72 * t, 0))
        put("Shards", (0, 0, 60 * t), (0, 0, 0.2 * wave(t, 1, 0.5)))
        put("ArmL", (-8 + 4 * wave(t, 1, 0.3), 0, 0))
        put("ArmR", (-4 + 3 * wave(t, 1, 0.1), 0, 0))
        wings(put, 9 * wave(t, 1, 0.1), 6 * wave(t))

    def fly(t, put):
        put("Body", (14, 0, 0), (0, 0, 0.25 * wave(t)))
        put("Head", (-10, 0, 0))
        put("Halo", (0, 72 * t, 0))
        put("Shards", (0, 0, 120 * t))
        put("ArmL", (22, 0, 0))
        put("ArmR", (26, 0, 0))
        wings(put, 24 * wave(t), 12 * wave(t, 1, 0.1))

    def attack(t, put):
        lift, strike = ease(t, 0, 0.42), ease(t, 0.47, 0.58)
        fade = 1 - ease(t, 0.75, 1)
        put("Body", ((-14 * lift + 40 * strike) * fade, 0, (-26 * lift + 50 * strike) * fade), (0, 0, (0.7 * lift - 1.1 * strike) * fade))
        put("ArmR", ((-150 * lift + 95 * strike) * fade, 0, 0))
        put("Sword", ((-25 * lift + 75 * strike) * fade, 0, 0))
        put("ArmL", (-30 * lift * fade, 0, 0))
        put("Halo", (0, 144 * t, 0))
        put("Shards", (0, 0, 240 * t))
        wings(put, (30 * lift - 48 * strike) * fade)

    def cast(t, put):
        lift, burst = ease(t, 0, 0.45), ease(t, 0.55, 0.65)
        fade = 1 - ease(t, 0.8, 1)
        put("Body", (-10 * lift * fade, 0, 0), (0, 0, 1.2 * lift * fade))
        put("ArmL", (-150 * lift * fade, 0, 0))
        put("ArmR", (-120 * lift * fade, 0, 0))
        put("Halo", (0, 360 * t, 0), scale=1 + 0.5 * lift * fade)
        put("Shards", (0, 0, 480 * t), (0, 0, 1.6 * lift * fade), 1 + 0.6 * burst * fade)
        wings(put, (34 * lift - 40 * burst) * fade)

    def death(t, put):
        shake, fall = wave(t, 16) * (1 - ease(t, 0.35, 0.45)) * 5, ease(t, 0.42, 0.8)
        put("Root", (0, 0, 0), (0, 0, -2.6 * fall))
        put("Body", (62 * fall, 0, shake))
        put("Head", (24 * fall, 0, 0))
        put("ArmL", (-40 * fall, 0, 0))
        put("ArmR", (-30 * fall, 0, 0))
        put("Halo", (0, 500 * t, 0), scale=max(0.01, 1 - ease(t, 0.35, 0.6)))
        put("Shards", (0, 0, 500 * t), (0, 0, -2 * fall), max(0.01, 1 - ease(t, 0.5, 0.75)))
        wings(put, 20 * ease(t, 0, 0.3) - 75 * fall)

    animate(rig, "Idle", 80, idle)
    animate(rig, "Walk", 40, fly)
    animate(rig, "Attack", 45, attack)
    animate(rig, "Cast", 50, cast)
    animate(rig, "Death", 75, death)


# ---------------------------------------------------------------- driver

def clear():
    for collection in (bpy.data.objects, bpy.data.meshes, bpy.data.armatures, bpy.data.actions, bpy.data.cameras, bpy.data.lights):
        for item in list(collection):
            collection.remove(item)


def export(name):
    animated = len(bpy.data.actions) > 0
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, name + ".fbx"), use_selection=True, object_types={"MESH", "ARMATURE", "EMPTY"},
        axis_forward="-Z", axis_up="Y", apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", bake_space_transform=not animated,
        mesh_smooth_type="FACE", add_leaf_bones=False, use_armature_deform_only=False, path_mode="STRIP",
        bake_anim=animated, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0)


def preview(name, size=384, transparent=False, action=None, when=0.0):
    scene = bpy.context.scene
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and not o.name.endswith("_col")]
    for o in bpy.data.objects:
        o.hide_render = o.name.endswith("_col")
    for rig in (o for o in bpy.data.objects if o.type == "ARMATURE"):
        if action:
            rig.animation_data.action = bpy.data.actions[action]
            scene.frame_set(int(when * bpy.data.actions[action].frame_range[1]))
    corners = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
    low = Vector([min(c[i] for c in corners) for i in range(3)])
    high = Vector([max(c[i] for c in corners) for i in range(3)])
    center, radius = (low + high) / 2, (high - low).length / 2
    direction = Vector((0.55, -1.0, 0.42)).normalized() if not transparent else Vector((0.35, -1.0, 0.18)).normalized()
    camera = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(camera)
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = radius * 2.02
    camera.data.clip_end = 5000
    camera.location = center + direction * radius * 4
    camera.rotation_euler = (-direction).to_track_quat("-Z", "Y").to_euler()
    scene.camera = camera
    extra = [camera]
    for energy, rotation in ((3.2, (50, 8, 28)), (1.2, (70, 0, -120))):
        light = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
        light.data.energy = energy
        light.rotation_euler = [math.radians(a) for a in rotation]
        scene.collection.objects.link(light)
        extra.append(light)
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.film_transparent = transparent
    scene.view_settings.view_transform = "Standard"
    scene.world.use_nodes = True
    background = next(n for n in scene.world.node_tree.nodes if n.type == "BACKGROUND")
    background.inputs[0].default_value = (0.32, 0.38, 0.52, 1)
    background.inputs[1].default_value = 0.7
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.filepath = name
    bpy.ops.render.render(write_still=True)
    for o in extra:
        bpy.data.objects.remove(o)


ASSETS = {
    "shield_wooden": shield_wooden, "shield_phasium": shield_phasium, "shield_celestial": shield_celestial,
    "celestial_key": celestial_key, "sky_shard": sky_shard, "warden_core": warden_core,
    "op_chest": op_chest, "sky_portal": sky_portal,
    "sky_pillar": sky_pillar, "sky_wall": sky_wall, "sky_roof": sky_roof, "sky_stairs": sky_stairs, "sky_tower": sky_tower,
    "sky_altar": sky_altar, "sky_bridge": sky_bridge,
    "sky_island_main": lambda: island("sky_island_main", 105, 62, 16, 48, 5, 0.42),
    "sky_island_small": lambda: island("sky_island_small", 38, 30, 8, 28, 9, 0.60),
    "sky_tree": sky_tree, "sky_crystal": sky_crystal, "sky_cloud": sky_cloud,
    "sky_seraph": sky_seraph, "tower_sentinel": tower_sentinel, "crystal_stalker": crystal_stalker, "sky_warden": sky_warden,
}
ICONS = {"shield_wooden", "shield_phasium", "shield_celestial", "celestial_key", "sky_shard", "warden_core"}


def main():
    os.makedirs(OUT, exist_ok=True)
    clear()
    scene = bpy.context.scene
    scene.render.fps = FPS
    if scene.world is None:
        scene.world = bpy.data.worlds.new("World")
    make_palette()
    for index, (name, build) in enumerate(ASSETS.items()):
        if index % PARTS != PART:
            continue
        clear()
        build()
        triangles = sum(len(p.vertices) - 2 for o in bpy.data.objects if o.type == "MESH" and not o.name.endswith("_col") for p in o.data.polygons)
        export(name)
        print("MODEL %s: %d triangles, clips %s" % (name, triangles, ",".join(a.name for a in bpy.data.actions)))
        if name in ICONS:
            preview(os.path.join(OUT, name + "_icon.png"), 128, True)
        if PREVIEW:
            os.makedirs(PREVIEW, exist_ok=True)
            preview(os.path.join(PREVIEW, name + ".png"))
            for action, when in (("Walk", 0.25), ("Attack", 0.6), ("Death", 0.95), ("Open", 0.7), ("Cast", 0.6)):
                if action in bpy.data.actions:
                    preview(os.path.join(PREVIEW, "%s_%s.png" % (name, action.lower())), 384, False, action, when)


main()
