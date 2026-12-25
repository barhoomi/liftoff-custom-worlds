import contextlib
import io
import json
import os
import re
import sys
import tempfile
import unittest

import numpy as np

import fixtures
from cwimport import __main__ as cli
from cwimport import meshfile, sources, splats, voxels

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))


def contents(path):
    with open(path, "rb") as f:
        return f.read()


def run(*args):
    out, err, old = io.StringIO(), io.StringIO(), sys.argv
    sys.argv = ["cw", *map(str, args)]
    try:
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = cli.main()
    finally:
        sys.argv = old
    return code, out.getvalue() + err.getvalue()


def volume(mesh):
    total = 0
    for p in mesh["primitives"]:
        a, b, c = (p["positions"][p["triangles"][:, i]].astype(float) for i in range(3))
        total += (a * np.cross(b, c)).sum() / 6
    return total


class Imports(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.dir = cls.temp.name
        fixtures.valley(cls.dir + "/valley.glb")
        fixtures.room(cls.dir + "/room.ply")
        cls.results = {
            "valley": run("import", cls.dir + "/valley.glb", "--out", cls.dir + "/maps", "--name", "Test Valley"),
            "room": run("import", cls.dir + "/room.ply", "--out", cls.dir + "/maps", "--closed", "--id", "room"),
        }

    @classmethod
    def tearDownClass(cls):
        cls.temp.cleanup()

    def world(self, identity, result):
        code, output = self.results[result]
        self.assertEqual(code, 0, output)
        return json.loads(contents(f"{self.dir}/maps/{identity}/world.json"))

    def test_model(self):
        world = self.world("test-valley", "valley")
        self.assertEqual(world["name"], "Test Valley")
        np.testing.assert_allclose(world["spawn"]["position"], [0, 0, 0], atol=0.01)
        mesh = meshfile.read(self.dir + "/maps/test-valley/visual.mesh")
        named = {p["name"]: p for p in mesh["primitives"]}
        # In front of the start in glTF (-Z) is in front in Unity (+Z).
        np.testing.assert_allclose(named["lamp"]["positions"].mean(0), [3, 0.5, 10], atol=1e-4)
        self.assertEqual({m["name"]: m["mode"] for m in mesh["materials"]},
                         {"grass": "opaque", "glass": "transparent", "fence": "cutout", "lamp": "opaque"})
        for m in mesh["materials"]:
            if m["texture"]:
                self.assertTrue(os.path.isfile(f"{self.dir}/maps/test-valley/{m['texture']}"))

    def test_triangles_face_up_for_unity(self):
        self.world("test-valley", "valley")
        ground = next(p for p in meshfile.read(self.dir + "/maps/test-valley/visual.mesh")["primitives"] if p["name"] == "ground")
        a, b, c = (ground["positions"][ground["triangles"][:, i]] for i in range(3))
        # Unity's front faces are clockwise in its left-handed space, which makes this cross product point outwards.
        self.assertTrue((np.cross(b - a, c - a)[:, 1] > 0).all())

    def test_splats(self):
        world = self.world("room", "room")
        self.assertTrue(world["closed"])
        low, high = np.array(world["bounds"]["min"]), np.array(world["bounds"]["max"])
        np.testing.assert_allclose(low, [-3, 0, -2], atol=0.16)
        np.testing.assert_allclose(high, [3, 3, 2], atol=0.16)
        self.assertLess(abs(world["spawn"]["position"][1]), 0.12)
        data = contents(self.dir + "/maps/room/splats.bin")
        self.assertEqual(data[:4], b"CWSP")
        rows = np.frombuffer(data, splats.RECORD, offset=16)
        self.assertEqual(len(rows), world["visuals"][0]["count"])
        red = rows[(rows["color"][:, 0] > 200) & (rows["color"][:, 1] < 50)]
        np.testing.assert_allclose(red["position"][:, 0], 3, atol=1e-4)

    def test_import_is_repeatable_and_replaces(self):
        self.world("room", "room")
        before = contents(self.dir + "/maps/room/splats.bin")
        code, output = run("import", self.dir + "/room.ply", "--out", self.dir + "/maps", "--closed", "--id", "room")
        self.assertEqual(code, 0, output)
        self.assertEqual(before, contents(self.dir + "/maps/room/splats.bin"))

    def test_scale_and_z_up(self):
        import trimesh
        trimesh.creation.box([200, 400, 600]).export(self.dir + "/box.stl")
        code, output = run("import", self.dir + "/box.stl", "--out", self.dir + "/maps", "--scale", 0.01, "--z-up")
        self.assertEqual(code, 0, output)
        world = json.loads(contents(self.dir + "/maps/box/world.json"))
        np.testing.assert_allclose(np.subtract(world["bounds"]["max"], world["bounds"]["min"]), [2, 6, 4], atol=1e-3)
        self.assertGreater(volume(meshfile.read(self.dir + "/maps/box/collision.mesh")), 0)

    def test_wont_replace_a_folder_that_is_not_a_map(self):
        os.makedirs(self.dir + "/other/room")
        open(self.dir + "/other/room/keep.txt", "w").close()
        code, output = run("import", self.dir + "/room.ply", "--out", self.dir + "/other", "--id", "room")
        self.assertEqual(code, 1)
        self.assertIn("isn't a map", output)
        self.assertTrue(os.path.exists(self.dir + "/other/room/keep.txt"))

    def test_install_needs_yes(self):
        self.world("room", "room")
        game = self.dir + "/game"
        os.makedirs(game + "/BepInEx", exist_ok=True)
        target = game + "/BepInEx/data/CustomWorlds/maps/room"
        code, output = run("install", self.dir + "/maps/room", "--game", game)
        self.assertEqual((code, os.path.exists(target)), (1, False), output)
        code, output = run("install", self.dir + "/maps/room", "--game", game, "--yes")
        self.assertEqual(code, 0, output)
        self.assertEqual(sorted(os.listdir(target)), ["collision.mesh", "splats.bin", "world.json"])

    def test_importing_again_keeps_the_layout(self):
        layout = self.dir + "/again/room/layout.json"
        self.assertEqual(run("import", self.dir + "/room.ply", "--out", self.dir + "/again", "--closed", "--id", "room")[0], 0)
        with open(layout, "w") as f:
            json.dump(fixtures.LAYOUT, f)
        self.assertEqual(run("import", self.dir + "/room.ply", "--out", self.dir + "/again", "--closed", "--id", "room")[0], 0)
        self.assertEqual(json.loads(contents(layout)), fixtures.LAYOUT)

    def test_link(self):
        self.world("room", "room")
        game, assets, room = self.dir + "/linked", self.dir + "/library", self.dir + "/maps/room"
        data = game + "/BepInEx/data/CustomWorlds"
        os.makedirs(game + "/BepInEx")
        os.makedirs(assets)
        self.assertEqual(run("install", room, "--game", game, "--yes")[0], 0)
        link = ("link", room, "--assets", assets, "--game", game)
        self.assertEqual((run(*link)[0], os.path.islink(data + "/maps/room")), (1, False))
        for _ in range(2):  # The first replaces a copy, the second a link.
            code, output = run(*link, "--yes")
            self.assertEqual(code, 0, output)
            self.assertEqual([os.path.realpath(data + "/maps/room"), os.path.realpath(data + "/assets")], [os.path.realpath(room), os.path.realpath(assets)])
        self.assertEqual(run("install", room, "--game", game, "--yes")[0], 0)  # Back to a copy, with the original untouched.
        self.assertFalse(os.path.islink(data + "/maps/room"))
        self.assertTrue(os.path.exists(room + "/world.json"))
        os.unlink(data + "/assets")
        os.makedirs(data + "/assets/mine")
        self.assertEqual(run(*link, "--yes")[0], 1)
        self.assertTrue(os.path.isdir(data + "/assets/mine"))

    def test_layouts_match_the_contract(self):
        schema = json.loads(contents(ROOT + "/contracts/layout.schema.json"))
        check(self, schema, fixtures.LAYOUT, "fixture")
        maps = ROOT + "/maps"
        for m in os.listdir(maps) if os.path.isdir(maps) else []:
            if os.path.exists(f"{maps}/{m}/layout.json"):
                check(self, schema, json.loads(contents(f"{maps}/{m}/layout.json")), m)

    def test_worlds_match_the_contract(self):
        schema = json.loads(contents(ROOT + "/contracts/world.schema.json"))
        worlds = [self.world("test-valley", "valley"), self.world("room", "room")]
        maps = ROOT + "/maps"
        worlds += [json.loads(contents(f"{maps}/{m}/world.json")) for m in (os.listdir(maps) if os.path.isdir(maps) else [])
                   if os.path.exists(f"{maps}/{m}/world.json")]
        for world in worlds:
            check(self, schema, world, world.get("id", "?"))


def check(test, schema, value, where):
    """The parts of JSON Schema that the files in contracts/ use."""
    kinds = {"object": dict, "array": list, "string": str, "boolean": bool, "number": (int, float), "integer": int}
    test.assertIsInstance(value, kinds[schema["type"]], where)
    if "const" in schema:
        test.assertEqual(value, schema["const"], where)
    if "enum" in schema:
        test.assertIn(value, schema["enum"], where)
    if "pattern" in schema:
        test.assertRegex(value, re.compile(schema["pattern"]), where)
    if schema["type"] == "object":
        test.assertEqual(set(schema["required"]) - set(value), set(), where)
        test.assertEqual(set(value) - set(schema["properties"]), set(), where)
        for key, inner in value.items():
            check(test, schema["properties"][key], inner, f"{where}.{key}")
    if schema["type"] == "array":
        test.assertGreaterEqual(len(value), schema.get("minItems", 0), where)
        test.assertLessEqual(len(value), schema.get("maxItems", 1e9), where)
        for inner in value:
            check(test, schema["items"], inner, where + "[]")


class Pieces(unittest.TestCase):
    def test_grid_mesh_is_closed(self):
        solid = np.zeros((12, 12, 12), bool)
        solid[2:9, 3:7, 2:10] = True
        solid[4:6, 4:6, 4:6] = False
        vertices, triangles = voxels.to_mesh(voxels.Grid(solid, np.zeros(3), 0.5))
        a, b, c = (vertices[triangles[:, i]].astype(float) for i in range(3))
        self.assertAlmostEqual((a * np.cross(b, c)).sum() / 6, solid.sum() * 0.125, places=4)

    def test_split_keeps_every_triangle(self):
        vertices = np.random.default_rng(1).random((300, 3), np.float32)
        triangles = np.arange(300, dtype=np.uint32).reshape(-1, 3)
        parts = list(meshfile.split(vertices, triangles, 30))
        self.assertGreater(len(parts), 3)
        got = np.concatenate([v[t].reshape(-1, 9) for v, t in parts])
        want = vertices[triangles].reshape(-1, 9)
        np.testing.assert_array_equal(got[np.lexsort(got.T)], want[np.lexsort(want.T)])

    def test_scene_folder_cannot_be_left(self):
        with tempfile.TemporaryDirectory() as d:
            with self.assertRaises(ValueError):
                sources.Folder(d).read("../secret")


if __name__ == "__main__":
    unittest.main()
