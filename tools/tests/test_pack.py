"""cw pack: a map and the assets its layout places become one file the loader can install."""
import json
import os
import tempfile
import unittest
import zipfile

from cwimport import __main__ as cli
from test_import import run


def make_map(root, license="CC0", place=("post", "gate", "post")):
    folder = os.path.join(root, "maps", "hall")
    os.makedirs(folder)
    world = {"format": 1, "id": "hall", "name": "Test hall", "license": license, "author": "Tester",
             "spawn": {"position": [0, 0, 0], "yaw": 0}, "bounds": {"min": [-5, 0, -5], "max": [5, 3, 5]}}
    with open(os.path.join(folder, "world.json"), "w") as f:
        json.dump(world, f)
    with open(os.path.join(folder, "collision.mesh"), "wb") as f:
        f.write(b"CWMS-collision")
    with open(os.path.join(folder, "layout.json"), "w") as f:
        json.dump({"format": 1, "place": [{"asset": a, "position": [0, 0, 0]} for a in place]}, f)
    return folder


def make_assets(root, ids=("post", "gate", "unused"), settings=("gate",)):
    assets = os.path.join(root, "assets")
    for i in ids:
        os.makedirs(os.path.join(assets, i, "source"))
        with open(os.path.join(assets, i, "source", i + ".glb"), "wb") as f:
            f.write(b"glTF-" + i.encode())
        with open(os.path.join(assets, i, "notes.md"), "w") as f:
            f.write("not part of a pack")
        if i in settings:
            with open(os.path.join(assets, i, "asset.json"), "w") as f:
                json.dump({"solid": False}, f)
    return assets


@unittest.skipUnless(os.path.isfile(cli.LMK), "liftoff-modkit is not beside this repo")
class Pack(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = self._tmp.name
        self.out = os.path.join(self.root, "dist")

    def tearDown(self):
        self._tmp.cleanup()

    def pack(self, *extra, **kw):
        folder = make_map(self.root, **kw)
        return run("pack", folder, "--version", "0.2.0", "--assets", make_assets(self.root), "--out", self.out, *extra)

    def test_pack_holds_the_map_and_only_the_assets_it_places(self):
        code, text = self.pack()
        self.assertEqual(code, 0, text)
        with zipfile.ZipFile(os.path.join(self.out, "hall-0.2.0.lpack")) as z:
            names = sorted(z.namelist())
            manifest = json.loads(z.read("pack.json"))
            self.assertEqual(z.read("data/CustomWorlds/assets/post/source/post.glb"), b"glTF-post")
        self.assertEqual(names, [
            "data/CustomWorlds/assets/gate/asset.json",
            "data/CustomWorlds/assets/gate/source/gate.glb",
            "data/CustomWorlds/assets/post/source/post.glb",
            "data/CustomWorlds/maps/hall/collision.mesh",
            "data/CustomWorlds/maps/hall/layout.json",
            "data/CustomWorlds/maps/hall/world.json",
            "pack.json",
        ])
        self.assertEqual((manifest["id"], manifest["type"], manifest["version"], manifest["name"]), ("hall", "map", "0.2.0", "Test hall"))
        self.assertEqual(manifest["assets"], ["post", "gate"])
        self.assertEqual(manifest["authors"], ["Tester"])
        self.assertEqual(manifest["requires"][0]["id"], "custom-worlds")
        self.assertRegex(manifest["requires"][0]["min"], r"^\d+\.\d+\.\d+$")
        self.assertEqual(len(manifest["files"]), 6)

    def test_missing_asset_is_named_and_nothing_is_made(self):
        code, text = self.pack(place=("post", "ghost"))
        self.assertEqual(code, 1)
        self.assertIn("ghost", text)
        self.assertFalse(os.path.exists(self.out))

    def test_private_map_gets_a_warning(self):
        code, text = self.pack(license="Private")
        self.assertEqual(code, 0, text)
        self.assertIn("Private", text)
        self.assertIn("Don't publish", text)

    def test_version_must_be_three_numbers(self):
        folder = make_map(self.root)
        code, text = run("pack", folder, "--version", "1.2", "--assets", make_assets(self.root), "--out", self.out)
        self.assertEqual(code, 1)
        self.assertIn("1.2.3", text)

    def test_map_without_a_layout_packs_alone(self):
        folder = make_map(self.root)
        os.remove(os.path.join(folder, "layout.json"))
        code, text = run("pack", folder, "--version", "0.2.0", "--assets", make_assets(self.root), "--out", self.out)
        self.assertEqual(code, 0, text)
        with zipfile.ZipFile(os.path.join(self.out, "hall-0.2.0.lpack")) as z:
            self.assertFalse([n for n in z.namelist() if "/assets/" in n])


if __name__ == "__main__":
    unittest.main()
