using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CustomWorlds
{
    /// <summary>
    /// Draws a Gaussian splat scan in the transparent queue. Gates, drones and other solid objects are drawn first and hide
    /// the splats behind them; splats in front blend over them, so tracks built in a scan look like they stand in it.
    /// </summary>
    public sealed class SplatCloud : MonoBehaviour
    {
        /// <summary>How far the camera moves before a new order is asked for, in metres.</summary>
        public float ResortDistance = 0.05f;

        /// <summary>Splats this close behind each other, in metres, still blend: a surface is made of several layers.</summary>
        private const float SurfaceDepth = 0.06f;
        private const int UploadPerFrame = 1 << 19;
        private GraphicsBuffer _splats, _order, _nextOrder, _indices;
        private uint[] _uploading;
        private int _uploaded;
        private Material _material;
        private SplatSorter _sorter;
        private Bounds _bounds;
        private int _count;
        private Vector3 _sortedFrom;
        private bool _asked, _drawable, _reported;
        private int _switches;
        private Vector3 _eye;
        private float _eyeScore;
        private Camera _eyeCamera, _following;
        private readonly HashSet<int> _seen = new HashSet<int>();

        public int Count => _count;
        /// <summary>Whether it has been sorted once, and so shows.</summary>
        public bool Drawable => _drawable;
        public int LastSortMilliseconds => _sorter?.LastMilliseconds ?? 0;
        public int Sorts => _sorter?.Sorts ?? 0;

        public void Initialize(Splat[] splats, Vector3[] positions, Bounds bounds, Shader shader)
        {
            _count = splats.Length;
            _bounds = bounds;
            _bounds.Expand(4);
            _splats = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, SplatFile.Stride);
            _splats.SetData(splats);
            _order = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, 4);
            _nextOrder = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, 4);
            _indices = new GraphicsBuffer(GraphicsBuffer.Target.Index, 6, 2);
            _indices.SetData(new ushort[] { 0, 1, 2, 2, 1, 3 });
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _material.SetBuffer("_Splats", _splats);
            _material.SetBuffer("_Order", _order);
            _material.SetInteger("_Count", _count);
            _material.SetFloat("_Behind", SurfaceDepth);
            _sorter = new SplatSorter(positions);
        }

        private void OnEnable() => Camera.onPreCull += Watch;
        private void OnDisable() => Camera.onPreCull -= Watch;

        /// <summary>Finds the camera the player looks through: the one tagged as the main one, or else the largest view.</summary>
        private void Watch(Camera c)
        {
            if (c.cameraType != CameraType.Game || (c.cullingMask & 1 << gameObject.layer) == 0) return;
            var score = (float)c.pixelWidth * c.pixelHeight + (c.CompareTag("MainCamera") ? 1e9f : 0);
            var at = c.transform.position;
            if (_seen.Count < 20 && _seen.Add(c.GetInstanceID()))
                Debug.Log($"[CustomWorlds] camera '{c.name}' tag {c.tag} {c.pixelWidth}x{c.pixelHeight} depth {c.depth} to {(c.targetTexture != null ? c.targetTexture.name + " (texture)" : "screen")} at {at:F1}");
            if (score < _eyeScore) return;
            _eyeScore = score;
            _eye = at;
            _eyeCamera = c;
        }

        private void LateUpdate()
        {
            if (_sorter == null) return;
            if (_sorter.Failure != null && !_reported)
            {
                _reported = true;
                Debug.LogError("[CustomWorlds] splat sorting stopped: " + _sorter.Failure);
            }
            if (_eyeScore > 0 && (!_asked || (_eye - _sortedFrom).sqrMagnitude > ResortDistance * ResortDistance))
            {
                _sorter.Request(_eye);
                _sortedFrom = _eye;
                _asked = true;
            }
            if (_eyeScore > 0 && _eyeCamera != _following)
            {
                _following = _eyeCamera;
                if (_switches++ < 20 && _following != null) Debug.Log($"[CustomWorlds] sorting for camera '{_following.name}'");
            }
            _eyeScore = 0;
            Upload();
            if (!_drawable) return;
            var p = new RenderParams(_material)
            {
                worldBounds = _bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            };
            Graphics.RenderPrimitivesIndexed(p, MeshTopology.Triangles, _indices, 6, 0, _count);
        }

        /// <summary>Copies a new order to the graphics card over a few frames, so that no single frame has to wait for all of it.</summary>
        private void Upload()
        {
            if (_uploading == null)
            {
                if (!_sorter.TryTake(out _uploading)) return;
                _uploaded = 0;
            }
            var part = Mathf.Min(UploadPerFrame, _count - _uploaded);
            _nextOrder.SetData(_uploading, _uploaded, _uploaded, part);
            _uploaded += part;
            if (_uploaded < _count) return;
            _uploading = null;
            (_order, _nextOrder) = (_nextOrder, _order);
            _material.SetBuffer("_Order", _order);
            _drawable = true;
        }

        private void OnDestroy()
        {
            _sorter?.Dispose();
            _splats?.Dispose();
            _order?.Dispose();
            _nextOrder?.Dispose();
            _indices?.Dispose();
            if (_material != null) Destroy(_material);
        }
    }
}
