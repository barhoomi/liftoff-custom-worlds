using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Builds a map under one GameObject. Files are read and colliders prepared on other threads; only what Unity allows
    /// nowhere else runs on the main thread. Knows nothing of Liftoff, so unity/ can test it without the game.
    /// </summary>
    public sealed class WorldLoader
    {
        private const float ShellThickness = 5, PatchThickness = 0.5f;

        public readonly WorldInfo Info;
        public GameObject Root { get; private set; }
        public readonly List<Collider> Colliders = new List<Collider>();
        public SplatCloud Splats { get; private set; }
        public Exception Error { get; private set; }
        public bool Done { get; private set; }

        /// <summary>Where assets are: a folder per asset id. Null when there are none.</summary>
        public readonly string AssetsDir;
        /// <summary>Called for every collider made after it is set, also when the layout or an asset changes later.</summary>
        public Action<Collider> ColliderAdded;
        /// <summary>Called when an asset or the layout has been loaded again, or couldn't be: message, whether it worked.</summary>
        public Action<string, bool> Changed;
        public LayoutView Assets { get; private set; }
        public Reflections Reflections { get; private set; }
        public WorldSky Sky { get; private set; }
        public float ResortDistance { get => _resortDistance; set { _resortDistance = value; if (Splats != null) Splats.ResortDistance = value; } }

        internal readonly WorldShaders Shaders;
        private float _resortDistance = 0.05f;
        private GameObject _scan;
        private readonly Model _model = new Model();

        public WorldLoader(WorldInfo info, WorldShaders shaders, string assetsDir = null) { Info = info; Shaders = shaders; AssetsDir = assetsDir; FloorMirror.Clean = shaders.MirrorClean; }

        /// <summary>
        /// What a step of loading yields when it could go on at once; null means it waits for something. While a map loads, many such
        /// steps share a frame. In a running map (live reload) Unity treats it like null, so there each one waits for the next frame.
        /// </summary>
        internal static readonly object MayGoOn = new object();
        /// <summary>How long loading may keep a frame, in milliseconds: the loading screen still moves, and little time goes to drawing it.</summary>
        private const int FrameShare = 40;

        /// <summary>Run as a coroutine, or by calling MoveNext until it ends. Never throws: look at Error afterwards.</summary>
        public IEnumerator Load()
        {
            var steps = Steps();
            var frame = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try { if (!steps.MoveNext()) break; }
                catch (Exception e) { Error = e is AggregateException a && a.InnerException != null ? a.InnerException : e; break; }
                if (steps.Current == MayGoOn && frame.ElapsedMilliseconds < FrameShare) continue;
                yield return null;
                frame.Restart();
            }
            if (Error != null) Destroy();
            Done = true;
        }

        public void Destroy()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root);
            Root = null;
            _model.Destroy();
            Colliders.Clear();
        }

        /// <summary>The spawn point, put on the surface below it: scans rarely have their floor at exactly 0.</summary>
        public Vector3 GroundedSpawn()
        {
            Physics.SyncTransforms();
            var ray = new Ray(Info.SpawnPosition + Vector3.up, Vector3.down);
            var best = 4f;
            foreach (var c in Colliders)
                if (c.Raycast(ray, out var hit, best)) best = hit.distance;
            return best < 4 ? ray.GetPoint(best) : Info.SpawnPosition;
        }

        private IEnumerator Steps()
        {
            Root = new GameObject("CustomWorld " + Info.id);
            foreach (var v in Info.visuals)
                if (v.type != "splats" && v.type != "mesh") throw new InvalidDataException($"unknown visual type '{v.type}'; the map may need a newer mod");
            Assets = Root.AddComponent<LayoutView>();
            Assets.Initialize(this);
            var scan = BuildScan(Assets.Layout.Hide);
            while (scan.MoveNext()) yield return scan.Current;
            foreach (var v in Info.visuals)
            {
                if (v.type != "mesh") continue;
                var reading = Task.Run(() => MeshFile.Read(Info.PathOf(v.file)));
                while (!reading.IsCompleted) yield return null;
                var build = _model.Build(reading.Result, name => File.ReadAllBytes(Info.PathOf(name)), Shaders);
                while (build.MoveNext()) yield return build.Current;
                _model.Show(Child("Model"));
            }
            var assets = Assets.LoadAll();
            while (assets.MoveNext()) yield return assets.Current;
            Sky = Root.AddComponent<WorldSky>();
            var sky = Sky.Load(Info, Shaders);
            while (sky.MoveNext()) yield return sky.Current;
            Reflections = Reflections.Create(Root.transform, Info);
            KnowRooms();
        }

        /// <summary>Tells the floors' mirrors what stands where, and which leaves there are. Called again when something changes.</summary>
        internal void KnowRooms()
        {
            var all = Root.GetComponentsInChildren<MeshRenderer>();
            FloorMirror.Set(Array.ConvertAll(Info.reflections, r => r.Bounds), all);
            Assets.Know(all);
        }

        /// <summary>
        /// Everything fixed in the map's files: what it collides with, and its splats. Called again when the layout hides other
        /// parts; the old ones stay until the new ones are ready.
        /// </summary>
        internal IEnumerator BuildScan(Layout.Box[] hide)
        {
            var collision = Task.Run(() =>
            {
                var file = MeshFile.Read(Info.PathOf(Info.collision));
                foreach (var p in file.Primitives) foreach (var h in hide) Cut(p, h);
                return file;
            });
            var clouds = new List<Task<(Splat[], Vector3[])>>();
            foreach (var v in Info.visuals)
            {
                if (v.type != "splats") continue;
                var path = Info.PathOf(v.file);
                clouds.Add(Task.Run(() =>
                {
                    var s = Cut(SplatFile.Read(path), hide);
                    var p = new Vector3[s.Length];
                    for (var i = 0; i < p.Length; i++) p[i] = s[i].Position;
                    return (s, p);
                }));
            }

            while (!collision.IsCompleted) yield return null;
            var meshes = new List<Mesh>();
            foreach (var p in collision.Result.Primitives) if (p.Indices.Length > 0) meshes.Add(p.ToMesh(true));
            var ids = meshes.ConvertAll(m => m.GetInstanceID());
            var baking = Task.Run(() => Parallel.ForEach(ids, id => Physics.BakeMesh(id, false)));
            while (!baking.IsCompleted) yield return null;
            baking.Wait();
            var old = _scan;
            var oldSplats = Splats;
            var scan = _scan = Child("Scan").gameObject;
            foreach (var m in meshes)
            {
                var c = Part(m.name).AddComponent<MeshCollider>();
                c.sharedMesh = m;
                Add(c);
            }
            if (Info.closed) AddShell();
            foreach (var h in hide)
            {
                if (!h.Ground) continue;
                var box = Part("Ground").AddComponent<BoxCollider>();
                box.transform.SetPositionAndRotation(h.Center + Vector3.down * (h.Half.y + PatchThickness / 2), Quaternion.Euler(0, h.Yaw, 0));
                box.size = new Vector3(h.Half.x * 2, PatchThickness, h.Half.z * 2);
                Add(box);
            }
            yield return null;

            foreach (var task in clouds)
            {
                while (!task.IsCompleted) yield return null;
                var (splats, positions) = task.Result;
                if (splats.Length == 0) continue;
                Splats = Part("Splats").AddComponent<SplatCloud>();
                Splats.ResortDistance = _resortDistance;
                Splats.Initialize(splats, positions, Info.Bounds, Shaders.Splats);
                yield return null;
            }
            if (old == null) yield break;
            // The new splats show once they have been sorted.
            for (var i = 0; i < 120 && Splats != oldSplats && !Splats.Drawable; i++) yield return null;
            foreach (var c in old.GetComponentsInChildren<MeshCollider>()) UnityEngine.Object.Destroy(c.sharedMesh);
            Remove(old);

            GameObject Part(string name)
            {
                var part = new GameObject(name);
                part.transform.SetParent(scan.transform, false);
                return part;
            }

            void AddShell()
            {
                // Thick walls just outside an indoor map: its own walls can be thin enough to pass through at speed.
                var b = Info.Bounds;
                for (var axis = 0; axis < 3; axis++)
                    for (var side = -1; side <= 1; side += 2)
                    {
                        Vector3 size = b.size + Vector3.one * (ShellThickness * 2), center = b.center;
                        size[axis] = ShellThickness;
                        center[axis] += side * (b.extents[axis] + ShellThickness / 2);
                        var box = Part("Shell").AddComponent<BoxCollider>();
                        box.center = center;
                        box.size = size;
                        Add(box);
                    }
            }
        }

        private static bool Hidden(Vector3 p, Layout.Box[] hide)
        {
            foreach (var h in hide) if (h.Contains(p)) return true;
            return false;
        }

        private static Splat[] Cut(Splat[] splats, Layout.Box[] hide) => hide.Length == 0 ? splats : Array.FindAll(splats, s => !Hidden(s.Position, hide));

        /// <summary>Takes what is inside a hidden box out of a collision mesh, cutting triangles that are partly inside.</summary>
        private static void Cut(MeshFile.Primitive p, Layout.Box box)
        {
            var positions = new List<Vector3>(p.Positions);
            var kept = new List<int>(p.Indices.Length);
            var local = Array.ConvertAll(p.Positions, box.ToLocal);
            for (var i = 0; i < p.Indices.Length; i += 3)
            {
                int a = p.Indices[i], b = p.Indices[i + 1], c = p.Indices[i + 2];
                Vector3 low = Vector3.Min(local[a], Vector3.Min(local[b], local[c])), high = Vector3.Max(local[a], Vector3.Max(local[b], local[c]));
                if (low.x >= box.Half.x || low.y >= box.Half.y || low.z >= box.Half.z || high.x <= -box.Half.x || high.y <= -box.Half.y || high.z <= -box.Half.z)
                {
                    kept.Add(a); kept.Add(b); kept.Add(c);
                    continue;
                }
                // Side by side of the box: what is beyond it stays, the rest goes on to the next side. What is left at the end is inside.
                var rest = new List<Vector3> { local[a], local[b], local[c] };
                for (var side = 0; side < 6 && rest.Count >= 3; side++)
                {
                    int axis = side / 2, sign = side % 2 * 2 - 1;
                    var beyond = new List<Vector3>();
                    var within = new List<Vector3>();
                    for (var j = 0; j < rest.Count; j++)
                    {
                        Vector3 from = rest[j], to = rest[(j + 1) % rest.Count];
                        float x = from[axis] * sign - box.Half[axis], y = to[axis] * sign - box.Half[axis];
                        if (x >= 0) beyond.Add(from);
                        if (x <= 0) within.Add(from);
                        if (x * y >= 0) continue;
                        var cut = Vector3.Lerp(from, to, x / (x - y));
                        beyond.Add(cut);
                        within.Add(cut);
                    }
                    for (var j = 1; j + 1 < beyond.Count; j++)
                    {
                        if (Vector3.Cross(beyond[j] - beyond[0], beyond[j + 1] - beyond[0]).sqrMagnitude < 1e-12f) continue;
                        foreach (var v in new[] { beyond[0], beyond[j], beyond[j + 1] }) { kept.Add(positions.Count); positions.Add(box.ToWorld(v)); }
                    }
                    rest = within;
                }
            }
            p.Positions = positions.ToArray();
            p.Indices = kept.ToArray();
        }

        internal void Add(Collider c)
        {
            Colliders.Add(c);
            ColliderAdded?.Invoke(c);
        }

        /// <summary>Destroys an object and forgets its colliders.</summary>
        internal void Remove(GameObject o)
        {
            Colliders.RemoveAll(c => c == null || c.transform.IsChildOf(o.transform));
            o.SetActive(false);  // Destroy waits for the end of the frame.
            UnityEngine.Object.Destroy(o);
        }

        internal Transform Child(string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(Root.transform, false);
            return t;
        }
    }
}
