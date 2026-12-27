using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Puts the layout's assets in the map, and keeps looking at the files. When an asset or the layout is saved, only what
    /// changed is made again, in the running map. A file that can't be read leaves everything as it was.
    ///
    /// An asset is a folder in the assets folder: source/&lt;id&gt;.glb, and asset.json, of which only "solid" is read here.
    /// </summary>
    public sealed class LayoutView : MonoBehaviour
    {
        /// <summary>Seconds between looks at the files. A file counts once two looks in a row find it the same.</summary>
        private const float LookEvery = 0.5f;

        private sealed class Asset { public Model Model; public Mesh Solid; public GameObject[] Shown = Array.Empty<GameObject>(); }

        private WorldLoader _world;
        private MergedParts _merged;
        private FarLeaves _leaves;
        private readonly List<Part> _parts = new List<Part>();
        private bool _merging = true;

        /// <summary>For tests: how many surfaces are drawn together, and as how many.</summary>
        public (int Surfaces, int As) Merged => _merged == null ? (0, 0) : (_merged.Replaced, _merged.Surfaces);

        private readonly Dictionary<string, Asset> _assets = new Dictionary<string, Asset>();
        /// <summary>What each file looked like when it was last read, whether or not that worked.</summary>
        private Dictionary<string, string> _read = new Dictionary<string, string>();

        public Layout Layout { get; private set; } = Layout.Empty;
        public int Reloads { get; private set; }
        /// <summary>Problems found while the map loaded.</summary>
        public readonly List<string> Problems = new List<string>();

        internal void Initialize(WorldLoader world)
        {
            _world = world;
            _read[LayoutPath] = Look(LayoutPath);
            try { Layout = Layout.Read(world.Info.Folder); }
            catch (Exception e) { Problems.Add(e.Message); }
        }

        private string LayoutPath => Path.Combine(_world.Info.Folder, Layout.FileName);
        private string ModelPath(string id) => Path.Combine(_world.AssetsDir ?? "", id, "source", id + ".glb");
        private string SettingsPath(string id) => Path.Combine(_world.AssetsDir ?? "", id, "asset.json");
        private static IEnumerable<string> Ids(Layout layout) => layout.Place.Select(p => p.Asset).Distinct();
        private string LookAt(string id) => Look(ModelPath(id)) + Look(SettingsPath(id));

        private static string Look(string path)
        {
            try { var f = new FileInfo(path); return f.Exists ? f.LastWriteTimeUtc.Ticks + ":" + f.Length + ";" : "-;"; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return "?;"; }
        }

        internal IEnumerator LoadAll()
        {
            // Files are read ahead, and while one asset's collision is prepared the next one is built. They are placed in order.
            var preparing = new Queue<Ready>();
            var ahead = new Ahead<string, Read>(Ids(Layout), StartReading, id => { var f = new FileInfo(ModelPath(id)); return f.Exists ? f.Length : 0; }, 64L << 20);
            var more = true;
            while (more || preparing.Count > 0)
            {
                Exception error = null;
                if (more && (more = ahead.Next(out var id, out var reading)))
                {
                    var build = Guard(BuildAsset(id, reading, preparing.Enqueue), e => error = e);
                    while (build.MoveNext()) yield return build.Current;
                    if (error != null) Problems.Add(error.Message);
                }
                while (preparing.Count > 0 && (preparing.Peek().Baking.IsCompleted || !more || preparing.Count > 8))
                {
                    error = null;
                    var finish = Guard(Finish(preparing.Dequeue()), e => error = e);
                    while (finish.MoveNext()) yield return finish.Current;
                    if (error != null) Problems.Add(error.Message);
                }
            }
            Physics.SyncTransforms();
            _merged = new MergedParts(_world.Child("Merged"), _world.Shaders, _world.Info.Bounds, Array.ConvertAll(_world.Info.reflections, r => r.Bounds));
            var merge = _merged.Build(_parts);
            while (merge.MoveNext()) yield return merge.Current;
            // What changes from now on is shown on its own, so the numbers have done their work.
            _merging = false;
            _parts.Clear();
        }

        private void Update()
        {
            if (Time.frameCount % 8 != 0) return;
            var all = _world.Reflections == null || _world.Reflections.Busy;
            _merged?.Look(all);
            _leaves?.Look(all);
        }

        internal void Know(MeshRenderer[] all) => _leaves = new FarLeaves(all, _world.Shaders);

        /// <summary>Starts looking for changes. Separate from loading, so that nothing changes before the map is in use.</summary>
        public void Watch() => StartCoroutine(Watching());

        private IEnumerator Watching()
        {
            Dictionary<string, string> before = null;
            while (true)
            {
                yield return new WaitForSecondsRealtime(LookEvery);
                var ids = Ids(Layout).ToArray();
                var looking = Task.Run(() =>
                {
                    var seen = ids.ToDictionary(id => id, LookAt);
                    seen[LayoutPath] = Look(LayoutPath);
                    return seen;
                });
                while (!looking.IsCompleted) yield return null;
                if (looking.IsFaulted) continue;
                var now = looking.Result;
                foreach (var pair in now.ToArray())
                {
                    if (_read.TryGetValue(pair.Key, out var read) && read == pair.Value) continue;
                    if (before == null || !before.TryGetValue(pair.Key, out var was) || was != pair.Value) continue;  // Perhaps still being written.
                    var isLayout = pair.Key == LayoutPath;
                    Exception error = null;
                    var change = Guard(isLayout ? ChangeLayout(pair.Value) : LoadAsset(pair.Key), e => error = e);
                    while (change.MoveNext()) yield return change.Current;
                    Reloads++;
                    _world.KnowRooms();
                    if (error == null && _world.Reflections != null) _world.Reflections.Refresh();
                    var name = isLayout ? "Layout" : pair.Key;
                    _world.Changed?.Invoke(error == null ? $"{name} updated" : $"{name} not updated: {error.Message}", error == null);
                }
                before = now;
            }
        }

        private static IEnumerator Guard(IEnumerator steps, Action<Exception> failed)
        {
            while (true)
            {
                try { if (!steps.MoveNext()) yield break; }
                catch (Exception e) { failed(e is AggregateException a && a.InnerException != null ? a.InnerException : e); yield break; }
                yield return steps.Current;
            }
        }

        private IEnumerator ChangeLayout(string look)
        {
            _read[LayoutPath] = look;
            var reading = Task.Run(() => Layout.Read(_world.Info.Folder));
            while (!reading.IsCompleted) yield return null;
            var next = reading.Result;
            var hideChanged = next.HideKey != Layout.HideKey;
            if (hideChanged)
            {
                var scan = _world.BuildScan(next.Hide);
                while (scan.MoveNext()) yield return scan.Current;
            }
            var before = Layout;
            Layout = next;
            var wanted = new HashSet<string>(Ids(next));
            foreach (var id in _assets.Keys.Where(id => !wanted.Contains(id)).ToArray())
            {
                Discard(id, _assets[id]);
                _assets.Remove(id);
                _read.Remove(id);
            }
            var problems = new List<string>();
            foreach (var id in wanted)
            {
                if (_assets.TryGetValue(id, out var asset)) { if (!SamePlaces(before, next, id)) Place(id, asset); continue; }
                var load = Guard(LoadAsset(id), e => problems.Add(e.Message));
                while (load.MoveNext()) yield return load.Current;
            }
            if (problems.Count > 0) throw new InvalidDataException(string.Join("; ", problems));
        }

        /// <summary>Reads an asset and shows it in all its places. The old one stays until the new one is ready.</summary>
        private IEnumerator LoadAsset(string id)
        {
            Ready ready = null;
            var build = BuildAsset(id, StartReading(id), r => ready = r);
            while (build.MoveNext()) yield return build.Current;
            var finish = Finish(ready);
            while (finish.MoveNext()) yield return finish.Current;
        }

        private sealed class Read { public MeshFile File; public bool Solid; }
        /// <summary>An asset with everything made, whose collision is still being prepared on another thread.</summary>
        private sealed class Ready { public string Id; public Asset Asset; public Task Baking; }

        private Task<Read> StartReading(string id)
        {
            _read[id] = LookAt(id);
            var path = ModelPath(id);
            return Task.Run(() =>
            {
                if (!File.Exists(path)) throw new FileNotFoundException($"there is no asset {id} ({path})");
                var settings = File.Exists(SettingsPath(id)) ? JsonValue.Parse(File.ReadAllText(SettingsPath(id))) : null;
                return new Read { File = GlbFile.Read(path), Solid = settings == null || !settings.Has("solid") || settings["solid"].Bool };
            });
        }

        private IEnumerator BuildAsset(string id, Task<Read> reading, Action<Ready> ready)
        {
            while (!reading.IsCompleted) yield return null;
            var file = reading.Result.File;
            var next = new Asset { Model = new Model() };
            var done = false;
            try
            {
                var build = next.Model.Build(file, name => file.Images[name], _world.Shaders);
                while (build.MoveNext()) yield return build.Current;
                Task baking = Task.CompletedTask;
                if (reading.Result.Solid)
                {
                    next.Solid = next.Model.Own(file.Collision.ToMesh(true));
                    var mesh = next.Solid.GetInstanceID();
                    baking = Task.Run(() => Physics.BakeMesh(mesh, false));
                }
                ready(new Ready { Id = id, Asset = next, Baking = baking });
                done = true;
            }
            finally { if (!done) next.Model.Destroy(); }
        }

        private IEnumerator Finish(Ready ready)
        {
            var (id, next, done) = (ready.Id, ready.Asset, false);
            try
            {
                while (!ready.Baking.IsCompleted) yield return null;
                ready.Baking.Wait();
                if (_assets.TryGetValue(id, out var old)) Discard(id, old);
                _assets[id] = next;
                Place(id, next);
                done = true;
            }
            finally { if (!done) next.Model.Destroy(); }
        }

        private static bool SamePlaces(Layout a, Layout b, string id)
        {
            string Places(Layout l) => string.Join(";", l.Place.Where(p => p.Asset == id).Select(p => FormattableString.Invariant($"{p.Position:R} {p.Rotation:R} {p.Scale:R}")));
            return Places(a) == Places(b);
        }

        private void Place(string id, Asset asset)
        {
            _merged?.Split(id);
            foreach (var o in asset.Shown) _world.Remove(o);
            asset.Shown = Layout.Place.Where(p => p.Asset == id).Select(p =>
            {
                var t = _world.Child(id);
                t.SetPositionAndRotation(p.Position, Quaternion.Euler(p.Rotation));
                t.localScale = Vector3.one * p.Scale;
                asset.Model.Show(t, _merging ? _parts : null);
                if (asset.Solid != null)
                {
                    var c = new GameObject("Collision").AddComponent<MeshCollider>();
                    c.transform.SetParent(t, false);
                    c.sharedMesh = asset.Solid;
                    _world.Add(c);
                }
                return t.gameObject;
            }).ToArray();
            asset.Model.Forget();
        }

        private void Discard(string id, Asset asset)
        {
            _merged?.Split(id);
            foreach (var o in asset.Shown) _world.Remove(o);
            asset.Model.Destroy();
        }

        private void OnDestroy()
        {
            foreach (var asset in _assets.Values) asset.Model.Destroy();
            _merged?.Destroy();
            _assets.Clear();
        }
    }
}
