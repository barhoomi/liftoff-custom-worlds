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
            foreach (var id in Ids(Layout))
            {
                Exception error = null;
                var load = Guard(LoadAsset(id), e => error = e);
                while (load.MoveNext()) yield return load.Current;
                if (error != null) Problems.Add(error.Message);
            }
            Physics.SyncTransforms();
        }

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
            Layout = next;
            var wanted = new HashSet<string>(Ids(next));
            foreach (var id in _assets.Keys.Where(id => !wanted.Contains(id)).ToArray())
            {
                Discard(_assets[id]);
                _assets.Remove(id);
                _read.Remove(id);
            }
            var problems = new List<string>();
            foreach (var id in wanted)
            {
                if (_assets.TryGetValue(id, out var asset)) { Place(id, asset); continue; }
                var load = Guard(LoadAsset(id), e => problems.Add(e.Message));
                while (load.MoveNext()) yield return load.Current;
            }
            if (problems.Count > 0) throw new InvalidDataException(string.Join("; ", problems));
        }

        /// <summary>Reads an asset and shows it in all its places. The old one stays until the new one is ready.</summary>
        private IEnumerator LoadAsset(string id)
        {
            _read[id] = LookAt(id);
            var path = ModelPath(id);
            var reading = Task.Run(() =>
            {
                if (!File.Exists(path)) throw new FileNotFoundException($"there is no asset {id} ({path})");
                var settings = File.Exists(SettingsPath(id)) ? JsonValue.Parse(File.ReadAllText(SettingsPath(id))) : null;
                return (file: GlbFile.Read(path), solid: settings == null || !settings.Has("solid") || settings["solid"].Bool);
            });
            while (!reading.IsCompleted) yield return null;
            var (file, solid) = reading.Result;
            var next = new Asset { Model = new Model() };
            var done = false;
            try
            {
                var build = next.Model.Build(file, name => file.Images[name], _world.Shaders);
                while (build.MoveNext()) yield return build.Current;
                if (solid)
                {
                    next.Solid = next.Model.Own(file.Collision.ToMesh(true));
                    var mesh = next.Solid.GetInstanceID();
                    var baking = Task.Run(() => Physics.BakeMesh(mesh, false));
                    while (!baking.IsCompleted) yield return null;
                    baking.Wait();
                }
                if (_assets.TryGetValue(id, out var old)) Discard(old);
                _assets[id] = next;
                Place(id, next);
                done = true;
            }
            finally { if (!done) next.Model.Destroy(); }
        }

        private void Place(string id, Asset asset)
        {
            foreach (var o in asset.Shown) _world.Remove(o);
            asset.Shown = Layout.Place.Where(p => p.Asset == id).Select(p =>
            {
                var t = _world.Child(id);
                t.SetPositionAndRotation(p.Position, Quaternion.Euler(p.Rotation));
                t.localScale = Vector3.one * p.Scale;
                asset.Model.Show(t);
                if (asset.Solid != null)
                {
                    var c = new GameObject("Collision").AddComponent<MeshCollider>();
                    c.transform.SetParent(t, false);
                    c.sharedMesh = asset.Solid;
                    _world.Add(c);
                }
                return t.gameObject;
            }).ToArray();
        }

        private void Discard(Asset asset)
        {
            foreach (var o in asset.Shown) _world.Remove(o);
            asset.Model.Destroy();
        }

        private void OnDestroy()
        {
            foreach (var asset in _assets.Values) asset.Model.Destroy();
            _assets.Clear();
        }
    }
}
