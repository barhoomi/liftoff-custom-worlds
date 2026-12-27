using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CustomWorlds;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Loads a map with the mod's own code outside the game and checks it. Compiled apart from the player, which loads it while
/// running, because that is how the game gets a mod: test.x86_64 -map DIR -shaders FILE -out DIR.
/// Writes result.json and pictures. tools/test-world.sh runs it and reads the result.
/// </summary>
public sealed class WorldTest : MonoBehaviour
{
    private sealed class Check { public string name, detail; public bool ok; }
    private sealed class Result
    {
        public bool ok;
        public string gpu, api;
        public float loadSeconds, longestLoadFrameMs, frameMs, frameMs99;
        public int sortMs, sorts, width, height;
        public List<Check> checks = new List<Check>();
    }

    private readonly Result _result = new Result();
    private string _out;
    private Camera _camera;

    private static string Arg(string name)
    {
        var a = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(a, name);
        return i < 0 ? null : a[i + 1];
    }

    private IEnumerator Start()
    {
        _out = Arg("-out");
        Application.logMessageReceived += (text, _, type) => { if (type == LogType.Exception || type == LogType.Error) Add("no errors logged", false, text); };
        var run = Run();
        while (true)
        {
            try { if (!run.MoveNext()) break; }
            catch (Exception e) { Add("test ran to its end", false, e.ToString()); break; }
            yield return run.Current;
        }
        _result.ok = _result.checks.Count > 0 && _result.checks.All(c => c.ok);
        File.WriteAllText(Path.Combine(_out, "result.json"), ToJson());
        Application.Quit(_result.ok ? 0 : 1);
    }

    private string ToJson()
    {
        string Q(string t) => "\"" + t.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
        string N(float f) => f.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        var r = _result;
        return $"{{\n  \"ok\": {(r.ok ? "true" : "false")}, \"gpu\": {Q(r.gpu ?? "")}, \"api\": {Q(r.api ?? "")}, \"width\": {r.width}, \"height\": {r.height},\n"
            + $"  \"loadSeconds\": {N(r.loadSeconds)}, \"longestLoadFrameMs\": {N(r.longestLoadFrameMs)}, \"frameMs\": {N(r.frameMs)}, \"frameMs99\": {N(r.frameMs99)}, "
            + $"\"sortMs\": {r.sortMs}, \"sorts\": {r.sorts},\n  \"checks\": [\n"
            + string.Join(",\n", r.checks.Select(c => $"    {{\"ok\": {(c.ok ? "true" : "false")}, \"name\": {Q(c.name)}, \"detail\": {Q(c.detail)}}}")) + "\n  ]\n}";
    }

    private void Add(string name, bool ok, string detail = "") => _result.checks.Add(new Check { name = name, ok = ok, detail = detail });

    private IEnumerator Run()
    {
        QualitySettings.vSyncCount = 0;
        if (System.Environment.GetEnvironmentVariable("LOWEST") == "1")
        {
            QualitySettings.pixelLightCount = 0;
            QualitySettings.shadows = UnityEngine.ShadowQuality.Disable;
            QualitySettings.globalTextureMipmapLimit = 1;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
            QualitySettings.antiAliasing = 0;
            QualitySettings.realtimeReflectionProbes = false;
            QualitySettings.lodBias = 0.3f;
            QualitySettings.maximumLODLevel = 1;
        }
        Application.targetFrameRate = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);    // As the game does. Uncapped, a laptop throttles.
        Time.fixedDeltaTime = 0.01f;
        _result.gpu = SystemInfo.graphicsDeviceName;
        _result.api = SystemInfo.graphicsDeviceType.ToString();
        _result.width = Screen.width;
        _result.height = Screen.height;

        var info = WorldInfo.Read(Arg("-map"));
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = WorldInfo.Color(info.light.ambient);
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = info.light.sun;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(info.light.sunPitch, info.light.sunYaw, 0);
        _camera = new GameObject("Camera").AddComponent<Camera>();
        _camera.tag = "MainCamera";
        _camera.nearClipPlane = 0.01f;      // As the game's flight camera.
        _camera.farClipPlane = 2000;
        _camera.fieldOfView = 90;
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = WorldInfo.Color(info.light.background);

        var shaders = WorldShaders.FromBundle(AssetBundle.LoadFromFile(Arg("-shaders")));
        if (Environment.GetEnvironmentVariable("DETAIL") is string detail && detail != "") MapDetail.Use(int.Parse(detail), true);
        MergedParts.Enabled = Environment.GetEnvironmentVariable("MERGE") != "0";
        if (Environment.GetEnvironmentVariable("LEAVES") is string leaves && leaves != "") FarLeaves.Reach = float.Parse(leaves);
        if (Environment.GetEnvironmentVariable("WIDE") is string wide && wide != "") (MergedParts.Light, MergedParts.Wide) = (int.Parse(wide.Split(',')[0]), float.Parse(wide.Split(',')[1]));
        var loader = new WorldLoader(info, shaders, Arg("-assets"));
        var load = loader.Load();
        var started = Time.realtimeSinceStartup;
        var last = started;
        while (load.MoveNext())
        {
            _result.longestLoadFrameMs = Mathf.Max(_result.longestLoadFrameMs, (Time.realtimeSinceStartup - last) * 1000);
            yield return load.Current;
            last = Time.realtimeSinceStartup;
        }
        _result.loadSeconds = Time.realtimeSinceStartup - started;
        Add("map loads", loader.Error == null, loader.Error?.ToString() ?? "");
        if (loader.Error != null) yield break;

        var splatFile = info.visuals.FirstOrDefault(v => v.type == "splats");
        Add("everything in the files is there", loader.Colliders.Count > (info.closed ? 6 : 0)
            && (splatFile == null ? loader.Root.GetComponentsInChildren<MeshRenderer>().Length > 0 : loader.Splats != null && loader.Splats.Count == splatFile.count - Hidden(info, loader)),
            $"{loader.Colliders.Count} colliders, {(loader.Splats != null ? loader.Splats.Count : 0)} splats");
        var spawn = loader.GroundedSpawn();
        Add("spawn has ground under it", (spawn - info.SpawnPosition).magnitude < 2 && UnityEngine.Physics.Raycast(spawn + Vector3.up * 0.2f, Vector3.down, 0.3f), spawn.ToString("F3"));

        loader.Sky.Show();
        if (loader.Sky.HasSky) _camera.clearFlags = CameraClearFlags.Skybox;
        Add("the sky is there when the map has one", loader.Sky.HasSky == (info.sky != null) && RenderSettings.fog == (info.fog != null));

        loader.Reflections.Refresh();
        for (var i = 0; i < 60 * loader.Reflections.Probes.Length; i++) yield return null;   // They are taken one after another.
        Add("shiny things reflect the map", loader.Reflections.Probes.All(p => p.texture != null), $"{loader.Reflections.Probes.Length} pictures");

        if (!MergedParts.Enabled) FloorMirror.Set(null, null);
        Add("the layout has no problems", loader.Assets.Problems.Count == 0, string.Join("; ", loader.Assets.Problems));
        if (Arg("-shots") != null)
        {
            // Only pictures, for judging looks: "name,x,y,z,target x,y,z,field of view" with ; between them.
            foreach (var shot in Arg("-shots").Split(';'))
            {
                var parts = shot.Split(',');
                var n = parts.Skip(1).Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var from = new Vector3(n[0], n[1], n[2]);
                if (parts[0] == "panorama")
                {
                    var round = Panorama(from, n[3]);
                    while (round.MoveNext()) yield return round.Current;
                    continue;
                }
                if (parts[0] == "effects")
                {
                    var effects = CheckEffects(n);
                    while (effects.MoveNext()) yield return effects.Current;
                    continue;
                }
                if (parts[0].StartsWith("broken"))
                {
                    var broken = CheckBroken(loader, parts[0], from, new Vector3(n[3], n[4], n[5]), n[6]);
                    while (broken.MoveNext()) yield return broken.Current;
                    continue;
                }
                if (parts[0].StartsWith("flight"))
                {
                    var flight = Flight(parts[0], n);
                    while (flight.MoveNext()) yield return flight.Current;
                    continue;
                }
                _camera.fieldOfView = n[6];
                if (parts[0] == "speed" || parts[0] == "groups")
                {
                    var cost = Cost(loader, from, Quaternion.LookRotation(new Vector3(n[3], n[4], n[5]) - from), parts[0] == "groups");
                    while (cost.MoveNext()) yield return cost.Current;
                    continue;
                }
                var picture = Picture(parts[0], from, Quaternion.LookRotation(new Vector3(n[3], n[4], n[5]) - from));
                while (picture.MoveNext()) yield return picture.Current;
            }
            yield break;
        }
        CheckLayout(loader);
        if (info.sky?.file == "test.sky")
        {
            var sky = CheckSky(spawn + Vector3.up * 1.7f);
            while (sky.MoveNext()) yield return sky.Current;
        }
        var flights = Fall(info, loader, spawn);
        while (flights.MoveNext()) yield return flights.Current;
        CheckWalls(info, loader);
        // When a layout has replaced nearly the whole scan, only loose specks are left, and those never had collision.
        if (loader.Splats != null && loader.Splats.Count > splatFile.count * 0.1f) CheckAlignment(info);

        // A post standing in the map: it must hide what's behind it and be hidden by what's in front.
        var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(post.GetComponent<Collider>());
        post.GetComponent<Renderer>().material = new Material(shaders.Opaque) { color = Color.magenta };
        post.transform.localScale = new Vector3(0.3f, 1, 0.3f);
        post.transform.position = spawn + info.SpawnRotation * new Vector3(0.8f, 1, 3);

        var b = info.Bounds;
        var forward = info.SpawnRotation * Vector3.forward;
        var views = new (string, Vector3, Quaternion)[]
        {
            ("spawn", spawn + Vector3.up * 0.1f, info.SpawnRotation),
            ("asset", AssetView(loader, 1, out var turn), turn),
            ("asset-near", AssetView(loader, 0.45f, out turn), turn),
            ("eye", spawn + Vector3.up * 1.7f, info.SpawnRotation),
            ("back", b.center + forward * (b.extents.z * 0.8f), Quaternion.LookRotation(-forward)),
            ("down", new Vector3(b.center.x, b.max.y - Mathf.Min(1.5f, b.size.y * 0.2f), b.center.z), Quaternion.LookRotation(Vector3.down, forward)),
        };
        foreach (var (name, position, rotation) in views)
        {
            var picture = Picture(name, position, rotation);
            while (picture.MoveNext()) yield return picture.Current;
        }

        foreach (var film in loader.Root.GetComponentsInChildren<Film>().Where(f => f.GetComponent<MeshRenderer>().sharedMaterial.name == "film").Take(1))
        {
            var check = CheckFilm(film);
            while (check.MoveNext()) yield return check.Current;
        }

        if (loader.Splats != null)
        {
            // These checks compare pictures taken moments apart, and a film changes in between.
            var screens = loader.Root.GetComponentsInChildren<Film>().Select(f => f.GetComponent<MeshRenderer>()).ToArray();
            foreach (var screen in screens) screen.enabled = false;
            var late = LateOrder(loader.Splats, b);
            while (late.MoveNext()) yield return late.Current;
            // The game's scene has more cameras than the one you look through.
            var other = new GameObject("Other camera").AddComponent<Camera>();
            other.depth = -1;
            other.transform.position = b.center + new Vector3(0, 0, b.extents.z * 0.9f);
            foreach (var speed in new[] { 0f, 8f })
            {
                var live = InFlight(loader.Splats, b, speed);
                while (live.MoveNext()) yield return live.Current;
            }
            Destroy(other.gameObject);
            foreach (var screen in screens) screen.enabled = true;
        }

        if (Arg("-variant") != null && loader.Assets.Layout.Place.Length > 0)
        {
            var live = LiveReload(info, loader, Arg("-variant"));
            while (live.MoveNext()) yield return live.Current;
        }

        var mirrors = CheckMirror(loader);
        while (mirrors.MoveNext()) yield return mirrors.Current;

        // Fly laps for six seconds, turning fast, and time the frames.
        var frames = new List<float>();
        var begin = Time.realtimeSinceStartup;
        var sortsBefore = loader.Splats != null ? loader.Splats.Sorts : 0;
        for (var i = 0; Time.realtimeSinceStartup - begin < 6; i++)
        {
            var t = (Time.realtimeSinceStartup - begin) / 6 * Mathf.PI * 2;
            _camera.transform.position = b.center + new Vector3(Mathf.Cos(t) * b.extents.x * 0.6f, -b.extents.y * 0.5f, Mathf.Sin(t) * b.extents.z * 0.6f);
            _camera.transform.rotation = Quaternion.Euler(0, -t * Mathf.Rad2Deg * 2, 20);
            yield return null;
            if (i > 10) frames.Add(Time.unscaledDeltaTime * 1000);
        }
        frames.Sort();
        _result.frameMs = frames.Average();
        _result.frameMs99 = frames[(int)(frames.Count * 0.99f)];
        CheckQuality();
        if (loader.Splats == null)
        {
            var pictures = Pictures.Count;
            loader.Destroy();
            yield return null;
            yield return null;
            Add("pictures are freed with the map", Pictures.Count == 0, $"{pictures} different ones were loaded, {Pictures.Count} left");
            yield break;
        }
        _result.sortMs = loader.Splats.LastSortMilliseconds;
        _result.sorts = loader.Splats.Sorts - sortsBefore;
        Add("sorting keeps up", _result.sorts > 20, $"{_result.sorts} sorts in 6 s, last {_result.sortMs} ms");
    }

    /// <summary>The detail of a map goes with the quality preset, at once, as in mod/Plugin.cs, and stays when the player has chosen one.</summary>
    private void CheckQuality()
    {
        var choice = LiftoffModKit.GraphicsChoice.Automatic;
        var before = QualitySettings.GetQualityLevel();
        var seen = new List<string>();
        void Use() => MapDetail.Use((int)LiftoffModKit.GraphicsQuality.Resolve(choice), true);
        using (LiftoffModKit.GraphicsQuality.OnChanged(Use))
        {
            QualitySettings.SetQualityLevel(5, true);
            for (var i = 0; i < 6; i++) { QualitySettings.SetQualityLevel(i, true); seen.Add($"{MapDetail.Level}:{Shader.GetGlobalFloat("_FrostedPoints")}:{(FloorMirror.Detail > 0 ? "mirror" : "none")}"); }
            choice = LiftoffModKit.GraphicsChoice.Medium;
            QualitySettings.SetQualityLevel(0, true);
            seen.Add($"{MapDetail.Level}");
        }
        choice = LiftoffModKit.GraphicsChoice.High;
        QualitySettings.SetQualityLevel(5, true);
        seen.Add($"{MapDetail.Level}");     // Nobody listens any more.
        QualitySettings.SetQualityLevel(before, true);
        MapDetail.Use(2, true);
        var all = string.Join(" ", seen);
        Add("the detail follows the quality preset", all == "0:8:none 0:8:none 1:16:mirror 1:16:mirror 2:32:mirror 2:32:mirror 1 1", all);
    }

    /// <summary>What a frame costs from here, at the size of a real screen but not shown: a hidden screen takes longer to copy a picture
    /// than the card to draw it. "speed" compares with and without the mirror; "groups" also leaves out one kind of thing at a time.
    /// The middle of several short rounds in turn, because other programs use the computer too.</summary>
    private IEnumerator Cost(WorldLoader loader, Vector3 from, Quaternion turn, bool groups)
    {
        _camera.transform.SetPositionAndRotation(from, turn);
        if (Environment.GetEnvironmentVariable("EFFECTS") == "1")
        {
            _camera.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            _camera.allowHDR = _camera.allowMSAA = false;
            AddGameEffects();
        }
        for (var f = 0; f < 20; f++) yield return null;     // What is far away goes a little later.
        var all = loader.Root.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
        var far = all.Select(r => r.forceRenderingOff).ToArray();
        string Asset(Renderer r) { var t = r.transform; while (t.parent != null && t.parent != loader.Root.transform) t = t.parent; return t.name; }
        string Kind(Renderer r) => r.sharedMaterial.shader.name.Replace("CustomWorlds/World", "");
        var outside = new HashSet<Renderer>(all.Where(r => Asset(r).StartsWith("surroundings-") || Asset(r).StartsWith("site-")));
        var cases = new List<(string name, Func<Renderer, bool> hide, float mirror)> { ("all", _ => false, FloorMirror.Detail), ("no mirror", _ => false, 0) };
        if (!groups) cases.AddRange(new (string, Func<Renderer, bool>, float)[] { ("low detail", _ => false, 0), ("medium detail", _ => false, 0), ("high detail", _ => false, 0), ("nothing", _ => true, 0) });
        if (groups)
            cases.AddRange(new (string, Func<Renderer, bool>, float)[]
            {
                ("no outside", r => outside.Contains(r), 0), ("no inside", r => !outside.Contains(r), 0), ("no small things (3 m)", r => r.bounds.size.magnitude < 3, 0),
                ("no frosted glass", r => Kind(r) == "Frosted", 0), ("no clear glass", r => Kind(r) == "Transparent", 0), ("empty mirror", _ => false, FloorMirror.Detail), ("no leaves", r => Kind(r) == "Cutout", 0), ("nothing", _ => true, 0), ("no colliders", _ => false, 0),
            });
        var usual = (FloorMirror.Detail, Application.targetFrameRate);
        var detail = MapDetail.Level;
        Application.targetFrameRate = -1;
        var size = new RenderTexture(2560, 1600, 24);
        _camera.targetTexture = size;
        // A graphics card with little to do slows down, and then less work takes as long as before. This keeps it busy; "nothing" is what it costs.
        var load = new[] { new RenderTexture(2560, 1600, 0, RenderTextureFormat.ARGBHalf), new RenderTexture(2560, 1600, 0, RenderTextureFormat.ARGBHalf) };
        void Load() { for (var i = 0; i < 60; i++) Graphics.Blit(load[i % 2], load[1 - i % 2]); }
        var counters = new[] { "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count" }.Select(c => Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, c)).ToArray();
        var took = cases.Select(_ => new[] { new List<double>(), new List<double>(), new List<double>(), new List<double>() }).ToArray();
        var counts = new long[cases.Count][];
        var one = new FrameTiming[1];
        for (var round = 0; round < (groups ? 5 : 8); round++)
            for (var c = 0; c < cases.Count; c++)
            {
                for (var i = 0; i < all.Length; i++) all[i].forceRenderingOff = far[i] || cases[c].hide(all[i]);
                if (cases[c].name == "no colliders") foreach (var k in loader.Colliders) k.enabled = false;
                var level = Array.IndexOf(new[] { "low detail", "medium detail", "high detail" }, cases[c].name);
                MapDetail.Use(level < 0 ? detail : level, true);
                if (level < 0) FloorMirror.Detail = cases[c].mirror;
                FloorMirror.Empty = cases[c].name == "empty mirror";
                for (var f = 0; f < 30; f++) { Load(); yield return null; }
                var began = Time.realtimeSinceStartupAsDouble;
                var sums = new double[3];
                var got = 0;
                const int frames = 50;
                for (var f = 0; f < frames; f++)
                {
                    Load();
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, one) == 1) { sums[0] += one[0].cpuMainThreadFrameTime; sums[1] += one[0].cpuRenderThreadFrameTime; sums[2] += one[0].gpuFrameTime; got++; }
                    yield return null;
                }
                took[c][0].Add((Time.realtimeSinceStartupAsDouble - began) * 1000 / frames);
                for (var i = 0; i < 3; i++) if (got > 0) took[c][i + 1].Add(sums[i] / got);
                counts[c] = counters.Select(k => k.Valid ? k.LastValue : -1).ToArray();
                foreach (var k in loader.Colliders) k.enabled = true;
            }
        for (var i = 0; i < all.Length; i++) all[i].forceRenderingOff = far[i];
        foreach (var k in counters) k.Dispose();
        MapDetail.Use(detail, true);
        (FloorMirror.Detail, Application.targetFrameRate) = usual;
        DestroyImmediate(load[0]); DestroyImmediate(load[1]);
        FloorMirror.Empty = false;
        _camera.targetTexture = null;
        Destroy(size);
        string Middle(List<double> a) { if (a.Count == 0) return "?"; a.Sort(); return a[a.Count / 2].ToString("F2", System.Globalization.CultureInfo.InvariantCulture); }
        for (var c = 0; c < cases.Count; c++)
            Add($"cost {from.x:F0} {from.y:F0} {from.z:F0}: {cases[c].name}", true, $"{Middle(took[c][0])} ms a frame; main thread {Middle(took[c][1])}, render thread {Middle(took[c][2])}, graphics card {Middle(took[c][3])}; "
                + $"{counts[c][0]} draw calls, {counts[c][1]} batches, {counts[c][2]} material changes, {counts[c][3] / 1000} thousand triangles; {all.Length} surfaces, {GC.GetTotalMemory(false) >> 20} MB of objects");
    }

    /// <summary>The sky and fog of tools/tests/fixtures.py: every direction has its colour, and far ground takes the fog's.</summary>
    private IEnumerator CheckSky(Vector3 eye)
    {
        const float half = 0.735f;  // 0.5 of light as a screen shows it
        var density = RenderSettings.fogDensity;
        var wrong = "";
        foreach (var (name, turn, up, want) in new[]
        {
            ("ahead", 0f, 30f, new Color(half, 0, 0)), ("right", 90f, 30f, new Color(0, half, 0)), ("behind", 180f, 30f, new Color(0, 0, half)),
            ("left", 270f, 30f, new Color(half, half, half)), ("above", 0f, 80f, new Color(half, half, 0)), ("ground in fog", 0f, -2f, new Color(0, half, half)),
        })
        {
            RenderSettings.fogDensity = up < 0 ? 0.1f : density;
            _camera.transform.SetPositionAndRotation(eye, Quaternion.Euler(-up, turn, 0));
            for (var i = 0; i < 5; i++) yield return null;
            yield return new WaitForEndOfFrame();
            var picture = ScreenCapture.CaptureScreenshotAsTexture();
            var c = picture.GetPixel(picture.width / 2, picture.height / 2);
            Destroy(picture);
            if (Mathf.Abs(c.r - want.r) + Mathf.Abs(c.g - want.g) + Mathf.Abs(c.b - want.b) > 0.08f) wrong += $"{name} is {c}; ";
        }
        RenderSettings.fogDensity = density;
        Add("the sky and the fog look right all round", wrong == "", wrong);
    }

    /// <summary>The screen of the test asset shows red, green, blue and white in turn, half a second each.</summary>
    private IEnumerator CheckFilm(Film film)
    {
        var box = film.GetComponent<MeshRenderer>().bounds;
        var side = film.transform.forward;
        _camera.transform.SetPositionAndRotation(box.center - side * 0.3f, Quaternion.LookRotation(side));
        var colors = new[] { Color.red, Color.green, Color.blue, Color.white };
        var seen = new HashSet<int>();
        var wrong = "";
        for (var began = Time.realtimeSinceStartup; Time.realtimeSinceStartup - began < 2.6f;)
        {
            yield return new WaitForEndOfFrame();
            var picture = ScreenCapture.CaptureScreenshotAsTexture();
            var c = picture.GetPixel(picture.width / 2, picture.height / 2);
            Destroy(picture);
            var want = colors[film.Frame];
            seen.Add(film.Frame);
            if (Mathf.Abs(c.r - want.r) + Mathf.Abs(c.g - want.g) + Mathf.Abs(c.b - want.b) > 0.6f) wrong = $"frame {film.Frame} looks {c}";
        }
        Add("a film plays in order", seen.Count == 4 && wrong == "", $"{seen.Count} of 4 frames seen; {wrong}");
    }

    /// <summary>The game's motion blur and corner shading read pictures of depth, movement and direction that Unity draws for its camera.
    /// Drawing a mirror in between must not change them: "effects,x,y,z,to x,y,z,field of view".</summary>
    private IEnumerator CheckEffects(float[] n)
    {
        var names = new[] { "_CameraDepthTexture", "_CameraMotionVectorsTexture", "_CameraDepthNormalsTexture" };
        int w = Screen.width / 4, h = Screen.height / 4;
        var into = names.Select(_ => new RenderTexture(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point }).ToArray();
        foreach (var t in into) t.Create();
        var missing = "";
        Camera.CameraCallback look = c =>
        {
            if (c != _camera) return;
            for (var i = 0; i < names.Length; i++)
            {
                var t = Shader.GetGlobalTexture(names[i]);
                if (t == null) missing = names[i]; else Graphics.Blit(t, into[i]);
            }
        };
        Camera.onPostRender += look;
        _camera.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors | DepthTextureMode.DepthNormals;
        _camera.allowHDR = false;
        _camera.fieldOfView = n[6];
        Vector3 a = new Vector3(n[0], n[1], n[2]), b = new Vector3(n[3], n[4], n[5]);
        var usual = FloorMirror.Detail;
        var seen = new Color[2][][];
        for (var round = 0; round < 2; round++)
        {
            FloorMirror.Detail = round == 0 ? 0 : usual;
            for (var i = 0; i < 12; i++)
            {
                _camera.transform.SetPositionAndRotation(Vector3.Lerp(a, b, i / 60f), Quaternion.LookRotation(b - a) * Quaternion.Euler(0, i * 0.7f, i));
                yield return new WaitForEndOfFrame();
            }
            seen[round] = into.Select((t, k) =>
            {
                var copy = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
                RenderTexture.active = t;
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                RenderTexture.active = null;
                return copy.GetPixels();
            }).ToArray();
        }
        for (var k = 0; k < names.Length; k++)
        {
            float most = 0, size = 0; var off = 0;
            for (var i = 0; i < w * h; i++)
            {
                Color x = seen[0][k][i], y = seen[1][k][i];
                var d = Mathf.Max(Mathf.Abs(x.r - y.r), Mathf.Abs(x.g - y.g));
                most = Mathf.Max(most, d); size = Mathf.Max(size, Mathf.Max(Mathf.Abs(x.r), Mathf.Abs(x.g)));
                if (d > 0.002f) off++;
            }
            Add("the mirror leaves " + names[k] + " alone", off < w * h / 1000, $"{100f * off / (w * h):F2} % differ, at most {most:F4}; largest value {size:F4}");
        }
        FloorMirror.Detail = usual;
        Camera.onPostRender -= look;
        Add("the effects' pictures were there to compare", missing == "", missing);
        _camera.allowHDR = true;
        _camera.depthTextureMode = DepthTextureMode.None;
    }

    /// <summary>The screen effects The Drawing Board's flight camera has, which custom maps get too: motion blur, bloom and corner shading, with the
    /// numbers in the game's files. Only in a player that has Unity's open Post Processing v1 (EFFECTS=1), which the game uses.</summary>
    private void AddGameEffects()
    {
        var type = Type.GetType("UnityEngine.PostProcessing.PostProcessingBehaviour, Assembly-CSharp");
        if (System.Environment.GetEnvironmentVariable("EFFECTS") != "1" || type == null || _camera.GetComponent(type) != null) return;
        var profile = ScriptableObject.CreateInstance(type.Assembly.GetType("UnityEngine.PostProcessing.PostProcessingProfile"));
        void Set(string model, params (string, object)[] values)
        {
            var m = profile.GetType().GetField(model).GetValue(profile);
            var settings = m.GetType().GetProperty("settings");
            var v = settings.GetValue(m);
            foreach (var (path, value) in values)
            {
                var names = path.Split('.');
                if (names.Length == 1) v.GetType().GetField(path).SetValue(v, value);
                else
                {
                    var inner = v.GetType().GetField(names[0]).GetValue(v);
                    inner.GetType().GetField(names[1]).SetValue(inner, value);
                    v.GetType().GetField(names[0]).SetValue(v, inner);
                }
            }
            settings.SetValue(m, v);
            m.GetType().GetProperty("enabled").SetValue(m, true);
        }
        Set("motionBlur", ("shutterAngle", 300f), ("sampleCount", 10), ("frameBlending", 0.1f));
        Set("ambientOcclusion", ("intensity", 1f), ("radius", 2f), ("downsampling", true));
        Set("bloom", ("bloom.threshold", 0.7f), ("bloom.intensity", 0.5f));
        type.GetField("profile").SetValue(_camera.gameObject.AddComponent(type), profile);
        Add("the game's screen effects are on", true);
    }

    /// <summary>Frames from a flight: "flight,x,y,z,to x,y,z,field of view,nose down,bank,frames". Every fourth frame is saved,
    /// without loss when "exact" is in the name.</summary>
    private IEnumerator Flight(string name, float[] n)
    {
        // As the game's flight camera (its files, 2026-12-26), and with LOWEST=1 as the game's lowest preset.
        _camera.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        _camera.allowHDR = false;
        _camera.allowMSAA = false;
        _camera.fieldOfView = n[6];
        AddGameEffects();
        Vector3 a = new Vector3(n[0], n[1], n[2]), b = new Vector3(n[3], n[4], n[5]);
        var frames = (int)n[9];
        for (var i = 0; i < frames; i++)
        {
            var t = i / (frames - 1f);
            _camera.transform.SetPositionAndRotation(Vector3.Lerp(a, b, t), Quaternion.LookRotation(b - a) * Quaternion.Euler(n[7], 0, Mathf.Sin(t * 9) * n[8]));
            yield return new WaitForEndOfFrame();
            if (i % 4 == 0)
            {
                var picture = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(Arg("-out"), $"{name}-{i / 4:000}." + (name.Contains("exact") ? "png" : "jpg")), name.Contains("exact") ? picture.EncodeToPNG() : picture.EncodeToJPG(88));
                Destroy(picture);
            }
        }
        _camera.allowHDR = _camera.allowMSAA = true;
        _camera.depthTextureMode = DepthTextureMode.None;
    }

    /// <summary>Looks for points that aren't a number, from many places on a line and in all directions: "broken,x,y,z,to x,y,z,field of view".
    /// One such point is enough for a black square, because the smaller copies of the floor's mirror picture and the game's bloom spread it.
    /// Says which surface draws it.</summary>
    private IEnumerator CheckBroken(WorldLoader loader, string name, Vector3 a, Vector3 b, float view)
    {
        const int places = 45;
        var target = new RenderTexture(1600, 1000, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        _camera.targetTexture = target;
        _camera.enabled = false;
        _camera.allowHDR = true;
        _camera.fieldOfView = view;
        var all = loader.Root.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
        int inView = 0, inMirror = 0, mirrors = 0;
        var brightest = 0f;
        var guilty = new Dictionary<string, int>();
        // "broken-made" puts a ball without directions in front of the camera, as a badly made model or a thing of the game would.
        GameObject ball = null;
        if (name.Contains("made"))
        {
            ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var shape = Instantiate(ball.GetComponent<MeshFilter>().sharedMesh);
            shape.normals = new Vector3[shape.vertexCount];
            ball.GetComponent<MeshFilter>().sharedMesh = shape;
            ball.GetComponent<Renderer>().material = new Material(loader.Shaders.Flat);
            // The mirror's own cleaning, for what the game's shaders draw.
            var bad = new Texture2D(8, 8, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            bad.SetPixels(Enumerable.Range(0, 64).Select(i => i % 4 == 0 ? new Color(float.NaN, 1, 1) : i % 4 == 1 ? new Color(1, float.PositiveInfinity, 1) : new Color(.25f, .5f, 7)).ToArray());
            bad.Apply();
            var plain = new RenderTexture(8, 8, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var cleaned = new RenderTexture(plain);
            Graphics.Blit(bad, plain);
            Graphics.Blit(plain, cleaned, new Material(loader.Shaders.MirrorClean));
            int before = Broken(plain, out _, out _), after = Broken(cleaned, out _, out var most);
            Add("a mirror picture is cleaned", before == 32 && after == 0 && Mathf.Abs(most - 7) < .01f, $"{before} broken numbers before, {after} after, brightest {most}");
        }
        for (var i = 0; i < places; i++)
        {
            _camera.transform.SetPositionAndRotation(Vector3.Lerp(a, b, i / (places - 1f)), Quaternion.Euler(8 + 14 * Mathf.Sin(i * 1.7f), i * 137.5f, 12 * Mathf.Sin(i * 0.9f)));
            if (ball != null) ball.transform.position = _camera.transform.position + Vector3.Scale(_camera.transform.forward, new Vector3(2, 0, 2)) + Vector3.up * .3f;
            yield return null;      // A mirror is drawn once a frame.
            var drawn = FloorMirror.Drawn;
            _camera.Render();
            var main = Broken(target, out var at, out _);
            var mirror = FloorMirror.Drawn > drawn ? Shader.GetGlobalTexture("_MirrorPicture") as RenderTexture : null;
            var below = 0;
            var spot = Vector2.zero;
            if (mirror != null) { mirrors++; below = Broken(mirror, out spot, out var most); brightest = Mathf.Max(brightest, most); }
            if (main > 0) inView++;
            if (below > 0) inMirror++;
            if ((main > 0 || below > 0) && guilty.Values.Sum() < 12)
            {
                // Leave out one surface at a time of those in the point's direction, until the point is a number again.
                var ray = main > 0 ? _camera.ViewportPointToRay(at) : _camera.ViewportPointToRay(new Vector2(spot.x, spot.y));
                var found = "unknown";
                foreach (var r in all)
                {
                    if (main > 0 && !r.bounds.IntersectRay(ray) || r.forceRenderingOff) continue;
                    if (main == 0 && r.GetComponent<FloorMirror>() != null) continue;
                    r.forceRenderingOff = true;
                    if (main == 0) yield return null;
                    _camera.Render();
                    var left = Broken(main > 0 ? target : mirror, out _, out _);
                    r.forceRenderingOff = false;
                    if (left >= (main > 0 ? main : below)) continue;
                    var t = r.transform;
                    while (t.parent != null && t.parent != loader.Root.transform) t = t.parent;
                    found = $"{t.name}/{r.name} ({r.sharedMaterial.name}, {r.sharedMaterial.shader.name.Replace("CustomWorlds/", "")})";
                    break;
                }
                found = (main > 0 ? "seen: " : "in the mirror: ") + found;
                guilty[found] = guilty.TryGetValue(found, out var times) ? times + 1 : 1;
            }
        }
        _camera.enabled = true;
        _camera.targetTexture = null;
        Destroy(target);
        if (ball != null) Destroy(ball);
        Add($"every point is a number: {name}", inView == 0 && inMirror == 0, $"{inView} of {places} views and {inMirror} of {mirrors} mirror pictures have broken points; brightest in a mirror {brightest:F0}; "
            + string.Join("; ", guilty.OrderByDescending(g => g.Value).Select(g => $"{g.Value}x {g.Key}")));
    }

    /// <summary>How many points of a picture aren't a number or are endless, and where the first one is, from 0 to 1.</summary>
    private static int Broken(RenderTexture picture, out Vector2 first, out float brightest)
    {
        var before = RenderTexture.active;
        RenderTexture.active = picture;
        var copy = new Texture2D(picture.width, picture.height, TextureFormat.RGBAFloat, false, true);
        copy.ReadPixels(new Rect(0, 0, picture.width, picture.height), 0, 0, false);
        RenderTexture.active = before;
        var numbers = copy.GetRawTextureData<float>().ToArray();
        Destroy(copy);
        first = Vector2.zero;
        brightest = 0;
        var count = 0;
        for (var i = 0; i < numbers.Length; i++)
        {
            var v = numbers[i];
            if (i % 4 == 3) continue;
            if (!(v < 65000 && v > -65000))
            {
                if (count++ == 0) first = new Vector2((i / 4 % picture.width + .5f) / picture.width, (i / 4 / picture.width + .5f) / picture.height);
            }
            else if (v > brightest) brightest = v;
        }
        return count;
    }

    /// <summary>A post on a glossy floor must show upside down in it, right under itself, and only while mirrors are on.</summary>
    private IEnumerator CheckMirror(WorldLoader loader)
    {
        var floor = loader.Root.GetComponentsInChildren<FloorMirror>().FirstOrDefault();
        if (floor == null) yield break;
        var box = floor.GetComponent<MeshRenderer>().bounds;
        var foot = new Vector3(box.center.x, box.max.y, box.center.z);
        for (var i = 0; i < 40 && UnityEngine.Physics.CheckBox(foot + Vector3.up * 1.2f, new Vector3(1.5f, 1, 2.5f)); i++) foot.z = box.min.z + box.size.z * (i + 1) / 41;
        var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(post.GetComponent<Collider>());
        post.GetComponent<Renderer>().material = new Material(Shader.Find("Unlit/Color") ?? loader.Shaders.Opaque) { color = Color.magenta };
        post.GetComponent<Renderer>().material.SetColor("_EmissionColor", new Color(2, 0, 2));
        post.transform.localScale = new Vector3(0.4f, 1, 0.4f);
        post.transform.position = foot + Vector3.up * 0.5f;
        _camera.fieldOfView = 60;
        _camera.transform.position = foot + new Vector3(0, 1, -2.2f);
        _camera.transform.LookAt(foot);
        var at = _camera.WorldToScreenPoint(foot + Vector3.down * 0.4f + Vector3.back * 0.2f);
        var pink = new float[2];
        var drawn = FloorMirror.Drawn;
        var usual = FloorMirror.Detail;
        for (var i = 0; i < 2; i++)
        {
            FloorMirror.Detail = i == 0 ? usual : 0;
            for (var f = 0; f < 5; f++) yield return null;
            yield return new WaitForEndOfFrame();
            var picture = ScreenCapture.CaptureScreenshotAsTexture();
            var c = picture.GetPixel((int)at.x, (int)at.y);
            if (i == 0) File.WriteAllBytes(Path.Combine(_out, "mirror.png"), picture.EncodeToPNG());
            Destroy(picture);
            pink[i] = (c.r + c.b) / 2 - c.g;
        }
        FloorMirror.Detail = usual;
        Destroy(post);
        Add("a post shows in the glossy floor", FloorMirror.Drawn - drawn is int n && n >= 3 && n <= 7 && pink[0] > pink[1] + 0.05f, $"pink {pink[0]:F2} with and {pink[1]:F2} without; {FloorMirror.Drawn - drawn} mirrors in 6 frames");
    }

    private IEnumerator Picture(string name, Vector3 position, Quaternion rotation)
    {
        _camera.transform.SetPositionAndRotation(position, rotation);
        for (var i = 0; i < 40; i++) yield return null;
        yield return new WaitForEndOfFrame();
        var picture = ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes(Path.Combine(_out, name + ".png"), picture.EncodeToPNG());
        Destroy(picture);
    }

    /// <summary>Six squares side by side, for a map's panorama.jpg (mod/MapPictures.cs): "panorama,x,y,z,turn".</summary>
    private IEnumerator Panorama(Vector3 from, float turn)
    {
        const int Size = 512;
        var strip = new Texture2D(Size * 6, Size, TextureFormat.RGB24, false);
        var target = new RenderTexture(Size * 2, Size * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var small = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var faces = new[] { (Vector3.right, Vector3.up), (Vector3.left, Vector3.up), (Vector3.up, Vector3.back), (Vector3.down, Vector3.forward), (Vector3.forward, Vector3.up), (Vector3.back, Vector3.up) };
        _camera.targetTexture = target;
        _camera.fieldOfView = 90;
        for (var i = 0; i < 6; i++)
        {
            _camera.transform.SetPositionAndRotation(from, Quaternion.Euler(0, turn, 0) * Quaternion.LookRotation(faces[i].Item1, faces[i].Item2));
            for (var f = 0; f < 10; f++) yield return null;
            yield return new WaitForEndOfFrame();
            Graphics.Blit(target, small);
            RenderTexture.active = small;
            strip.ReadPixels(new Rect(0, 0, Size, Size), i * Size, 0);
            RenderTexture.active = null;
        }
        _camera.targetTexture = null;
        File.WriteAllBytes(Path.Combine(_out, "panorama.png"), strip.EncodeToPNG());
    }

    private static int Hidden(WorldInfo info, WorldLoader loader)
    {
        var hide = loader.Assets.Layout.Hide;
        return hide.Length == 0 ? 0 : SplatFile.Read(info.PathOf(info.visuals.First(v => v.type == "splats").file)).Count(s => hide.Any(h => h.Contains(s.Position)));
    }

    /// <summary>Looks at the first placed asset from the front, a little to the side.</summary>
    private static Vector3 AssetView(WorldLoader loader, float distance, out Quaternion rotation)
    {
        rotation = Quaternion.identity;
        if (loader.Assets.Layout.Place.Length == 0) return loader.Info.Bounds.center;
        var place = loader.Assets.Layout.Place[0];
        var target = place.Position + Vector3.up;
        var eye = target + Quaternion.Euler(place.Rotation) * new Vector3(1.4f, 0.4f, -2.6f) * distance;
        rotation = Quaternion.LookRotation(target - eye);
        return eye;
    }

    private static Transform[] Shown(WorldLoader loader, string id) =>
        loader.Root.transform.Cast<Transform>().Where(t => t.name == id && t.gameObject.activeSelf).ToArray();

    private void CheckLayout(WorldLoader loader)
    {
        // Each surface of an asset shows once: by itself, or in a merged one.
        var off = loader.Assets.GetComponentsInChildren<MeshRenderer>().Count(r => !r.enabled && r.transform.parent.name != "Merged");
        var together = loader.Assets.Merged;
        Add("every surface is drawn once", off == together.Surfaces, $"{off} switched off; {together.Surfaces} drawn together as {together.As}");
        UnityEngine.Physics.SyncTransforms();
        var layout = loader.Assets.Layout;
        foreach (var places in layout.Place.GroupBy(p => p.Asset))
        {
            var shown = Shown(loader, places.Key);
            Add($"{places.Key} stands in its {places.Count()} places", shown.Length == places.Count()
                && places.All(p => shown.Any(t => (t.position - p.Position).magnitude < 1e-4f && t.GetComponentsInChildren<MeshRenderer>().Length > 0)), $"{shown.Length} shown");
        }
        foreach (var h in layout.Hide)
        {
            var inside = UnityEngine.Physics.OverlapBox(h.Center, h.Half - Vector3.one * 0.01f, Quaternion.Euler(0, h.Yaw, 0))
                .Where(c => c.transform.parent.name == "Scan" && c is MeshCollider).ToArray();     // Not the map's outer walls or the patches of other boxes.
            var ground = !h.Ground || UnityEngine.Physics.OverlapSphere(h.Center + Vector3.down * h.Half.y, 0.01f).Length > 0;
            var around = 0;
            var small = h.Half.x < 5 && h.Half.z < 5;       // Around a box as large as the hall there is no floor.
            for (var i = 0; h.Ground && small && i < 36; i++)
            {
                var side = Mathf.Max(Mathf.Abs(Mathf.Cos(i * 10 * Mathf.Deg2Rad)), Mathf.Abs(Mathf.Sin(i * 10 * Mathf.Deg2Rad)));
                var edge = h.ToWorld(new Vector3(Mathf.Cos(i * 10 * Mathf.Deg2Rad) / side * (h.Half.x + 0.03f), 0.1f - h.Half.y, Mathf.Sin(i * 10 * Mathf.Deg2Rad) / side * (h.Half.z + 0.03f)));
                if (UnityEngine.Physics.Raycast(edge, Vector3.down, 0.2f)) around++;
            }
            if (h.Ground && small) Add("the floor next to a hidden box is still there", around == 36, $"{around} of 36 places");
            Add("nothing solid is left in a hidden box", inside.Length == 0 && ground, $"{string.Join(", ", inside.Select(c => c.name))} ground {ground}");
        }
        if (layout.Place.Length == 0 || layout.Place[0].Asset != "test-post") return;
        // tools/tests/fixtures.py: the post's middle is at (0.5, 0.5, 0.25) in the .glb, turned 90 degrees and put at x = 1.
        var post = Shown(loader, "test-post").First(t => t.localScale.x == 1);
        Bounds seen = post.GetComponentInChildren<MeshRenderer>().bounds, solid = post.GetComponentInChildren<MeshCollider>().bounds;
        Add("a .glb is the right way round", (seen.center - new Vector3(0.75f, 0.5f, -0.5f)).magnitude < 1e-3f && (seen.size - new Vector3(0.2f, 1, 0.4f)).magnitude < 1e-3f
            && (solid.size - new Vector3(0.4f, 1.2f, 0.6f)).magnitude < 1e-3f, $"seen {seen}, solid {solid}");
        var tiles = post.GetComponentsInChildren<MeshRenderer>().Where(r => r.sharedMaterial.name == "wide").ToArray();
        Add("pieces of something wide stay apart", tiles.Length == 2 && tiles.All(r => r.bounds.size.magnitude < 2), $"{tiles.Length} surfaces, the largest {tiles.Select(r => r.bounds.size.magnitude).DefaultIfEmpty().Max():F1} m");
        if (tiles.Length == 2)
        {
            _camera.transform.position = tiles[0].bounds.center;
            var reach = FarLeaves.Reach;
            FarLeaves.Reach = 40;
            var leaves = new FarLeaves(tiles, loader.Shaders);
            leaves.Look(false);
            var without = !tiles[0].forceRenderingOff && tiles[1].forceRenderingOff;
            leaves.Look(true);
            FarLeaves.Reach = reach;
            Add("leaves far away are left out, but not of reflections", without && tiles.All(t => !t.forceRenderingOff), $"left out {without}");
        }
        var hit = UnityEngine.Physics.Raycast(new Vector3(0.75f, 0.5f, 1), Vector3.back, out var at, 3);
        Add("its surfaces face outwards", hit && Mathf.Abs(at.point.z + 0.2f) < 1e-3f, hit ? at.point.ToString("F3") : "nothing hit");
    }

    /// <summary>Indoors, a drone must hit something before the edge of the map in every direction, at several places and heights
    /// of every room (the whole map, when it doesn't list its rooms: then it is one room that fills the bounds).</summary>
    private void CheckWalls(WorldInfo info, WorldLoader loader)
    {
        if (!info.closed) return;
        int tried = 0, open = 0;
        var where = "";
        var b = info.Bounds;
        foreach (var room in info.reflections.Length > 0 ? info.reflections.Select(r => r.Bounds) : new[] { b })
        for (var place = -0.8f; place < 0.81f; place += 0.2f)
            for (var up = 0.1f; up < 0.85f; up += 0.15f)
                for (var turn = 0; turn < 360; turn += 10)
                {
                    var from = new Vector3(room.center.x, room.min.y + room.size.y * up, room.center.z + room.extents.z * place);
                    tried++;
                    if (UnityEngine.Physics.SphereCast(from, 0.05f, Quaternion.Euler(0, turn, 0) * Vector3.forward, out var hit, 100) && b.Contains(hit.point) && hit.collider.name != "Shell") continue;
                    if (open++ < 5) where += $" from {from:F1} at {turn} degrees;";
                }
        Add("the walls stop a drone everywhere", open == 0, $"{open} of {tried} ways out{where}");
    }

    /// <summary>Changes the asset and the layout on disk, as an author would, and checks the running map.</summary>
    private IEnumerator LiveReload(WorldInfo info, WorldLoader loader, string variant)
    {
        var assets = loader.Assets;
        var id = assets.Layout.Place[0].Asset;
        var glb = Path.Combine(loader.AssetsDir, id, "source", id + ".glb");
        var layoutFile = Path.Combine(info.Folder, Layout.FileName);
        byte[] original = File.ReadAllBytes(glb), first = File.ReadAllBytes(layoutFile);
        var said = new List<(string text, bool ok)>();
        var made = 0;
        loader.Changed = (text, ok) => said.Add((text, ok));
        loader.ColliderAdded = _ => made++;
        assets.Watch();
        Bounds Look() => Shown(loader, id)[0].GetComponentsInChildren<MeshRenderer>().Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
        float took = 0, slowest = 0;
        IEnumerator Until(int reloads)
        {
            var from = Time.realtimeSinceStartup;
            slowest = 0;
            // Bringing a whole layout back reads every asset again, and a running map does one step per frame to stay smooth: a large
            // map needs far longer than it did to load (Dronehub about 50 s).
            while (assets.Reloads < reloads && Time.realtimeSinceStartup - from < 120) { yield return null; slowest = Mathf.Max(slowest, Time.unscaledDeltaTime); }
            took = Time.realtimeSinceStartup - from;
            yield return null;
        }
        string Said() => $"after {took:F1} s, longest frame {slowest * 1000:F0} ms: {(said.Count > 0 ? said[said.Count - 1].text : "nothing said")}";
        for (var i = 0; i < 90; i++) yield return null;
        Add("nothing reloads by itself", assets.Reloads == 0, assets.Reloads.ToString());

        var before = Look();
        int places = assets.Layout.Place.Count(p => p.Asset == id), solids = loader.Colliders.Count;
        File.WriteAllBytes(glb, File.ReadAllBytes(variant));
        var wait = Until(1); while (wait.MoveNext()) yield return wait.Current;
        var changed = Look();
        Add("a saved asset changes everywhere", said.Count == 1 && said[0].ok && (changed.size - before.size).magnitude > 0.1f && Shown(loader, id).Length == places
            && loader.Colliders.Count == solids && made == places && loader.Colliders.All(c => c != null), Said());

        File.WriteAllBytes(glb, original.Take(original.Length / 2).ToArray());
        wait = Until(2); while (wait.MoveNext()) yield return wait.Current;
        Add("a broken asset keeps the last good one", said.Count == 2 && !said[1].ok && (Look().size - changed.size).magnitude < 1e-3f, Said());
        File.WriteAllBytes(glb, original);
        wait = Until(3); while (wait.MoveNext()) yield return wait.Current;
        Add("and the mended one comes back", said.Count == 3 && said[2].ok && (Look().size - before.size).magnitude < 1e-3f, Said());

        File.WriteAllText(layoutFile, "{\"format\": 1, \"place\": [");
        wait = Until(4); while (wait.MoveNext()) yield return wait.Current;
        Add("a broken layout changes nothing", said.Count == 4 && !said[3].ok && Shown(loader, id).Length == places, Said());
        File.WriteAllText(layoutFile, $"{{\"format\": 1, \"hide\": [], \"place\": [{{\"asset\": \"{id}\", \"position\": [0.5, 0, 0.5]}}]}}");
        wait = Until(5); while (wait.MoveNext()) yield return wait.Current;
        var all = info.visuals.Where(v => v.type == "splats").Sum(v => v.count);
        Add("a saved layout moves things and brings hidden parts back", said.Count == 5 && said[4].ok && Shown(loader, id).Length == 1
            && (Shown(loader, id)[0].position - new Vector3(0.5f, 0, 0.5f)).magnitude < 1e-4f && (loader.Splats == null || loader.Splats.Count == all), Said());
        File.WriteAllBytes(layoutFile, first);
        wait = Until(6); while (wait.MoveNext()) yield return wait.Current;
        Add("and back again", said.Count == 6 && said[5].ok && Shown(loader, id).Length == places && loader.Colliders.All(c => c != null)
            && (loader.Splats == null || loader.Splats.Count == all - Hidden(info, loader)), Said());
        CheckLayout(loader);
    }

    /// <summary>
    /// The drawing order always lags behind a moving camera. Pictures drawn with an old order must look like freshly sorted
    /// ones, or things flicker in flight.
    /// </summary>
    private IEnumerator LateOrder(SplatCloud cloud, Bounds b)
    {
        var usual = cloud.ResortDistance;
        var details = new List<string>();
        var worst = 0f;
        var random = new System.Random(1);
        foreach (var moved in new[] { 0f, 1f, 10f })
        {
            float sum = 0, most = 0;
            const int Places = 6;
            for (var i = 0; i < Places; i++)
            {
                float R(float range) => ((float)random.NextDouble() * 2 - 1) * range;
                var to = b.center + new Vector3(R(b.extents.x * 0.7f), R(b.extents.y * 0.5f), R(b.extents.z * 0.7f));
                var step = new Vector3(R(1), R(0.3f), R(1)).normalized * moved;
                _camera.transform.SetPositionAndRotation(to - step, Quaternion.Euler(R(20), R(180), 0));
                cloud.ResortDistance = 0;
                for (var f = 0; f < 25; f++) yield return null;
                cloud.ResortDistance = 1e6f;    // Keeps the order from here on.
                for (var f = 0; f < 15; f++) yield return null;
                var look = Quaternion.Euler(R(20), R(180), R(20));
                _camera.transform.SetPositionAndRotation(to, look);
                for (var f = 0; f < 3; f++) yield return null;
                yield return new WaitForEndOfFrame();
                var old = ScreenCapture.CaptureScreenshotAsTexture();
                cloud.ResortDistance = 0;
                for (var f = 0; f < 25; f++) yield return null;
                yield return new WaitForEndOfFrame();
                var fresh = ScreenCapture.CaptureScreenshotAsTexture();
                Color32[] x = old.GetPixels32(), y = fresh.GetPixels32();
                var wrong = 0;
                for (var j = 0; j < x.Length; j += 7)
                    if (Mathf.Max(Mathf.Abs(x[j].r - y[j].r), Mathf.Abs(x[j].g - y[j].g), Mathf.Abs(x[j].b - y[j].b)) > 25) wrong++;
                var share = 700f * wrong / x.Length;
                sum += share;
                if (share > most)
                {
                    most = share;
                    File.WriteAllBytes(Path.Combine(_out, $"late-{moved}-old.png"), old.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(_out, $"late-{moved}-fresh.png"), fresh.EncodeToPNG());
                }
                Destroy(old);
                Destroy(fresh);
            }
            details.Add($"{moved} m: {sum / Places:F2}% of pixels wrong, worst view {most:F2}%");
            worst = Mathf.Max(worst, most / (moved > 2 ? 5 : 0.5f));    // 10 m stands for another camera's order: not perfect, but nothing vanishes.
        }
        cloud.ResortDistance = usual;
        Add("no flicker when the order is late", worst < 1, string.Join("; ", details));
    }

    /// <summary>Keeps the pictures of a turning, moving camera, and compares each with a settled one from the same place.</summary>
    private IEnumerator InFlight(SplatCloud cloud, Bounds b, float speed)
    {
        const int Count = 40;
        var shots = new RenderTexture[Count];
        var at = new (Vector3, Quaternion)[Count];
        for (var i = 0; i < Count; i++) shots[i] = new RenderTexture(Screen.width, Screen.height, 0);
        void Place(float t)
        {
            var length = b.extents.z * 0.6f;
            _camera.transform.SetPositionAndRotation(
                b.center + new Vector3(Mathf.Sin(t * 3) * b.extents.x * 0.4f * Mathf.Sign(speed) * (speed > 0 ? 1 : 0), -b.extents.y * 0.4f, speed > 0 ? Mathf.PingPong(speed * t, 2 * length) - length : 0),
                Quaternion.Euler(Mathf.Sin(t * 5) * 15, t * 200, Mathf.Sin(t * 4) * 30));
        }
        Place(0);
        for (var i = 0; i < 30; i++) yield return null;  // The jump from the last test's place is not a flight.
        var begin = Time.time;
        for (var i = 0; i < Count * 3; i++)
        {
            Place(Time.time - begin);
            yield return new WaitForEndOfFrame();
            if (i % 3 != 0) continue;
            at[i / 3] = (_camera.transform.position, _camera.transform.rotation);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(shots[i / 3]);
        }
        var settled = new RenderTexture(Screen.width, Screen.height, 0);
        Texture2D x = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false), y = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
        float sum = 0, most = 0;
        for (var i = 0; i < Count; i++)
        {
            _camera.transform.SetPositionAndRotation(at[i].Item1, at[i].Item2);
            for (var f = 0; f < 15; f++) yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshotIntoRenderTexture(settled);
            foreach (var (from, to) in new[] { (shots[i], x), (settled, y) })
            {
                RenderTexture.active = from;
                to.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            }
            RenderTexture.active = null;
            Color32[] p = x.GetPixels32(), q = y.GetPixels32();
            var wrong = 0;
            for (var j = 0; j < p.Length; j += 7)
                if (Mathf.Max(Mathf.Abs(p[j].r - q[j].r), Mathf.Abs(p[j].g - q[j].g), Mathf.Abs(p[j].b - q[j].b)) > 25) wrong++;
            var share = 700f * wrong / p.Length;
            sum += share;
            if (share <= most) continue;
            most = share;
            File.WriteAllBytes(Path.Combine(_out, $"flight-{speed}-live.png"), x.EncodeToPNG());
            File.WriteAllBytes(Path.Combine(_out, $"flight-{speed}-settled.png"), y.EncodeToPNG());
        }
        foreach (var r in shots) r.Release();
        settled.Release();
        Add($"no flicker while turning, {speed} m/s", most < 0.5f, $"{sum / Count:F2}% of pixels wrong, worst frame {most:F2}%");
    }

    /// <summary>Drops a drone-sized ball at the spawn, and shoots others outwards at 40 m/s.</summary>
    private IEnumerator Fall(WorldInfo info, WorldLoader loader, Vector3 spawn)
    {
        var balls = new List<Rigidbody>();
        for (var i = 0; i < 41; i++)
        {
            var body = new GameObject("Ball " + i).AddComponent<Rigidbody>();
            body.gameObject.AddComponent<SphereCollider>().radius = 0.1f;
            body.gameObject.layer = 1;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.position = body.transform.position = spawn + Vector3.up * (i == 0 ? 0.5f : 1.2f);
            if (i > 0) body.velocity = Quaternion.Euler(-(i % 5) * 18, i * 9, 0) * Vector3.forward * 40;
            balls.Add(body);
        }
        UnityEngine.Physics.IgnoreLayerCollision(1, 1);
        yield return new WaitForSeconds(4);
        var rest = balls[0].position;
        Add("a drone rests on the ground", Mathf.Abs(rest.y - spawn.y - 0.1f) < 0.05f, $"{rest.y - spawn.y:F3} m above the spawn point; expected 0.1");
        if (info.closed)
        {
            var inside = info.Bounds;
            inside.Expand(0.1f);
            var escaped = balls.Count(x => !inside.Contains(x.position));
            Add("nothing leaves a closed map at 40 m/s", escaped == 0, $"{escaped} of {balls.Count} got out");
        }
        foreach (var x in balls) Destroy(x.gameObject);
    }

    /// <summary>What you see and what you hit must be in the same place.</summary>
    private void CheckAlignment(WorldInfo info)
    {
        var splats = SplatFile.Read(info.PathOf(info.visuals.First(v => v.type == "splats").file));
        var step = Mathf.Max(1, splats.Length / 20000);
        var sorter = new SplatSorter(Array.ConvertAll(splats, x => x.Position));
        var order = new uint[splats.Length];
        var eye = info.SpawnPosition + Vector3.up;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        sorter.Sort(eye, order);
        var took = clock.ElapsedMilliseconds;
        sorter.Dispose();
        var wrong = 0f;
        var seen = new bool[order.Length];
        for (var i = 0; i < order.Length; i++)
        {
            seen[order[i]] = true;
            if (i == 0) continue;
            float before = Vector3.Distance(splats[order[i - 1]].Position, eye), now = Vector3.Distance(splats[order[i]].Position, eye);
            wrong = Mathf.Max(wrong, (now - before) / now);
        }
        Add("sorting puts every splat in order", wrong < 0.001f && seen.All(x => x), $"worst mistake {wrong * 100:F3}% of the distance, {took} ms");

        int near = 0, mirrored = 0, all = 0;
        for (var i = 0; i < splats.Length; i += step, all++)
        {
            var p = splats[i].Position;
            if (UnityEngine.Physics.CheckSphere(p, 0.05f)) near++;
            p.z = 2 * info.Bounds.center.z - p.z;
            if (UnityEngine.Physics.CheckSphere(p, 0.05f)) mirrored++;
        }
        Add("the scan and its collision line up", near > all * 0.95f,
            $"{100f * near / all:F1}% of the scan is within 5 cm of something solid; mirrored front to back, {100f * mirrored / all:F1}%");
    }
}
