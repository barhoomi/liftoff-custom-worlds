"""The mod's mesh container: "CWMS", version, JSON length, JSON (padded to 4 bytes), then the arrays it points to."""
import json
import struct

import numpy as np

MAGIC = b"CWMS"


def write(path, primitives, materials=()):
    """primitives: dicts of name, material (index or -1), positions, indices, and optionally normals, uvs, colors.

    Arrays are already in Unity space. Every vertex and index offset counts bytes from the end of the JSON."""
    blob, listed, offset = [], [], 0

    def put(array, dtype):
        nonlocal offset
        data = np.ascontiguousarray(array, dtype).tobytes()
        data += b"\0" * (-len(data) % 4)
        blob.append(data)
        offset += len(data)
        return offset - len(data)

    for p in primitives:
        entry = {"name": p.get("name", ""), "material": int(p.get("material", -1)), "vertices": len(p["positions"]),
                 "indices": int(np.size(p["indices"])), "positionsAt": put(p["positions"], "<f4"),
                 "indicesAt": put(p["indices"], "<u4")}
        for key, dtype in (("normals", "<f4"), ("uvs", "<f4"), ("colors", "u1")):
            entry[key + "At"] = put(p[key], dtype) if p.get(key) is not None else -1
        listed.append(entry)
    head = json.dumps({"primitives": listed, "materials": list(materials)}).encode()
    head += b" " * (-len(head) % 4)
    with open(path, "wb") as f:
        f.write(MAGIC + struct.pack("<II", 1, len(head)) + head)
        f.writelines(blob)


def read(path):
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] != MAGIC:
        raise ValueError(f"{path} is not a mesh file")
    _, length = struct.unpack_from("<II", data, 4)
    head, start = json.loads(data[12:12 + length]), 12 + length
    for p in head["primitives"]:
        p["positions"] = np.frombuffer(data, "<f4", p["vertices"] * 3, start + p["positionsAt"]).reshape(-1, 3)
        p["triangles"] = np.frombuffer(data, "<u4", p["indices"], start + p["indicesAt"]).reshape(-1, 3)
    return head


def split(vertices, triangles, most=60000):
    """Cuts a large triangle soup into nearby pieces, so the game can prepare their colliders in parallel."""
    parts = [np.arange(len(triangles))]
    centers = vertices[triangles].mean(1)
    done = []
    while parts:
        rows = parts.pop()
        if len(rows) <= most:
            done.append(rows)
            continue
        c = centers[rows]
        axis = np.argmax(np.ptp(c, axis=0))
        order = np.argsort(c[:, axis], kind="stable")
        half = len(rows) // 2
        parts += [rows[order[:half]], rows[order[half:]]]
    for rows in done:
        used, index = np.unique(triangles[rows], return_inverse=True)
        yield vertices[used], index.reshape(-1, 3).astype(np.uint32)
