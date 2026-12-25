"""Solid voxel grids: SuperSplat's .voxel files, grids made from splats, and turning a grid into a collision mesh."""
import json
from dataclasses import dataclass

import numpy as np

SOLID = 0xFF000000


@dataclass
class Grid:
    """solid[z, y, x] in Y-up right-handed space; origin is the low corner of the grid."""
    solid: np.ndarray
    origin: np.ndarray
    size: float


def read_supersplat(json_bytes, bin_bytes):
    """splat-transform's sparse voxel octree: 4x4x4 leaves under 8-way nodes (child mask in the top byte)."""
    head = json.loads(json_bytes)
    if str(head.get("version")) != "1.1" or head["leafSize"] != 4:
        raise ValueError(f"voxel file version {head.get('version')} is not supported (only 1.1)")
    words = np.frombuffer(bin_bytes, "<u4")
    if len(words) < head["nodeCount"] + head["leafDataCount"]:
        raise ValueError("voxel data is cut short")
    nodes, leaves = words[:head["nodeCount"]], words[head["nodeCount"]:]
    low, high, size = np.array(head["gridBounds"]["min"]), np.array(head["gridBounds"]["max"]), head["voxelResolution"]
    nx, ny, nz = np.round((high - low) / size).astype(int)
    blocks = [-(-n // 4) for n in (nx, ny, nz)]
    solid = np.zeros((blocks[2] * 4, blocks[1] * 4, blocks[0] * 4), bool)

    def fill(corner, span):
        x, y, z = corner * 4
        solid[z:z + span * 4, y:y + span * 4, x:x + span * 4] = True

    index, corner = np.array([0]), np.zeros((1, 3), int)
    for level in range(head["treeDepth"], -1, -1):
        value = nodes[index]
        full = value == SOLID
        for c in corner[full]:
            fill(c, 1 << level)
        mask, base = value >> 24, (value & 0xFFFFFF).astype(int)
        leaf = ~full & ((mask == 0) | (level == 0))
        inside = leaf & (corner < blocks).all(1)
        if inside.any():
            pair = np.stack([leaves[base[inside] * 2], leaves[base[inside] * 2 + 1]], 1).astype("<u4")
            bits = np.unpackbits(pair.view(np.uint8), axis=1, bitorder="little").reshape(-1, 4, 4, 4).astype(bool)
            at = corner[inside] * 4
            o = np.arange(4)
            solid[at[:, 2, None, None, None] + o[:, None, None], at[:, 1, None, None, None] + o[:, None],
                  at[:, 0, None, None, None] + o] = bits
        inner = ~full & ~leaf
        if not inner.any():
            break
        mask, base, parent = mask[inner], base[inner], corner[inner]
        next_index, next_corner, before = [], [], np.zeros(len(mask), int)
        for child in range(8):
            has = (mask >> child & 1).astype(bool)
            next_index.append(base[has] + before[has])
            next_corner.append(parent[has] + np.array([child & 1, child >> 1 & 1, child >> 2]) * (1 << level - 1))
            before += has
        index, corner = np.concatenate(next_index), np.concatenate(next_corner)
    return Grid(solid[:nz, :ny, :nx], low, size)


def from_splats(splats, size=0.05, min_alpha=0.3, max_scale=1.0):
    """A grid for a scan that came without one: every voxel a solid enough splat's disc passes through."""
    from . import coords
    s = splats.keep((splats.alphas >= min_alpha) & (splats.scales.max(1) <= max_scale))
    if not len(s):
        raise ValueError("no splat is solid enough to collide with")
    origin = np.floor(s.positions.min(0) / size - 2) * size
    shape = np.ceil((s.positions.max(0) - origin) / size).astype(int) + 3
    if np.prod(shape.astype(float)) > 1.5e9:
        raise ValueError(f"a {size} m grid is too large for this scan; pass a larger --voxel")
    solid = np.zeros(shape[::-1], bool)
    axes = [coords.rotate(s.rotations, a) * s.scales[:, i:i + 1] for i, a in enumerate(np.eye(3))]
    steps = int(np.clip(np.ceil(np.percentile(s.scales.max(1), 95) / size), 1, 6))
    offsets = np.linspace(-1, 1, 2 * steps + 1)
    for a in offsets:
        for b in offsets:
            for c in ((0,) if np.median(s.scales.min(1)) < size / 2 else offsets):
                if a * a + b * b + c * c > 1.01:
                    continue
                order = np.argsort(-s.scales, 1)  # Largest axes first, so discs are covered whichever way they lie.
                stack = np.stack(axes, 1)
                rows = np.arange(len(s))
                p = s.positions + a * stack[rows, order[:, 0]] + b * stack[rows, order[:, 1]] + c * stack[rows, order[:, 2]]
                i = ((p - origin) / size).astype(int).clip(0, shape - 1)
                solid[i[:, 2], i[:, 1], i[:, 0]] = True
    return Grid(solid, origin, size)


def drop_specks(grid, min_voxels):
    """Removes free-floating bits, which scans have and pilots would hit without seeing."""
    from scipy import ndimage
    labels, count = ndimage.label(grid.solid, np.ones((3, 3, 3), int))
    sizes = np.bincount(labels.ravel())
    sizes[0] = 0
    keep = sizes >= min_voxels
    return Grid(keep[labels], grid.origin, grid.size), int((~keep[1:]).sum())


def to_mesh(grid):
    """The grid's outer faces, merged into rectangles. Returns right-handed (vertices, triangles) facing outward.

    Vertices are not shared between rectangles: only collision uses this mesh."""
    solid, quads = grid.solid, []
    for axis in range(3):  # Index into (z, y, x).
        low, high = [slice(None)] * 3, [slice(None)] * 3
        low[axis], high[axis] = slice(None, -1), slice(1, None)
        for side in (0, 1):
            faces = solid.copy()
            if side:
                faces[tuple(low)] &= ~solid[tuple(high)]
            else:
                faces[tuple(high)] &= ~solid[tuple(low)]
            cells = np.stack(np.unravel_index(np.flatnonzero(faces), faces.shape), 1)
            quads.append(_rectangles(cells, faces.shape, axis, side))
    q = np.concatenate(quads)
    vertices = (q[:, :, ::-1] * grid.size + grid.origin).reshape(-1, 3).astype(np.float32)
    first = np.arange(len(q))[:, None] * 4
    return vertices, (first + np.array([[0, 1, 2, 0, 2, 3]])).reshape(-1, 3).astype(np.uint32)


def _rectangles(cells, shape, axis, side):
    """Rectangles covering face cells (n, 3) that lie across `axis`, as corners (m, 4, 3) in (z, y, x) grid units."""
    if not len(cells):
        return np.zeros((0, 4, 3), int)
    row_axis, col_axis = [a for a in range(3) if a != axis]
    dims = shape[axis], shape[row_axis], shape[col_axis]
    order = np.sort(np.ravel_multi_index((cells[:, axis], cells[:, row_axis], cells[:, col_axis]), dims))
    layer, row, col = np.unravel_index(order, dims)
    # Cells side by side make runs; equal runs in neighbouring rows make rectangles.
    joined = (np.diff(layer) == 0) & (np.diff(row) == 0) & (np.diff(col) == 1)
    first, last = np.flatnonzero(np.r_[True, ~joined]), np.flatnonzero(np.r_[~joined, True])
    runs = np.stack([layer[first], col[first], col[last] + 1, row[first]], 1)
    runs = runs[np.lexsort(runs.T[::-1])]
    joined = (np.diff(runs[:, :3], axis=0) == 0).all(1) & (np.diff(runs[:, 3]) == 1)
    first, last = np.flatnonzero(np.r_[True, ~joined]), np.flatnonzero(np.r_[~joined, True])
    c0, c1, r0, r1 = runs[first, 1], runs[first, 2], runs[first, 3], runs[last, 3] + 1
    out = np.empty((len(first), 4, 3), int)
    out[:, :, axis] = (runs[first, 0] + side)[:, None]
    out[:, :, row_axis] = np.stack([r0, r0, r1, r1], 1)
    out[:, :, col_axis] = np.stack([c0, c1, c1, c0], 1)
    # Counter-clockwise seen from outside, in (x, y, z).
    normal = np.cross((out[0, 1] - out[0, 0])[::-1], (out[0, 2] - out[0, 1])[::-1])[2 - axis]
    return out if (normal > 0) == bool(side) else out[:, ::-1]
