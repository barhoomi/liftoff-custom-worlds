using System.Linq;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Leaves out leaves that are far from every camera. A campus has a million triangles of them, and the game's screen effects draw
    /// them twice more. From this far a tree is a few points high, in haze, and its trunk stays; at
    /// 1,000 m bare trunks showed on the skyline. It works for trees whose model is cut
    /// into tiles; the box of a wood that reaches across the map is always near.
    /// </summary>
    public sealed class FarLeaves
    {
        /// <summary>Metres. Can be changed for tests and measurements.</summary>
        public static float Reach = 1400;

        private readonly MeshRenderer[] _leaves;
        private readonly bool[] _hidden;

        public FarLeaves(MeshRenderer[] all, WorldShaders shaders)
        {
            _leaves = all.Where(r => r.sharedMaterial != null && r.sharedMaterial.shader == shaders.Cutout).ToArray();
            _hidden = System.Array.ConvertAll(_leaves, r => r.forceRenderingOff);
        }

        /// <summary>Call it now and then; `all` shows everything, for reflection pictures.</summary>
        public void Look(bool all)
        {
            var eyes = new Eyes(all);
            for (var i = 0; i < _leaves.Length; i++)
            {
                if (_leaves[i] == null) continue;       // Its asset has changed.
                var hide = !eyes.Near(_leaves[i].bounds, Reach + (_hidden[i] ? 0 : 50));
                if (hide != _hidden[i]) _leaves[i].forceRenderingOff = _hidden[i] = hide;
            }
        }
    }

    /// <summary>Where all cameras are now.</summary>
    public readonly struct Eyes
    {
        private static readonly Camera[] Cameras = new Camera[32];
        private static readonly Vector3[] Places = new Vector3[32];
        private readonly int _count;

        /// <param name="all">Whether everything counts as near.</param>
        public Eyes(bool all)
        {
            _count = all || Camera.allCamerasCount > Cameras.Length ? 0 : Camera.GetAllCameras(Cameras);
            for (var i = 0; i < _count; i++) Places[i] = Cameras[i].transform.position;
        }

        /// <summary>Whether a camera is this near to a box. Without cameras everything is.</summary>
        public bool Near(Bounds box, float reach)
        {
            for (var i = 0; i < _count; i++) if (box.SqrDistance(Places[i]) < reach * reach) return true;
            return _count == 0;
        }
    }
}
