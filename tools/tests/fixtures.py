"""Small made-up scenes: a valley as a .glb, and a scanned room as a splat .ply."""
import numpy as np


def valley(path):
    """Hills with a texture, a glass pane, a cut-out fence and a glowing box standing 10 m in front of (0, 0, 0)."""
    import trimesh
    from PIL import Image
    from trimesh.visual import TextureVisuals
    from trimesh.visual.material import PBRMaterial
    n, half = 81, 100.0
    x, z = np.meshgrid(np.linspace(-half, half, n), np.linspace(-half, half, n))
    y = 12 * np.clip((np.hypot(x, z) - 40) / 60, 0, 1) ** 2 * (1.2 + np.sin(x / 9) * np.cos(z / 7))
    points = np.stack([x, y, z], -1).reshape(-1, 3)
    i = (np.arange(n - 1)[:, None] * n + np.arange(n - 1)).ravel()
    faces = np.concatenate([np.stack([i, i + n, i + 1], 1), np.stack([i + 1, i + n, i + n + 1], 1)])
    uv = np.stack([x / 20, z / 20], -1).reshape(-1, 2)
    k = np.indices((64, 64)).sum(0) // 32 % 2
    grass = np.where(k[..., None], [70, 130, 60], [95, 155, 75]).astype(np.uint8)
    scene = trimesh.Scene()
    ground = trimesh.Trimesh(points, faces, process=False,
                             visual=TextureVisuals(uv, material=PBRMaterial(name="grass", baseColorTexture=Image.fromarray(grass), roughnessFactor=0.9)))
    scene.add_geometry(ground, node_name="ground")

    def quad(name, x0, material):
        v = [[x0 - 1, 0, -10], [x0 + 1, 0, -10], [x0 + 1, 2, -10], [x0 - 1, 2, -10]]
        scene.add_geometry(trimesh.Trimesh(v, [[0, 1, 2], [0, 2, 3]], process=False,
                                           visual=TextureVisuals([[0, 0], [1, 0], [1, 1], [0, 1]], material=material)), node_name=name)

    quad("glass", -3, PBRMaterial(name="glass", baseColorFactor=[80, 160, 255, 90], alphaMode="BLEND"))
    holes = np.full((64, 64, 4), [200, 170, 60, 255], np.uint8)
    holes[8:56, 8:56, 3] = 0
    holes[28:36, :, 3] = 255
    quad("fence", 0, PBRMaterial(name="fence", baseColorTexture=Image.fromarray(holes), alphaMode="MASK", doubleSided=True))
    box = trimesh.creation.box([1, 1, 1])
    box.visual = TextureVisuals(material=PBRMaterial(name="lamp", baseColorFactor=[0, 0, 0, 255], emissiveFactor=[1, 0.3, 0]))
    scene.add_geometry(box, node_name="lamp", transform=trimesh.transformations.translation_matrix([3, 0.5, -10]))
    scene.export(path)


def room(path, step=0.05):
    """A 6 x 4 m room, 3 m high, of flat splats, red on +X. Raw splat files are Y down: (x, y, z) is stored as (-x, -y, z)."""
    parts = []
    for axis, value, color in ((1, 0, .5), (1, 3, .8), (0, -3, .3), (0, 3, None), (2, -2, .6), (2, 2, .4)):
        low, high = np.array([-3, 0, -2.0]), np.array([3, 3, 2.0])
        a, b = [i for i in range(3) if i != axis]
        u, v = (m.ravel() for m in np.meshgrid(np.arange(low[a], high[a], step), np.arange(low[b], high[b], step)))
        p = np.zeros((len(u), 3))
        p[:, a], p[:, b], p[:, axis] = u, v, value
        s = np.full((len(u), 3), step * 0.6)
        s[:, axis] = 0.001
        rgb = np.tile([1, 0, 0] if color is None else [color] * 3, (len(u), 1))
        parts.append((p, s, rgb))
    p, s, rgb = (np.concatenate(c) for c in zip(*parts))
    names = ["x", "y", "z", "f_dc_0", "f_dc_1", "f_dc_2", "opacity", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3"]
    out = np.zeros(len(p), [(n, "<f4") for n in names])
    out["x"], out["y"], out["z"] = -p[:, 0], -p[:, 1], p[:, 2]
    for i in range(3):
        out[f"f_dc_{i}"] = (rgb[:, i] - 0.5) / 0.28209479177387814
        out[f"scale_{i}"] = np.log(s[:, i])
    out["opacity"], out["rot_0"] = 6, 1
    header = f"ply\nformat binary_little_endian 1.0\nelement vertex {len(out)}\n" + "".join(f"property float {n}\n" for n in names) + "end_header\n"
    with open(path, "wb") as f:
        f.write(header.encode())
        out.tofile(f)


def sky(folder):
    """Gives an imported map a sky of plain colours (red ahead, +Z; then green, blue, white clockwise; yellow above 60 degrees) and teal fog."""
    import json
    import os
    import struct
    width, height, lowest = 64, 50, -10
    turn, up = np.meshgrid((np.arange(width) + .5) / width * 360, lowest + (np.arange(height) + .5) / height * (90 - lowest))
    colors = np.array([[1, 0, 0], [0, 1, 0], [0, 0, 1], [1, 1, 1]])[((turn + 45) // 90 % 4).astype(int)]
    colors[up > 60] = 1, 1, 0
    # RGB9e5: 9 bits each, times 2^(exponent - 24); with exponent 16, 128 is 0.5.
    pixels = (colors * 128).astype("<u4") @ np.array([1, 1 << 9, 1 << 18], "<u4") | np.uint32(16 << 27)
    with open(os.path.join(folder, "test.sky"), "wb") as f:
        f.write(struct.pack("<4siif", b"CWSK", width, height, lowest) + pixels.astype("<u4").tobytes())
    path = os.path.join(folder, "world.json")
    with open(path) as f:
        world = json.load(f)
    world.update(sky={"file": "test.sky", "turn": 0, "strength": 1}, fog={"color": [0, .5, .5], "density": .002})
    with open(path, "w") as f:
        json.dump(world, f)


def asset(folder, height=1.0):
    """test-post: a post with its origin at a corner, and a bigger collision box. glTF space, so its -Z is Unity's +Z."""
    import json
    import os
    import trimesh
    from PIL import Image
    from trimesh.visual import TextureVisuals
    from trimesh.visual.material import PBRMaterial
    flat = Image.new("RGB", (8, 8), (128, 128, 255))
    scene = trimesh.Scene()
    post = trimesh.creation.box([0.4, height, 0.2])
    post.visual = TextureVisuals(np.random.default_rng(0).random((len(post.vertices), 2)),
                                 material=PBRMaterial(name="post", baseColorFactor=[220, 30, 30, 255], normalTexture=flat, metallicFactor=0, roughnessFactor=0.5))
    move = trimesh.transformations.translation_matrix
    scene.add_geometry(post, node_name="post", transform=move([0.5, height / 2, 0.25]))
    scene.add_geometry(trimesh.creation.box([0.6, height + 0.2, 0.4]), node_name="Collision post", transform=move([0.5, height / 2 + 0.1, 0.25]))
    # A screen on top with a film of 2 x 2 frames in it, showing the first (top left): red, green, blue, white.
    film = Image.new("RGB", (64, 64))
    for i, color in enumerate([(255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255)]):
        film.paste(color, (i % 2 * 32, i // 2 * 32, i % 2 * 32 + 32, i // 2 * 32 + 32))
    screen = trimesh.Trimesh([[0, height + 1, 0], [1, height + 1, 0], [1, height + 2, 0], [0, height + 2, 0]], [[0, 1, 2], [0, 2, 3]], process=False,
                             visual=TextureVisuals([[.05, .55], [.45, .55], [.45, .95], [.05, .95]],
                                                   material=PBRMaterial(name="film", baseColorFactor=[0, 0, 0, 255], emissiveTexture=film, emissiveFactor=[1, 1, 1], doubleSided=True)))
    scene.add_geometry(screen, node_name="screen")
    # Two pieces of something wide, high up: one material, but they must stay two surfaces. Drawn as leaves are.
    wide = PBRMaterial(name="wide", baseColorFactor=[30, 30, 220, 255], metallicFactor=0, roughnessFactor=1, alphaMode="MASK", alphaCutoff=.5)
    for i in range(2):
        piece = trimesh.creation.box([1, 1, 1])
        piece.visual = TextureVisuals(np.zeros((len(piece.vertices), 2)), material=wide)
        scene.add_geometry(piece, node_name=f"tile 100 {i} 0", transform=move([i * 100, 60 * height, 0]))
    os.makedirs(os.path.join(folder, "source"), exist_ok=True)
    def film_numbers(tree):
        for m in tree["materials"]:
            if m["name"] == "film":
                m["extras"] = {"flipbook": {"columns": 2, "rows": 2, "count": 4, "fps": 2}}
    scene.export(os.path.join(folder, "source", "test-post.glb"), tree_postprocessor=film_numbers)
    with open(os.path.join(folder, "asset.json"), "w") as f:
        json.dump({"id": "test-post", "solid": True}, f)


LAYOUT = {"format": 1,
          "place": [{"asset": "test-post", "position": [1, 0, 0], "rotation": [0, 90, 0]},
                    {"asset": "test-post", "position": [-2, 0, 1], "scale": 0.5}],
          "hide": [{"center": [-1.5, 0.1, -1], "size": [1, 0.24, 0.6], "yaw": 30, "ground": True}]}


if __name__ == "__main__":  # python fixtures.py DIR, or: python fixtures.py --sky MAP
    import os
    import sys
    if sys.argv[1] == "--sky":
        sky(sys.argv[2])
        sys.exit()
    os.makedirs(sys.argv[1], exist_ok=True)
    valley(os.path.join(sys.argv[1], "valley.glb"))
    room(os.path.join(sys.argv[1], "room.ply"))
    asset(os.path.join(sys.argv[1], "assets", "test-post"))
    asset(os.path.join(sys.argv[1], "variant"), height=1.6)
    import json
    with open(os.path.join(sys.argv[1], "layout.json"), "w") as f:
        json.dump(LAYOUT, f)
