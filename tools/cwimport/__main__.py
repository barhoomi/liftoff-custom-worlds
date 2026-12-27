"""cw: import 3D scenes as Liftoff maps, look at them, and install them into the game."""
import argparse
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile

import numpy as np

from . import FORMAT, coords, meshfile, models, sources, splats, voxels

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GAMES = ["~/.steam/debian-installation/steamapps/common/Liftoff", "~/.steam/steam/steamapps/common/Liftoff",
         "~/.local/share/Steam/steamapps/common/Liftoff", "C:/Program Files (x86)/Steam/steamapps/common/Liftoff"]

LAYOUT = "layout.json"
LIBRARY = os.path.join(os.path.dirname(ROOT), "liftoff-custom-maps", "assets")
LMK = os.path.join(os.path.dirname(ROOT), "liftoff-modkit", "bin", "lmk")
MOD_PACK = "custom-worlds"  # The pack id of this mod; map packs require it.


def slug(text):
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")[:48]


def rounded(values):
    return [round(float(v), 4) for v in values]


def is_splat_source(path):
    if re.match(r"https?://", path) or os.path.isdir(path):
        return True
    suffix = os.path.splitext(path)[1].lower()
    return suffix == ".sog" or (suffix == ".ply" and splats.is_splat_ply(path))


def import_splats(args, folder):
    reader, notes, settings = None, {}, {}
    if re.match(r"https?://", args.source) or os.path.isdir(args.source):
        reader, notes = sources.open_scene(args.source)
        scan = splats.read_sog(reader.read)
    elif args.source.lower().endswith(".sog"):
        scan = splats.read_sog_zip(args.source)
    else:
        scan = splats.read_ply(args.source)
    print(f"  {len(scan):,} splats")
    grid = None
    if reader:
        try:
            settings = json.loads(reader.read("settings.json"))
        except (FileNotFoundError, ValueError):
            pass
        if args.voxel is None:
            try:
                grid = voxels.read_supersplat(reader.read("scene.voxel.json"), reader.read("scene.voxel.bin"))
                print(f"  using the scene's own {grid.size * 100:g} cm collision grid")
            except FileNotFoundError:
                pass
    scale = args.scale
    if grid is None:
        size = (args.voxel or 0.05) / scale
        grid, dropped = voxels.drop_specks(voxels.from_splats(scan, size), 30)
        print(f"  made a {size * scale * 100:g} cm collision grid from the splats, without {dropped} floating specks")
    if scale != 1:
        scan.positions, scan.scales = scan.positions * scale, scan.scales * scale
        grid = voxels.Grid(grid.solid, grid.origin * scale, grid.size * scale)
    splats.write(os.path.join(folder, "splats.bin"), scan)
    vertices, triangles = voxels.to_mesh(grid)
    vertices, triangles = coords.points_to_unity(vertices), triangles[:, ::-1]
    bounds = vertices.min(0), vertices.max(0)
    camera = settings.get("camera") or {}
    start = None
    if camera.get("position"):
        eye = np.array(camera["position"], float) * [1, 1, -1] * scale
        look = np.array(camera.get("target", [0, 0, 0]), float) * [1, 1, -1] * scale - eye
        start = eye, math.degrees(math.atan2(look[0], look[2]))
    visual = {"type": "splats", "file": "splats.bin", "count": len(scan)}
    return visual, vertices, triangles, bounds, start, notes


def import_model(args, folder):
    primitives, materials = models.load(args.source, os.path.join(folder, "textures"), args.scale, args.z_up)
    count = sum(len(p["indices"]) for p in primitives)
    print(f"  {len(primitives)} objects, {count:,} triangles, {len(materials)} materials")
    meshfile.write(os.path.join(folder, "visual.mesh"), primitives, materials)
    source, voxel = primitives, None
    if args.collision:
        with tempfile.TemporaryDirectory() as unused:
            source, _ = models.load(args.collision, unused + "/textures", args.scale, args.z_up)
    offsets = np.cumsum([0] + [len(p["positions"]) for p in source[:-1]])
    vertices = np.concatenate([p["positions"] for p in source])
    triangles = np.concatenate([p["indices"] + o for p, o in zip(source, offsets)]).astype(np.uint32)
    corners = vertices[triangles]
    area = np.linalg.norm(np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0]), axis=1)
    return ({"type": "mesh", "file": "visual.mesh", "count": count}, vertices, triangles[area > 1e-10],
            (vertices.min(0), vertices.max(0)), None, {})


def hits(vertices, triangles, origin, direction):
    """Distances along a ray to every triangle it meets, and those triangles' normals."""
    a, b, c = (vertices[triangles[:, i]].astype(np.float64) for i in range(3))
    e1, e2 = b - a, c - a
    p = np.cross(direction, e2)
    det = (e1 * p).sum(1)
    ok = np.abs(det) > 1e-12
    inverse = np.where(ok, 1 / np.where(ok, det, 1), 0)
    s = origin - a
    u = (s * p).sum(1) * inverse
    q = np.cross(s, e1)
    v, t = (q @ direction) * inverse, (e2 * q).sum(1) * inverse
    met = ok & (u >= -1e-9) & (v >= -1e-9) & (u + v <= 1 + 1e-9) & (t > 1e-6)
    normals = np.cross(e1, e2)[met]
    return t[met], normals / np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-12)


def find_spawn(vertices, triangles, bounds, wanted, closed):
    """A point standing on the ground at, or as near as possible to, the wanted place. Looks under the roof of a closed map."""
    low, high = bounds
    middle = (low + high) / 2
    eye, yaw = wanted if wanted else (np.array([middle[0], middle[1] if closed else high[1] + 1, middle[2]]), 0.0)
    tries = [(0, 0)] + [(r * math.cos(a), r * math.sin(a)) for r in np.linspace(0.05, 0.45, 8) * np.ptp([low, high], axis=0)[[0, 2]].max()
                        for a in np.linspace(0, 2 * math.pi, 12, endpoint=False)]
    for dx, dz in tries:
        origin = np.array([eye[0] + dx, eye[1], eye[2] + dz], float)
        t, n = hits(vertices, triangles, origin, np.array([0, -1.0, 0]))
        if not len(t):
            continue
        near = np.argmin(t)
        ground = origin[1] - t[near]
        up, _ = hits(vertices, triangles, np.array([origin[0], ground + 0.02, origin[2]]), np.array([0, 1.0, 0]))
        if abs(n[near][1]) > 0.7 and (not len(up) or up.min() > 0.5):
            return [origin[0], ground, origin[2]], yaw
    raise ValueError("no flat ground found to start from; give one with --spawn x,y,z[,yaw]")


def command_import(args):
    print(f"Reading {args.source}")
    out_root = os.path.abspath(args.out)
    os.makedirs(out_root, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out_root, prefix=".importing-") as folder:
        read = import_splats if is_splat_source(args.source) else import_model
        visual, vertices, triangles, bounds, start, notes = read(args, folder)
        name = args.name or notes.get("title") or os.path.splitext(os.path.basename(args.source.rstrip("/")))[0]
        identity = slug(args.id or name)
        if not identity:
            raise ValueError("give the map an --id made of letters and digits")
        if args.spawn:
            numbers = [float(v) for v in args.spawn.split(",")]
            if len(numbers) not in (3, 4):
                raise ValueError("--spawn takes x,y,z or x,y,z,yaw")
            position, yaw = numbers[:3], numbers[3] if len(numbers) == 4 else 0.0
        else:
            position, yaw = find_spawn(vertices, triangles, bounds, start, args.closed)
        pieces = [{"name": f"collision{i}", "positions": v, "indices": t}
                  for i, (v, t) in enumerate(meshfile.split(vertices, triangles))]
        meshfile.write(os.path.join(folder, "collision.mesh"), pieces)
        print(f"  {len(triangles):,} collision triangles in {len(pieces)} pieces")
        world = {"format": FORMAT, "id": identity, "name": name, "author": args.author or notes.get("author", ""),
                 "license": args.license or notes.get("license", ""), "source": args.source if "://" in args.source else os.path.basename(args.source),
                 "spawn": {"position": rounded(position), "yaw": round(float(yaw), 2)},
                 "bounds": {"min": rounded(bounds[0]), "max": rounded(bounds[1])}, "closed": args.closed,
                 "visuals": [visual], "collision": "collision.mesh",
                 "light": {"ambient": rounded(args.ambient), "sun": args.sun, "sunPitch": 50, "sunYaw": 30,
                           "background": rounded(args.background)}}
        with open(os.path.join(folder, "world.json"), "w") as f:
            json.dump(world, f, indent=2)
        target = os.path.join(out_root, identity)
        if os.path.exists(target):
            if not os.path.isfile(os.path.join(target, "world.json")):
                raise ValueError(f"{target} exists and isn't a map; not replacing it")
            if os.path.isfile(os.path.join(target, LAYOUT)):
                shutil.copy2(os.path.join(target, LAYOUT), folder)  # Made by hand; importing the scene again must not lose it.
                print(f"  kept the map's {LAYOUT}")
            shutil.rmtree(target)
        os.chmod(folder, 0o755)
        shutil.copytree(folder, target)
    print(f"Made {target}")
    describe(target)
    return 0


def describe(folder):
    with open(os.path.join(folder, "world.json")) as f:
        world = json.load(f)
    size = np.array(world["bounds"]["max"]) - world["bounds"]["min"]
    total = sum(os.path.getsize(os.path.join(d, f)) for d, _, files in os.walk(folder) for f in files)
    print(f"  {world['name']} ({world['id']}): {size[0]:.1f} x {size[2]:.1f} m, {size[1]:.1f} m high, {total / 1e6:.0f} MB")
    print(f"  start {world['spawn']['position']} facing {world['spawn']['yaw']} degrees; licence: {world['license'] or 'not stated'}")
    return world


def game_folder(given):
    for path in [given or os.environ.get("LIFTOFF_DIR")] if given or os.environ.get("LIFTOFF_DIR") else GAMES:
        path = os.path.expanduser(path)
        if os.path.isdir(os.path.join(path, "BepInEx")):
            return path
    raise ValueError("no Liftoff folder with BepInEx was found; pass --game")


def command_install(args):
    source = os.path.abspath(args.map)
    world = describe(source)
    target = os.path.join(game_folder(args.game), "BepInEx", "data", "CustomWorlds", "maps", world["id"])
    print(f"  {'replaces' if os.path.exists(target) else 'copies to'} {target}")
    if not args.yes:
        print("Nothing copied. Run again with --yes to install it.")
        return 1
    if os.path.islink(target):
        os.unlink(target)
    staging = target + ".new"
    shutil.rmtree(staging, ignore_errors=True)
    shutil.copytree(source, staging)
    shutil.rmtree(target, ignore_errors=True)
    os.rename(staging, target)
    print("Installed. Restart Liftoff to see it.")
    return 0


def command_link(args):
    """Links instead of copies, so that saving a layout or an asset is all it takes for the game to see it."""
    source, assets = os.path.abspath(args.map), os.path.abspath(args.assets)
    world = describe(source)
    if not os.path.isdir(assets):
        raise ValueError(f"there is no assets folder {assets}; pass --assets")
    data = os.path.join(game_folder(args.game), "BepInEx", "data", "CustomWorlds")
    links = {os.path.join(data, "maps", world["id"]): source, os.path.join(data, "assets"): assets}
    for link, to in links.items():
        if os.path.lexists(link) and not os.path.islink(link):
            if not os.path.isfile(os.path.join(link, "world.json")):
                raise ValueError(f"{link} is there and isn't an installed map; not replacing it")
            print(f"  replaces the installed copy {link}")
        print(f"  links {link} to {to}")
    if not args.yes:
        print("Nothing changed. Run again with --yes to do it.")
        return 1
    for link, to in links.items():
        os.makedirs(os.path.dirname(link), exist_ok=True)
        if os.path.islink(link):
            os.unlink(link)
        elif os.path.exists(link):
            shutil.rmtree(link)
        os.symlink(to, link, target_is_directory=True)
    print("Linked. Restart Liftoff if this map is new to it.")
    return 0


def mod_version():
    with open(os.path.join(ROOT, "mod", "CustomWorlds.csproj")) as f:
        found = re.search(r"<Version>([^<]+)</Version>", f.read())
    return found.group(1).strip() if found else None


def placed_assets(folder):
    """Ids of the assets a map's layout places, in the order they first appear."""
    path = os.path.join(folder, LAYOUT)
    if not os.path.isfile(path):
        return []
    with open(path) as f:
        layout = json.load(f)
    return list(dict.fromkeys(item["asset"] for item in layout.get("place", [])))


def command_pack(args):
    """Makes one file the loader can install on another computer: the map and every asset its layout places.

    In a pack the files sit where the mod reads them: data/CustomWorlds/maps/<id>/ and data/CustomWorlds/assets/<asset>/.
    Assets are copied as they are now, so a pack is a snapshot; the library can go on changing."""
    source, assets = os.path.abspath(args.map), os.path.abspath(args.assets)
    world = describe(source)
    if not re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)", args.version):
        raise ValueError("--version must look like 1.2.3")
    if not os.path.isfile(LMK):
        raise ValueError(f"{LMK} is missing; packs are made by liftoff-modkit")
    ids = placed_assets(source)
    missing = [i for i in ids if not os.path.isfile(os.path.join(assets, i, "source", i + ".glb"))]
    if missing:
        raise ValueError(f"the layout places assets that aren't in {assets}: {', '.join(missing)}; pass --assets")

    with tempfile.TemporaryDirectory(prefix="cw-pack-") as stage:
        data = os.path.join(stage, "data", "CustomWorlds")
        shutil.copytree(source, os.path.join(data, "maps", world["id"]))
        for i in ids:
            target = os.path.join(data, "assets", i)
            os.makedirs(os.path.join(target, "source"))
            shutil.copy2(os.path.join(assets, i, "source", i + ".glb"), os.path.join(target, "source", i + ".glb"))
            if os.path.isfile(os.path.join(assets, i, "asset.json")):
                shutil.copy2(os.path.join(assets, i, "asset.json"), target)
        manifest = {"format": 1, "id": args.id or world["id"], "name": world["name"], "version": args.version, "type": "map",
                    "license": world.get("license") or "", "assets": ids}
        if world.get("author"):
            manifest["authors"] = [world["author"]]
        needs = mod_version()
        manifest["requires"] = [{"id": MOD_PACK, "min": needs}] if needs else [{"id": MOD_PACK}]
        with open(os.path.join(stage, "pack.json"), "w") as f:
            json.dump(manifest, f, indent=2)
        env = {k: v for k, v in os.environ.items() if k != "PYTHONPATH"}  # lmk is stdlib only; ours would shadow it.
        done = subprocess.run([LMK, "pack", stage, "--out", os.path.abspath(args.out)], env=env, capture_output=True, text=True)
    if done.returncode != 0:
        raise ValueError(f"lmk pack failed:\n{done.stderr.strip() or done.stdout.strip()}")
    print(done.stdout.strip())
    print(f"  holds the map and {len(ids)} asset(s); needs the {MOD_PACK} mod{' ' + needs if needs else ''} or newer")
    if (world.get("license") or "").lower() == "private":
        print("  This map's licence is Private: the pack holds the scan. Don't publish or share it without the owner's yes.")
    return 0


def numbers(count):
    def parse(text):
        values = [float(v) for v in text.split(",")]
        if len(values) != count:
            raise argparse.ArgumentTypeError(f"expected {count} numbers separated by commas")
        return values
    return parse


def main():
    parser = argparse.ArgumentParser(prog="cw", description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("import", help="make a map from a scene link, splat file or 3D model")
    p.add_argument("source", help="simulator or superspl.at link, scene folder, .sog, .ply, .glb, .gltf, .obj, .stl, .fbx, .blend")
    p.add_argument("--name", help="name shown in Liftoff")
    p.add_argument("--id", help="permanent id; tracks refer to it, so keep it the same when importing again")
    p.add_argument("--out", default=os.path.join(ROOT, "maps"))
    p.add_argument("--author")
    p.add_argument("--license")
    p.add_argument("--scale", type=float, default=1.0, help="multiply all sizes (0.01 for models in centimetres)")
    p.add_argument("--z-up", action="store_true", help="the model's up axis is Z")
    p.add_argument("--collision", help="a simpler model to collide with instead of the visible one")
    p.add_argument("--voxel", type=float, help="make the collision grid from the splats at this size in metres")
    p.add_argument("--spawn", help="start point in the map, x,y,z[,yaw]")
    p.add_argument("--closed", action="store_true", help="an indoor map: adds solid walls just outside its bounds")
    p.add_argument("--ambient", type=numbers(3), default=[0.5, 0.5, 0.5], help="light on gates and the drone, r,g,b")
    p.add_argument("--sun", type=float, default=0.8, help="sunlight strength")
    p.add_argument("--background", type=numbers(3), default=None, help="colour outside the map, r,g,b")
    p.set_defaults(run=command_import)
    p = commands.add_parser("info", help="describe a map")
    p.add_argument("map")
    p.set_defaults(run=lambda a: describe(a.map) and 0)
    p = commands.add_parser("install", help="copy a map into the game (asks for --yes)")
    p.add_argument("map")
    p.add_argument("--game")
    p.add_argument("--yes", action="store_true")
    p.set_defaults(run=command_install)
    p = commands.add_parser("link", help="let the game use a map and the asset library where they are, for live editing (asks for --yes)")
    p.add_argument("map")
    p.add_argument("--assets", default=LIBRARY, help="folder with one folder per asset; default: the workspace's asset library")
    p.add_argument("--game")
    p.add_argument("--yes", action="store_true")
    p.set_defaults(run=command_link)
    p = commands.add_parser("pack", help="make one file with a map and its assets that the loader can install on another computer")
    p.add_argument("map")
    p.add_argument("--version", required=True, help="like 1.2.3; a published version never changes, so raise it for every change")
    p.add_argument("--id", help="pack id; default: the map's id")
    p.add_argument("--assets", default=LIBRARY, help="folder with one folder per asset; default: the workspace's asset library")
    p.add_argument("--out", default=os.path.join(ROOT, "dist"), help="where the pack goes; default: dist/ (never committed)")
    p.set_defaults(run=command_pack)
    args = parser.parse_args()
    if getattr(args, "background", 0) is None:
        args.background = [0.03, 0.03, 0.035] if args.closed else [0.55, 0.7, 0.85]
    try:
        return args.run(args)
    except (ValueError, OSError) as e:
        print(f"cw: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
