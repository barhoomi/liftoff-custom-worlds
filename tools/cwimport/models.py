"""Reads ordinary 3D models (.glb, .gltf, .obj, .stl, mesh .ply; .fbx, .blend and .dae through Blender)."""
import os
import shutil
import subprocess
import tempfile

import numpy as np

from . import coords

DIRECT = {".glb", ".gltf", ".obj", ".stl", ".ply", ".off"}
BLENDER = {".fbx", ".blend", ".dae", ".usd", ".usdc", ".usdz", ".abc"}
OPENERS = {".fbx": "import_scene.fbx", ".dae": "wm.collada_import", ".abc": "wm.alembic_import",
           ".usd": "wm.usd_import", ".usdc": "wm.usd_import", ".usdz": "wm.usd_import"}


def through_blender(path, folder):
    blender = shutil.which("blender")
    if not blender:
        raise ValueError(f"{os.path.splitext(path)[1]} files need Blender; install it or export the model as .glb")
    target = os.path.join(folder, "model.glb")
    suffix = os.path.splitext(path)[1].lower()
    # The file paths come in as arguments, so nothing in a name can run as code. Scripts inside a .blend stay off.
    script = "import bpy,sys\nsource,target=sys.argv[-2:]\n"
    if suffix == ".blend":
        script += "bpy.ops.wm.open_mainfile(filepath=source,use_scripts=False)\n"
    else:
        script += f"bpy.ops.wm.read_factory_settings(use_empty=True)\nbpy.ops.{OPENERS[suffix]}(filepath=source)\n"
    script += "bpy.ops.export_scene.gltf(filepath=target,export_format='GLB',export_apply=True)\n"
    run = subprocess.run([blender, "--background", "--factory-startup", "--disable-autoexec", "--python-exit-code", "1",
                          "--python-expr", script, "--", os.path.abspath(path), target], capture_output=True, text=True)
    if run.returncode or not os.path.exists(target):
        raise ValueError("Blender could not convert the model:\n" + (run.stdout + run.stderr)[-1500:])
    return target


def load(path, texture_dir, scale=1.0, z_up=False):
    """(primitives, materials) in Unity space, textures written to texture_dir."""
    import trimesh
    suffix = os.path.splitext(path)[1].lower()
    with tempfile.TemporaryDirectory() as folder:
        if suffix in BLENDER:
            path = through_blender(path, folder)
        elif suffix not in DIRECT:
            raise ValueError(f"don't know how to read {suffix} files")
        scene = trimesh.load(path, force="scene", process=False)
    materials, seen, primitives = [], {}, []
    for node in scene.graph.nodes_geometry:
        transform, name = scene.graph[node]
        geometry = scene.geometry[name]
        if not isinstance(geometry, trimesh.Trimesh) or not len(geometry.faces):
            continue  # Loose points and lines have nothing to draw or hit.
        mesh = geometry.copy()
        mesh.apply_transform(transform)
        points, normals = np.asarray(mesh.vertices) * scale, np.asarray(mesh.vertex_normals)
        if z_up:
            points, normals = points[:, [0, 2, 1]] * [1, 1, -1], normals[:, [0, 2, 1]] * [1, 1, -1]
        visual = mesh.visual
        source = getattr(visual, "material", None)
        key = id(getattr(geometry.visual, "material", None)) if source is not None else None
        if key not in seen:
            seen[key] = len(materials)
            materials.append(_material(source, len(materials), texture_dir))
        uvs = getattr(visual, "uv", None)
        colors = None
        if visual.kind == "vertex":
            colors = np.asarray(visual.vertex_colors, np.uint8)
        elif "color" in getattr(visual, "vertex_attributes", {}):
            colors = np.asarray(visual.vertex_attributes["color"], np.uint8)
        primitives.append({"name": str(node), "material": seen[key], "positions": coords.points_to_unity(points),
                           "normals": coords.points_to_unity(normals),
                           "uvs": np.asarray(uvs, np.float32) if uvs is not None and len(uvs) == len(points) else None,
                           "colors": colors, "indices": np.asarray(mesh.faces)[:, ::-1]})  # Mirroring flips the winding.
    if not primitives:
        raise ValueError("the model has no surfaces in it")
    return primitives, materials


def _material(m, number, texture_dir):
    out = {"name": getattr(m, "name", None) or f"material{number}", "color": [1, 1, 1, 1], "texture": "", "emission": [0, 0, 0],
           "emissionTexture": "", "metallic": 0.0, "smoothness": 0.1, "mode": "opaque", "cutoff": 0.5, "doubleSided": False}
    if m is None:
        return out

    def texture(image, kind):
        if image is None:
            return ""
        os.makedirs(texture_dir, exist_ok=True)
        name = f"{number:03d}-{kind}.png"
        image.convert("RGBA").save(os.path.join(texture_dir, name))
        return f"{os.path.basename(texture_dir)}/{name}"

    if hasattr(m, "to_pbr") and not hasattr(m, "baseColorFactor"):
        m = m.to_pbr()
    if m.baseColorFactor is not None:
        out["color"] = [round(float(c) / 255, 4) for c in m.baseColorFactor]  # trimesh holds it as 8-bit.
    out["texture"] = texture(m.baseColorTexture, "color")
    out["emissionTexture"] = texture(m.emissiveTexture, "emission")
    if m.emissiveFactor is not None:
        out["emission"] = [float(c) for c in m.emissiveFactor]
    out["metallic"] = float(m.metallicFactor if m.metallicFactor is not None else 0)
    out["smoothness"] = 1 - float(m.roughnessFactor if m.roughnessFactor is not None else 0.9)
    out["mode"] = {"MASK": "cutout", "BLEND": "transparent"}.get(m.alphaMode, "opaque")
    out["cutoff"] = float(m.alphaCutoff if m.alphaCutoff is not None else 0.5)
    out["doubleSided"] = bool(m.doubleSided)
    return out
