"""Builds the VITAL VR examination kit (the doctor's instruments and case) with Blender's Python module.

Usage:  uv run --no-project --python 3.11 --with bpy python tools/Build-ExamKitModel.py [--render out.png]
Output: Assets/_Project/Resources/Visual/Equipment/ExamKit.glb

Generic, unbranded devices. Every node keeps its origin on the origin of the tool it belongs to, and its size
matches the box that MedicalProcedureRig used before, so colliders, grab points, the code-driven readings and the
storage layout keep working. Unity axes are used throughout (x right, y up, z forward; the user stands at -z).

Nodes exported (names are read by MedicalProcedureRig):
  BP_Monitor        automatic blood-pressure monitor, 0.14 x 0.045 x 0.10
  BP_CuffFolded     folded cuff resting beside the monitor
  BP_CuffWrapped    cuff closed around an upper arm; its axis is local z, origin on the arm axis
  Oximeter_Base     lower jaw of the fingertip pulse oximeter (finger along z, enters from -z)
  Oximeter_Top      upper jaw with the display; origin on the hinge, Euler(18, 0, 0) opens it
  Glucometer        glucose meter, 0.07 x 0.03 x 0.11
  Glucometer_Strip  test strip in the port at +z
  Phone             rugged emergency handset, 0.07 x 0.018 x 0.14
  AutoInjector      training auto-injector pen along z
  Bandage           rolled crepe bandage
  Stetho_Chestpiece stethoscope chest piece; the tubing starts at (0, 0.02, 0.018)
  Case              open first-aid case: tray, foam insert and standing lid
"""
import argparse
import math
import sys
from pathlib import Path

import bpy
import bmesh
from mathutils import Matrix, Vector

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'Assets/_Project/Resources/Visual/Equipment/ExamKit.glb'


def U(x, y, z):
    """Unity position -> Blender position."""
    return Vector((-x, -z, y))


def S(x, y, z):
    """Unity size -> Blender size."""
    return Vector((x, z, y))


MATS = {}


def srgb(hex_value):
    h = hex_value.lstrip('#')
    out = []
    for i in (0, 2, 4):
        c = int(h[i:i + 2], 16) / 255
        out.append(c / 12.92 if c <= .04045 else ((c + .055) / 1.055) ** 2.4)
    return tuple(out)


def mat(name, color, rough=.5, metal=0., emit=None, emit_strength=0.):
    if name in MATS:
        return MATS[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes['Principled BSDF']
    bsdf.inputs['Base Color'].default_value = (*srgb(color), 1)
    bsdf.inputs['Roughness'].default_value = rough
    bsdf.inputs['Metallic'].default_value = metal
    if emit is not None:
        bsdf.inputs['Emission Color'].default_value = (*srgb(emit), 1)
        bsdf.inputs['Emission Strength'].default_value = emit_strength
    MATS[name] = m
    return m


def smooth(o):
    for p in o.data.polygons:
        p.use_smooth = True


def bevel(o, width, segments):
    if width <= 0:
        return
    mod = o.modifiers.new('bevel', 'BEVEL')
    mod.width = width
    mod.segments = segments
    mod.limit_method = 'ANGLE'
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier=mod.name)


def box(name, centre, size, radius, material, segments=3):
    """Rounded box; centre and size in Unity units."""
    bpy.ops.mesh.primitive_cube_add(size=1, location=U(*centre))
    o = bpy.context.active_object
    o.name = name
    o.scale = S(*size)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bevel(o, radius, segments)
    o.data.materials.append(material)
    smooth(o)
    return o


AXIS = {'y': (0, 0, 0), 'z': (math.pi / 2, 0, 0), 'x': (0, math.pi / 2, 0)}


def cyl(name, centre, radius, depth, material, axis='y', verts=24, round_edge=0., radius2=None):
    """Cylinder (or cone when radius2 is given) whose axis is the Unity axis named."""
    if radius2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=depth, location=U(*centre),
                                            rotation=AXIS[axis])
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=radius, radius2=radius2, depth=depth,
                                        location=U(*centre), rotation=AXIS[axis])
    o = bpy.context.active_object
    o.name = name
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    bevel(o, round_edge, 2)
    o.data.materials.append(material)
    smooth(o)
    return o


def sphere(name, centre, radius, material, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=20, ring_count=12, radius=radius, location=U(*centre))
    o = bpy.context.active_object
    o.name = name
    o.scale = S(*scale)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    o.data.materials.append(material)
    smooth(o)
    return o


def tube(name, points, radius, material, resolution=10, sides=3):
    """Round tube through Unity points (smooth NURBS path)."""
    curve = bpy.data.curves.new(name, 'CURVE')
    curve.dimensions = '3D'
    curve.bevel_depth = radius
    curve.bevel_resolution = sides
    curve.resolution_u = resolution
    curve.use_fill_caps = True
    spline = curve.splines.new('NURBS')
    spline.points.add(len(points) - 1)
    for p, point in zip(spline.points, points):
        b = U(*point)
        p.co = (b.x, b.y, b.z, 1)
    spline.use_endpoint_u = True
    spline.order_u = min(4, len(points))
    o = bpy.data.objects.new(name, curve)
    bpy.context.collection.objects.link(o)
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.convert(target='MESH')
    o = bpy.context.active_object
    o.data.materials.append(material)
    smooth(o)
    return o


def plate(name, points2d, y, thickness, material):
    """Extruded polygon lying on a horizontal face. points2d are Unity (x, z) pairs; y is the height of its base."""
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    verts = [bm.verts.new(U(px, y, pz)) for px, pz in points2d]
    face = bm.faces.new(verts)
    bmesh.ops.recalc_face_normals(bm, faces=[face])
    if face.normal.z < 0:
        face.normal_flip()
    ext = bmesh.ops.extrude_face_region(bm, geom=[face])
    moved = [v for v in ext['geom'] if isinstance(v, bmesh.types.BMVert)]
    bmesh.ops.translate(bm, vec=Vector((0, 0, thickness)), verts=moved)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    o = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(o)
    o.data.materials.append(material)
    return o


def circle(cx, cz, r, n=20):
    return [(cx + r * math.cos(i * 2 * math.pi / n), cz + r * math.sin(i * 2 * math.pi / n)) for i in range(n)]


def text(name, body, centre_xz, size, y, material):
    """Flat text on a horizontal face, readable from the front (Unity -z)."""
    bpy.ops.object.text_add(location=U(centre_xz[0], y, centre_xz[1]))
    o = bpy.context.active_object
    o.data.body = body
    o.data.size = size
    o.data.extrude = .0003
    o.data.resolution_u = 2
    o.data.align_x = 'CENTER'
    o.data.align_y = 'CENTER'
    o.rotation_euler = (0, 0, math.pi)
    bpy.ops.object.convert(target='MESH')
    o = bpy.context.active_object
    o.name = name
    o.location.z += .0003
    o.data.materials.clear()
    o.data.materials.append(material)
    return o


def sleeve(name, inner, outer, length, material, gap_degrees=0., verts=28):
    """Open tube around Unity z (a cuff around an arm), optionally with a gap in its circumference."""
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    span = math.radians(360 - gap_degrees)
    count = verts + (1 if gap_degrees > 0 else 0)
    rings = []
    for z in (-length / 2, length / 2):
        for r in (inner, outer):
            rings.append([bm.verts.new(U(r * math.cos(math.pi / 2 + span * i / verts),
                                         r * math.sin(math.pi / 2 + span * i / verts), z)) for i in range(count)])
    a_in, a_out, b_in, b_out = rings
    n = count if gap_degrees <= 0 else count - 1
    for i in range(n):
        j = (i + 1) % count
        bm.faces.new([a_out[i], a_out[j], b_out[j], b_out[i]])
        bm.faces.new([a_in[j], a_in[i], b_in[i], b_in[j]])
        bm.faces.new([a_in[i], a_in[j], a_out[j], a_out[i]])
        bm.faces.new([b_in[j], b_in[i], b_out[i], b_out[j]])
    if gap_degrees > 0:
        bm.faces.new([a_in[0], a_out[0], b_out[0], b_in[0]])
        bm.faces.new([a_out[-1], a_in[-1], b_in[-1], b_out[-1]])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    o = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(o)
    o.data.materials.append(material)
    smooth(o)
    return o


def join(name, objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = name
    o.data.name = name
    return o


def set_origin(obj, unity_point):
    target = U(*unity_point)
    offset = target - obj.location
    obj.data.transform(Matrix.Translation(-offset))
    obj.location = target


def finish(obj, origin=(0, 0, 0)):
    set_origin(obj, origin)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    try:
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(40))
    except (AttributeError, RuntimeError):
        bpy.ops.object.shade_auto_smooth(angle=math.radians(40))
    return obj


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    white = mat('Kit_White', '#EEF0F0', .42)
    grey = mat('Kit_Grey', '#C3C9CC', .5)
    dark = mat('Kit_Dark', '#24282C', .7)
    rubber = mat('Kit_Rubber', '#15171A', .85)
    glass = mat('Kit_ScreenGlass', '#0A1316', .08)
    teal = mat('Kit_Teal', '#128C9E', .4)
    blue = mat('Kit_Blue', '#1E6FD0', .35)
    red = mat('Kit_Red', '#C8202B', .4)
    orange = mat('Kit_Orange', '#F0791C', .4)
    chrome = mat('Kit_Chrome', '#C9CED2', .22, 1.)
    fabric = mat('Kit_CuffFabric', '#2A3B55', .92)
    velcro = mat('Kit_Velcro', '#161D2B', .97)
    gauze = mat('Kit_Gauze', '#EDE7DA', .95)
    gauze_line = mat('Kit_GauzeLine', '#D3CABA', .95)
    gold = mat('Kit_Contact', '#C9A14A', .3, 1.)
    case_red = mat('Kit_CaseRed', '#B5171F', .45)
    case_trim = mat('Kit_CaseTrim', '#2B2E33', .6)
    foam = mat('Kit_Foam', '#33383D', .97)
    clear = mat('Kit_Window', '#9DB7BD', .15)
    red_glow = mat('Kit_RedLed', '#FF3B30', .3, emit='#FF3B30', emit_strength=.6)

    nodes = {}

    # ---------------------------------------------------------------- blood-pressure monitor
    p = [box('bp_base', (0, -.012, 0), (.142, .021, .102), .009, grey, 4),
         box('bp_shell', (0, .003, 0), (.138, .039, .098), .012, white, 4),
         box('bp_bezel', (0, .0222, 0), (.098, .003, .062), .004, dark, 2),
         box('bp_glass', (0, .0236, 0), (.091, .002, .055), .003, glass, 2),
         cyl('bp_start', (.058, .0235, -.016), .0085, .005, blue, 'y', 24, .0015),
         plate('bp_start_ring', circle(.058, -.016, .004, 16), .0262, .0004, white),
         cyl('bp_memory', (.058, .0232, .014), .0055, .004, grey, 'y', 20, .001),
         cyl('bp_port', (.0705, .002, .024), .0048, .008, dark, 'x', 16, .001)]
    for i, word in enumerate(('SYS', 'DIA', 'PUL')):
        p.append(text('bp_' + word, word, (-.0585, .018 - i * .018), .0058, .0226, case_trim))
    nodes['BP_Monitor'] = finish(join('BP_Monitor', p))

    # Folded cuff resting to the right of the monitor, with its coiled tube plugged into the port.
    cx = .105
    p = [box('cuff_fold', (cx, -.012, 0), (.082, .021, .142), .0095, fabric, 4),
         box('cuff_flap', (cx - .004, .0005, -.012), (.07, .005, .112), .0022, fabric, 2),
         box('cuff_velcro', (cx - .004, .0034, .028), (.058, .0012, .028), .0005, velcro, 1),
         box('cuff_label', (cx - .004, .0034, -.03), (.05, .0012, .04), .0005, white, 1),
         plate('cuff_artery', [(cx - .012, -.022), (cx + .004, -.022), (cx - .004, -.04)], .004, .0004, red),
         cyl('cuff_ring', (cx - .004, .001, .066), .0036, .05, chrome, 'x', 12, .001),
         tube('cuff_tube', [(.0745, .002, .024), (.084, .004, .03), (.094, .003, .052), (.112, .001, .076),
                            (.132, -.004, .07), (.138, -.008, .05)], .0028, rubber)]
    nodes['BP_CuffFolded'] = finish(join('BP_CuffFolded', p))

    # Cuff closed around the upper arm (axis = local z): fabric sleeve, overlapping flap, tube socket.
    p = [sleeve('cuff_sleeve', .047, .0525, .128, fabric),
         sleeve('cuff_overlap', .0525, .0548, .112, fabric, 235),
         sleeve('cuff_strip', .0548, .0556, .036, velcro, 300),
         cyl('cuff_socket', (0, .058, -.03), .0042, .012, dark, 'y', 14, .001),
         plate('cuff_mark', [(-.008, -.05), (.008, -.05), (0, -.034)], .0555, .0004, red)]
    nodes['BP_CuffWrapped'] = finish(join('BP_CuffWrapped', p))

    # ---------------------------------------------------------------- fingertip pulse oximeter
    # Finger lies along z and enters from the front (-z); the hinge is at the back (+z).
    p = [box('ox_lower', (0, -.0125, 0), (.034, .017, .058), .0075, white, 4),
         box('ox_lower_pad', (0, -.0045, -.006), (.024, .004, .04), .0018, rubber, 2),
         cyl('ox_hinge', (0, -.001, .0265), .0042, .036, dark, 'x', 14, .001)]
    nodes['Oximeter_Base'] = finish(join('Oximeter_Base', p))
    p = [box('ox_upper', (0, .0125, 0), (.034, .019, .058), .008, teal, 4),
         box('ox_upper_pad', (0, .0035, -.006), (.024, .004, .04), .0018, rubber, 2),
         box('ox_bezel', (0, .0218, -.004), (.027, .002, .04), .0025, dark, 2),
         box('ox_glass', (0, .0228, -.004), (.0235, .0012, .036), .002, glass, 2),
         cyl('ox_button', (0, .0222, .021), .0036, .003, white, 'y', 14, .0008)]
    nodes['Oximeter_Top'] = finish(join('Oximeter_Top', p), (0, -.001, .0265))

    # ---------------------------------------------------------------- glucose meter
    p = [box('gl_body', (0, 0, 0), (.068, .028, .108), .011, white, 4),
         box('gl_band', (0, -.006, 0), (.0695, .011, .1095), .005, teal, 3),
         box('gl_bezel', (0, .0142, .006), (.051, .002, .066), .004, dark, 2),
         box('gl_glass', (0, .0152, .006), (.0455, .0012, .0605), .003, glass, 2),
         cyl('gl_ok', (0, .0142, -.04), .0062, .0035, teal, 'y', 20, .001),
         cyl('gl_up', (-.018, .0142, -.04), .0038, .003, grey, 'y', 14, .0008),
         cyl('gl_down', (.018, .0142, -.04), .0038, .003, grey, 'y', 14, .0008),
         box('gl_port', (0, .001, .054), (.012, .005, .004), .0008, dark, 1)]
    nodes['Glucometer'] = finish(join('Glucometer', p))
    p = [box('strip', (0, .001, .068), (.0072, .0011, .03), .0004, white, 1),
         box('strip_tip', (0, .0012, .0795), (.0072, .0012, .007), .0004, teal, 1),
         box('strip_contact', (0, .0017, .061), (.0048, .0003, .008), 0, gold, 1)]
    nodes['Glucometer_Strip'] = finish(join('Glucometer_Strip', p))

    # ---------------------------------------------------------------- emergency phone
    p = [box('ph_body', (0, 0, 0), (.068, .017, .138), .0075, rubber, 4),
         box('ph_frame', (0, .0015, 0), (.0655, .012, .1355), .006, case_trim, 3),
         box('ph_glass', (0, .0082, .012), (.056, .0012, .098), .004, glass, 2),
         box('ph_sos', (0, .0082, -.054), (.03, .0018, .013), .0045, red, 3),
         cyl('ph_speaker', (0, .0086, .064), .0012, .016, dark, 'x', 8),
         cyl('ph_antenna', (.024, .0, .074), .0045, .014, rubber, 'z', 12, .0012),
         box('ph_side_key', (-.0345, .001, .02), (.002, .005, .022), .0008, orange, 1)]
    nodes['Phone'] = finish(join('Phone', p))

    # ---------------------------------------------------------------- training auto-injector (pen along z)
    p = [cyl('ai_body', (0, 0, 0), .0125, .112, white, 'z', 20, .002),
         cyl('ai_grip', (0, 0, .012), .0133, .05, grey, 'z', 20, .001),
         cyl('ai_window', (0, .0005, -.03), .0128, .022, clear, 'z', 20),
         cyl('ai_tip', (0, 0, -.066), .0118, .022, orange, 'z', 20, .003),
         cyl('ai_cap', (0, 0, .067), .0132, .024, blue, 'z', 20, .003),
         box('ai_label', (0, .0126, .012), (.011, .0006, .04), .0003, teal, 1)]
    nodes['AutoInjector'] = finish(join('AutoInjector', p))

    # ---------------------------------------------------------------- rolled crepe bandage (roll axis = x)
    p = [cyl('bd_roll', (0, 0, 0), .0275, .078, gauze, 'x', 28, .003),
         cyl('bd_core', (0, 0, 0), .007, .0785, gauze_line, 'x', 14)]
    for i in range(1, 6):
        p.append(cyl(f'bd_layer_{i}', (0, 0, 0), .007 + i * .0036, .0792, gauze_line if i % 2 else gauze, 'x', 24))
    p.append(box('bd_tail', (0, -.0266, -.02), (.078, .0014, .042), .0005, gauze, 1))
    p.append(box('bd_clip', (.0, -.0258, -.034), (.022, .0016, .006), .0006, chrome, 1))
    nodes['Bandage'] = finish(join('Bandage', p))

    # ---------------------------------------------------------------- stethoscope chest piece
    p = [cyl('st_rim', (0, -.001, 0), .0235, .0075, chrome, 'y', 32, .0022),
         cyl('st_membrane', (0, -.0052, 0), .0205, .0012, white, 'y', 32),
         cyl('st_ring', (0, -.0046, 0), .0228, .0016, rubber, 'y', 32, .0006),
         cyl('st_neck', (0, .0055, 0), .009, .007, chrome, 'y', 20, .001),
         cyl('st_bell', (0, .0115, 0), .0125, .007, chrome, 'y', 24, .002, .0105),
         cyl('st_bell_ring', (0, .0152, 0), .0112, .0014, rubber, 'y', 24, .0005),
         tube('st_stem', [(0, .007, .006), (0, .0105, .011), (0, .016, .0155), (0, .02, .018)], .0038, chrome, 6, 3)]
    nodes['Stetho_Chestpiece'] = finish(join('Stetho_Chestpiece', p))

    # ---------------------------------------------------------------- open first-aid case
    # Same footprint as the previous tray (0.92 x 0.46, centred at x = 0.12) with the lid standing at the back.
    # The tray rests on the same plane as before (y = -0.032) and its foam top is at y = 0.008, where the
    # instruments sit. The rim rises 3 cm above the foam and the lid stands open behind it.
    kx, foam_top, rim = .12, .008, .04
    lid_y = rim + .225
    p = [box('case_bottom', (kx, -.022, 0), (.94, .02, .48), .008, case_red, 3),
         box('case_wall_f', (kx, .004, -.231), (.94, .072, .018), .008, case_red, 3),
         box('case_wall_b', (kx, .004, .231), (.94, .072, .018), .008, case_red, 3),
         box('case_wall_l', (kx - .461, .004, 0), (.018, .072, .48), .008, case_red, 3),
         box('case_wall_r', (kx + .461, .004, 0), (.018, .072, .48), .008, case_red, 3),
         box('case_rim_f', (kx, rim - .002, -.231), (.944, .006, .022), .002, case_trim, 2),
         box('case_rim_b', (kx, rim - .002, .231), (.944, .006, .022), .002, case_trim, 2),
         box('case_rim_l', (kx - .461, rim - .002, 0), (.022, .006, .484), .002, case_trim, 2),
         box('case_rim_r', (kx + .461, rim - .002, 0), (.022, .006, .484), .002, case_trim, 2),
         box('case_foam', (kx, foam_top - .006, 0), (.906, .012, .446), .002, foam, 1),
         box('case_lid', (kx, lid_y, .268), (.94, .45, .05), .022, case_red, 5),
         box('case_lid_rim', (kx, lid_y, .2425), (.944, .454, .01), .004, case_trim, 2),
         box('case_lid_liner', (kx, lid_y, .2395), (.89, .4, .006), .003, foam, 1),
         box('case_cross_v', (kx, lid_y + .02, .2355), (.05, .2, .004), .0015, white, 1),
         box('case_cross_h', (kx, lid_y + .02, .2349), (.2, .05, .004), .0015, white, 1),
         box('case_pocket', (kx - .3, lid_y - .07, .2345), (.22, .16, .006), .004, case_trim, 2),
         box('case_pocket_b', (kx + .3, lid_y - .07, .2345), (.22, .16, .006), .004, case_trim, 2),
         cyl('case_hinge_l', (kx - .3, rim + .004, .246), .008, .12, case_trim, 'x', 14, .002),
         cyl('case_hinge_r', (kx + .3, rim + .004, .246), .008, .12, case_trim, 'x', 14, .002),
         box('case_latch_l', (kx - .27, .008, -.243), (.07, .036, .012), .004, chrome, 2),
         box('case_latch_r', (kx + .27, .008, -.243), (.07, .036, .012), .004, chrome, 2),
         tube('case_handle', [(kx - .09, .0, -.24), (kx - .09, .0, -.275), (kx - .05, .0, -.292),
                              (kx + .05, .0, -.292), (kx + .09, .0, -.275), (kx + .09, .0, -.24)], .009, case_trim, 8, 4)]
    # Darker wells under each instrument slot; positions match MedicalProcedureRig.ConfigureStorage.
    for x, z, w, d in ((-.19, .11, .24, .15), (.108, .10, .245, .165), (.29, .10, .055, .08), (.40, .11, .09, .18),
                       (.50, .08, .09, .16), (-.24, -.10, .1, .075), (-.10, -.10, .045, .185), (.05, -.10, .075, .075)):
        p.append(box('case_well', (x, foam_top + .0006, z), (w, .0012, d), .0005, rubber, 1))
    nodes['Case'] = finish(join('Case', p))
    return nodes


def export(nodes):
    OUT.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=str(OUT), export_format='GLB', export_yup=True,
                              export_apply=True, export_materials='EXPORT', use_selection=False)
    total = 0
    for name, o in nodes.items():
        o.data.calc_loop_triangles()
        count = len(o.data.loop_triangles)
        total += count
        print(f'  {name:18s} {count:6d} tris')
    print('EXPORTED', OUT, OUT.stat().st_size, 'bytes,', total, 'tris')


def render(path, nodes):
    """Preview only: the instruments laid out as in the case, the oximeter open and the cuff closed."""
    layout = {'BP_Monitor': (.07, .031, .10), 'BP_CuffFolded': (.07, .031, .10), 'Oximeter_Base': (.29, .029, .10),
              'Glucometer': (.40, .022, .10), 'Glucometer_Strip': (.40, .022, .10), 'Phone': (.50, .0165, .08),
              'AutoInjector': (-.10, .0215, -.10), 'Bandage': (-.24, .0355, -.10), 'Stetho_Chestpiece': (.05, .014, -.10),
              'BP_CuffWrapped': (.30, .063, -.10)}
    for name, at in layout.items():
        nodes[name].location = U(*at)
    top = nodes['Oximeter_Top']
    top.location = U(.29, .029 - .001, .10 + .0265)
    top.rotation_euler = (math.radians(-18), 0, 0)
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = 'Standard'
    scene.render.resolution_x, scene.render.resolution_y = 1500, 950
    world = bpy.data.worlds.new('World')
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes['Background'].inputs['Color'].default_value = (.55, .58, .62, 1)
    world.node_tree.nodes['Background'].inputs['Strength'].default_value = .5
    bpy.ops.mesh.primitive_plane_add(size=5, location=U(0, -.034, 0))
    bpy.context.active_object.data.materials.append(mat('Table', '#8E9499', .6))
    for at, energy, size in (((-.5, .9, -.7), 60, .8), ((.9, .6, .2), 22, 1.0)):
        bpy.ops.object.light_add(type='AREA', location=U(*at))
        light = bpy.context.active_object
        light.data.energy = energy
        light.data.size = size
        light.rotation_euler = (U(.12, 0, 0) - light.location).to_track_quat('-Z', 'Y').to_euler()
    bpy.ops.object.camera_add(location=U(.12, .78, -.95))
    cam = bpy.context.active_object
    cam.data.lens = 38
    cam.rotation_euler = (U(.12, .1, .05) - cam.location).to_track_quat('-Z', 'Y').to_euler()
    scene.camera = cam
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)
    print('RENDERED', path)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--render')
    args = parser.parse_args(sys.argv[1:])
    built = build()
    export(built)
    if args.render:
        render(args.render, built)
