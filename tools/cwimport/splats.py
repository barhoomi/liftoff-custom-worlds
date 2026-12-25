"""Reads Gaussian splats (SOG version 2, or 3DGS .ply) and writes the mod's splats.bin."""
import io
import json
import struct
import zipfile
from dataclasses import dataclass

import numpy as np
from PIL import Image

from . import coords

SH_C0 = 0.28209479177387814
RECORD = np.dtype([("position", "<f4", 3), ("color", "u1", 4), ("rotation", "<i2", 4), ("scale", "<f2", 3), ("pad", "<u2")])
MAGIC = b"CWSP"
assert RECORD.itemsize == 32  # The shader's struct has this stride.


@dataclass
class Splats:
    """Y-up, right-handed. rotations are (x, y, z, w); scales are standard deviations in metres; colors are sRGB 0..1."""
    positions: np.ndarray
    rotations: np.ndarray
    scales: np.ndarray
    colors: np.ndarray
    alphas: np.ndarray

    def __len__(self):
        return len(self.positions)

    def keep(self, mask):
        return Splats(*(a[mask] for a in (self.positions, self.rotations, self.scales, self.colors, self.alphas)))


def read_sog(read):
    """read(name) -> bytes of one of the scene's files."""
    meta = json.loads(read("meta.json"))
    if meta.get("version") != 2:
        raise ValueError(f"SOG version {meta.get('version')} is not supported (only 2)")
    count = meta["count"]

    def pixels(name):
        image = np.asarray(Image.open(io.BytesIO(read(name))).convert("RGBA")).reshape(-1, 4)
        if len(image) < count:
            raise ValueError(f"{name} holds {len(image)} splats, expected {count}")
        return image[:count]

    low, high = (pixels(f) for f in meta["means"]["files"])
    unit = (low[:, :3].astype(np.uint16) | high[:, :3].astype(np.uint16) << 8) / np.float32(65535)
    mins, maxs = np.array(meta["means"]["mins"], np.float32), np.array(meta["means"]["maxs"], np.float32)
    logged = mins + unit * (maxs - mins)
    positions = np.sign(logged) * np.expm1(np.abs(logged))
    scales = np.exp(np.array(meta["scales"]["codebook"], np.float32))[pixels(meta["scales"]["files"][0])[:, :3]]
    # The three smallest components; alpha says which of (w, x, y, z) was left out.
    packed = pixels(meta["quats"]["files"][0])
    three = (packed[:, :3] / np.float32(255) - 0.5) * np.float32(np.sqrt(2))
    largest = np.sqrt(np.maximum(0, 1 - (three ** 2).sum(1)))
    mode = packed[:, 3].astype(int) - 252
    wxyz = np.empty((count, 4), np.float32)
    for m in range(4):
        rows = mode == m
        others = [i for i in range(4) if i != m]
        wxyz[np.ix_(rows, others)] = three[rows]
        wxyz[rows, m] = largest[rows]
    sh0 = pixels(meta["sh0"]["files"][0])
    colors = 0.5 + SH_C0 * np.array(meta["sh0"]["codebook"], np.float32)[sh0[:, :3]]
    positions, rotations = coords.splat_file_to_scene(positions, wxyz[:, [1, 2, 3, 0]])
    return Splats(positions, rotations, scales, colors.clip(0, 1), sh0[:, 3] / np.float32(255))


def read_sog_zip(path):
    with zipfile.ZipFile(path) as z:
        return read_sog(z.read)


def ply_header(data):
    end = data.index(b"end_header\n") + len(b"end_header\n")
    return data[:end].decode("ascii", "replace").splitlines(), end


def is_splat_ply(path):
    with open(path, "rb") as f:
        head = f.read(8192)
    return b"f_dc_0" in head and b"rot_0" in head


def read_ply(path):
    with open(path, "rb") as f:
        data = f.read()
    lines, start = ply_header(data)
    if "format binary_little_endian 1.0" not in lines:
        raise ValueError("only binary little-endian splat .ply files are supported")
    types = {"float": "<f4", "uchar": "u1", "double": "<f8", "int": "<i4", "uint": "<u4", "short": "<i2", "ushort": "<u2"}
    count, fields, element = 0, [], None
    for line in lines:
        words = line.split()
        if words[:1] == ["element"]:
            if element is None and words[1] != "vertex":
                raise ValueError("the .ply doesn't start with its splats (compressed .ply is not supported; export .sog)")
            element = words[1]
            if element == "vertex":
                count = int(words[2])
        elif words[:1] == ["property"] and element == "vertex":
            fields.append((words[2], types[words[1]]))
    v = np.frombuffer(data, np.dtype(fields), count, start)

    def stack(*names):
        return np.stack([v[n].astype(np.float32) for n in names], 1)

    rotations = stack("rot_1", "rot_2", "rot_3", "rot_0")
    rotations /= np.maximum(np.linalg.norm(rotations, axis=1, keepdims=True), 1e-9)
    positions, rotations = coords.splat_file_to_scene(stack("x", "y", "z"), rotations)
    return Splats(positions, rotations, np.exp(stack("scale_0", "scale_1", "scale_2")),
                  (0.5 + SH_C0 * stack("f_dc_0", "f_dc_1", "f_dc_2")).clip(0, 1),
                  1 / (1 + np.exp(-v["opacity"].astype(np.float32))))


def write(path, splats):
    out = np.zeros(len(splats), RECORD)
    out["position"] = coords.points_to_unity(splats.positions)
    out["color"][:, :3] = np.round(splats.colors * 255)
    out["color"][:, 3] = np.round(splats.alphas * 255)
    out["rotation"] = np.round(coords.quats_to_unity(splats.rotations).clip(-1, 1) * 32767)
    out["scale"] = splats.scales
    # Nearby splats sit together in memory, which makes both sorting and drawing friendlier to caches.
    cell = np.floor((out["position"] - out["position"].min(0)) / 2).astype(np.int64)
    out = out[np.lexsort((cell[:, 1], cell[:, 0], cell[:, 2]))]
    with open(path, "wb") as f:
        f.write(MAGIC + struct.pack("<III", 1, len(out), RECORD.itemsize))
        out.tofile(f)
