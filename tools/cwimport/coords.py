"""Coordinate conversions. Packages are in Unity space: metres, Y up, left-handed.

glTF, PlayCanvas and three.js are right-handed with Y up; Unity is reached by mirroring Z, so a scene's -Z (forward)
becomes +Z. Raw Gaussian splat files are stored Y down, turned 180 degrees about Z from that.
"""
import numpy as np


def points_to_unity(points):
    return np.asarray(points, np.float32) * np.array([1, 1, -1], np.float32)


def splat_file_to_scene(positions, quats):
    """Raw splat file space (Y down) to Y-up right-handed: a half turn about Z. Quaternions are (x, y, z, w)."""
    x, y, z, w = np.asarray(quats).T
    return positions * np.array([-1, -1, 1], np.float32), np.stack([-y, x, w, -z], 1)


def quats_to_unity(quats):
    return np.asarray(quats) * np.array([-1, -1, 1, 1], np.float32)


def rotate(quats, v):
    """Rotates vector v by each quaternion."""
    q, v = np.asarray(quats, np.float64), np.asarray(v, np.float64)
    t = 2 * np.cross(q[:, :3], v)
    return v + q[:, 3:4] * t + np.cross(q[:, :3], t)
