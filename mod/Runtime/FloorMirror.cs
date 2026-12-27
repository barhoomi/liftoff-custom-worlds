using UnityEngine;
using UnityEngine.Rendering;

namespace CustomWorlds
{
    /// <summary>
    /// What a glossy floor reflects: the room seen from under the floor, drawn for each camera that looks at the floor from close by.
    /// WorldGlossy.shader bends and blurs that picture the way the floor's own surface does. Sits on every glossy surface of a map,
    /// which must be flat and level; from further away the surface falls back to the room's reflection picture (Reflections).
    /// </summary>
    public sealed class FloorMirror : MonoBehaviour
    {
        /// <summary>Size of the picture beside the screen's: 0.5 draws a quarter of the pixels. 0 switches mirrors off.</summary>
        public static float Detail = 0.5f;
        /// <summary>For measurements: a mirror with nothing in it, which leaves the cost of the floor's own surface.</summary>
        public static bool Empty;
        /// <summary>How far from the floor's edge, and how far away things are, in metres, for a mirror to be worth drawing.</summary>
        private const float Near = 12, Reach = 70;
        /// <summary>Things outside the mirror's room are left out when they are smaller than this, or further from the room than that.</summary>
        private const float Large = 16, Around = 15;
        /// <summary>What stands this close to the room shows through its doorways.</summary>
        private const float Beside = 4;

        private static readonly int On = Shader.PropertyToID("_MirrorOn"), Picture = Shader.PropertyToID("_MirrorPicture"),
            Depth = Shader.PropertyToID("_MirrorDepth"), Back = Shader.PropertyToID("_MirrorBack"), Drawing = Shader.PropertyToID("_MirrorDrawing"),
            Size = Shader.PropertyToID("_MirrorSize"), Floor = Shader.PropertyToID("_MirrorFloor");
        /// <summary>MirrorClean.shader.</summary>
        internal static Shader Clean;
        private static Material _clean;
        private static Camera _eye;
        private static RenderTexture _drawn, _picture, _depth;
        private static int _users, _frame;
        private static Camera _for;
        private static float _height;
        private static bool _busy;
        private Renderer _renderer;
        private Renderer[] _elsewhere;

        /// <summary>The rooms of the map, and everything in it. A mirror leaves out small things in other rooms, and whatever is far
        /// from its own; walls stay, so that a doorway still shows something behind it. Empty: it draws everything.</summary>
        internal static (Bounds[] Rooms, Renderer[] Things) Map;
        private static int _maps;
        private int _map = -1;
        internal static void Set(Bounds[] rooms, Renderer[] things) { Map = (rooms, things); _maps++; }

        private Renderer[] Elsewhere()
        {
            if (_map == _maps && _elsewhere != null) return _elsewhere;
            _map = _maps;
            _elsewhere = System.Array.Empty<Renderer>();
            if (Map.Rooms == null) return _elsewhere;
            foreach (var r in Map.Rooms)
            {
                var room = r;
                if (!room.Contains(_renderer.bounds.center)) continue;
                room.Expand(2 * Beside);
                var around = r;
                around.Expand(2 * Around);
                return _elsewhere = System.Array.FindAll(Map.Things, t =>
                {
                    if (t == null || t == _renderer) return false;
                    var b = t.bounds;
                    return !b.Intersects(room) && (Mathf.Max(b.size.x, b.size.y, b.size.z) < Large || !b.Intersects(around) || t.sharedMaterial.renderQueue > 2000);
                });
            }
            return _elsewhere;
        }

        /// <summary>Mirrors drawn since the start, for tests.</summary>
        public static int Drawn { get; private set; }

        private void Awake() { _renderer = GetComponent<Renderer>(); _users++; }

        private void OnDestroy()
        {
            if (--_users > 0) return;
            if (_eye != null) Destroy(_eye.gameObject);
            Free();
            Shader.SetGlobalFloat(On, 0);
            Map = default;
        }

        // Unity calls this for each camera that is about to draw the floor.
        private void OnWillRenderObject()
        {
            var camera = Camera.current;
            if (_busy || camera == null) return;
            var box = _renderer.bounds;
            var at = camera.transform.position;
            var height = box.max.y;
            // The floors of one hall share a mirror; a reflection picture or a small camera has no use for one.
            if (_frame == Time.frameCount && _for == camera && Mathf.Abs(_height - height) < 0.01f) return;
            var wanted = Detail > 0 && camera.cameraType == CameraType.Game && camera.pixelHeight >= 300 && !camera.orthographic
                && at.y > height + 0.005f && box.SqrDistance(at) < Near * Near;
            if (wanted) Draw(camera, height, Elsewhere());
            else if (_frame != Time.frameCount || _for != camera) Shader.SetGlobalFloat(On, 0);
        }

        private static void Draw(Camera camera, float height, Renderer[] elsewhere)
        {
            _busy = true;
            int shadows = (int)QualitySettings.shadows, lights = QualitySettings.pixelLightCount;
            var inside = GL.invertCulling;
            try
            {
                int w = Mathf.Max(64, Mathf.RoundToInt(camera.pixelWidth * Detail)), h = Mathf.Max(64, Mathf.RoundToInt(camera.pixelHeight * Detail));
                Prepare(w, h);
                var flip = Matrix4x4.identity;
                flip.m11 = -1;
                flip.m13 = 2 * height;
                _eye.CopyFrom(camera);      // Also takes its rect, target and effects' needs, which are set right after.
                _eye.enabled = false;
                _eye.rect = new Rect(0, 0, 1, 1);
                _eye.depthTextureMode = DepthTextureMode.None;
                _eye.renderingPath = RenderingPath.Forward;
                _eye.allowMSAA = false;
                _eye.allowHDR = true;
                _eye.useOcclusionCulling = false;
                _eye.farClipPlane = Reach;
                if (Empty) _eye.cullingMask = 0;
                _eye.SetTargetBuffers(_drawn.colorBuffer, _depth.depthBuffer);
                _eye.transform.SetPositionAndRotation(flip.MultiplyPoint(camera.transform.position), camera.transform.rotation);
                _eye.worldToCameraMatrix = camera.worldToCameraMatrix * flip;
                var shape = camera.projectionMatrix;
                float near = Mathf.Max(camera.nearClipPlane, 0.01f);
                shape.m22 = -(Reach + near) / (Reach - near);
                shape.m23 = -2 * Reach * near / (Reach - near);
                _eye.projectionMatrix = shape;
                _eye.cullingMatrix = shape * _eye.worldToCameraMatrix;
                // Cut off at the floor: what is under it would stand in the way.
                var under = Matrix4x4.Transpose(Matrix4x4.Inverse(_eye.worldToCameraMatrix)) * new Vector4(0, 1, 0, -height - 0.002f);
                shape = _eye.CalculateObliqueMatrix(under);
                _eye.projectionMatrix = shape;

                QualitySettings.shadows = ShadowQuality.Disable;
                QualitySettings.pixelLightCount = 0;
                Shader.SetGlobalFloat(Drawing, 1);
                GL.invertCulling = !inside;
                foreach (var r in elsewhere) if (r != null) r.forceRenderingOff = true;
                _eye.Render();
                // One point that isn't a number would become a black square in the smaller copies.
                GL.invertCulling = false;
                Shader.SetGlobalTexture(Depth, _depth);
                Shader.SetGlobalMatrix(Back, (GL.GetGPUProjectionMatrix(shape, true) * _eye.worldToCameraMatrix).inverse);
                Shader.SetGlobalFloat(Floor, height);
                var target = RenderTexture.active;
                Graphics.Blit(_drawn, _picture, _clean);
                RenderTexture.active = target;
                _picture.GenerateMips();
                Shader.SetGlobalTexture(Picture, _picture);
                Shader.SetGlobalVector(Size, new Vector4(w, h));
                Shader.SetGlobalFloat(On, 1);
                _frame = Time.frameCount;
                _for = camera;
                _height = height;
                Drawn++;
            }
            finally
            {
                foreach (var r in elsewhere) if (r != null) r.forceRenderingOff = false;
                GL.invertCulling = inside;
                Shader.SetGlobalFloat(Drawing, 0);
                QualitySettings.shadows = (ShadowQuality)shadows;
                QualitySettings.pixelLightCount = lights;
                _busy = false;
            }
        }

        private static void Prepare(int w, int h)
        {
            if (_eye == null)
            {
                _eye = new GameObject("Floor mirror") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Camera>();
                _eye.enabled = false;
            }
            if (_picture != null && _picture.IsCreated() && _picture.width == w && _picture.height == h) return;
            Free();
            _clean = new Material(Clean) { hideFlags = HideFlags.HideAndDontSave };
            _picture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                { name = "Floor mirror", useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            _drawn = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "Floor mirror, as drawn", filterMode = FilterMode.Point };
            _depth = new RenderTexture(w, h, 32, RenderTextureFormat.Depth) { name = "Floor mirror depth", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            _drawn.Create();
            _picture.Create();
            _depth.Create();
        }

        private static void Free()
        {
            foreach (var t in new[] { _drawn, _picture, _depth }) if (t != null) { t.Release(); Destroy(t); }
            _drawn = _picture = _depth = null;
            if (_clean != null) Destroy(_clean);
            _clean = null;
        }
    }
}
