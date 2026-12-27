using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LiftoffModKit;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CustomWorlds
{
    /// <summary>Turns the freshly opened Drawing Board scene into the map, before the game places a track or a drone in it.</summary>
    [HarmonyPatch(typeof(LevelInitSequence), "RoutineInitialize")]
    internal static class LevelSetup
    {
        private const string WorldName = "CustomWorlds map";
        private static WorldShaders _shaders;

        private static void Postfix(Level level, ref IEnumerator __result)
        {
            PatchStats.Hit(nameof(LevelSetup));
            var original = __result;
            __result = Safe.Run(nameof(LevelSetup), () =>
            {
                var info = Environments.Find(level?.Environment);
                // The game runs this again when only the track or mode changes; the map is still there then.
                return info == null || GameObject.Find(WorldName) != null ? original : LoadFirst(info, original);
            }, original);
        }

        private static IEnumerator LoadFirst(WorldInfo info, IEnumerator original)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Host host = null;
            WorldLoader loader = null;
            Safe.Run("LevelSetup.Prepare", () =>
            {
                host = new Host(SceneManager.GetActiveScene());
                host.Hide();
                loader = new WorldLoader(info, Shaders(), Plugin.Instance.AssetsDir);
            });
            // The original's first step marks the level as loading, which keeps the loading screen up.
            var more = original.MoveNext();
            if (more) yield return original.Current;

            if (loader != null)
            {
                var load = loader.Load();
                while (load.MoveNext()) yield return load.Current;
            }
            var error = loader == null ? "could not prepare the scene; see BepInEx/LogOutput.log" : loader.Error?.Message;
            if (error == null && !Safe.Run("LevelSetup.Finish", () => host.Become(info, loader))) error = "could not finish the scene; see BepInEx/LogOutput.log";
            Safe.Run("LevelSetup.Report", () =>
            {
                if (error == null) { Plugin.Instance.Loaded(info.id, clock.ElapsedMilliseconds, loader.Splats != null ? loader.Splats.Count : 0, loader.Colliders.Count); return; }
                if (loader?.Error != null) Mod.Log.LogError(loader.Error);
                loader?.Destroy();
                host?.Restore();
                Plugin.Instance.Report(info.id, error);
            });
            while (more && original.MoveNext()) yield return original.Current;
            // Only now is the loading screen gone.
            if (error != null) { Plugin.Instance.Show($"Custom map '{info.name}' didn't load, so this is The Drawing Board.\n{error}"); yield break; }
            Safe.Run("LevelSetup.Watch", () =>
            {
                foreach (var problem in loader.Assets.Problems) Mod.Log.LogError($"{info.id}: {problem}");
                if (loader.Assets.Problems.Count > 0) Plugin.Instance.Show("Part of this map is missing.\n" + string.Join("\n", loader.Assets.Problems));
                loader.Changed = Plugin.Instance.Changed;
                if (Plugin.Instance.LiveReload.Value) loader.Assets.Watch();
            });
        }

        private static WorldShaders Shaders()
        {
            if (_shaders != null) return _shaders;
            var name = Application.platform == RuntimePlatform.WindowsPlayer ? "shaders.windows" : "shaders.linux";
            var data = WorldShaders.Embedded(name) ?? throw new NotSupportedException($"this build of the mod has no {name}");
            return _shaders = WorldShaders.FromBundle(AssetBundle.LoadFromMemory(data));
        }

        /// <summary>The parts of The Drawing Board that a map replaces, moves or puts back.</summary>
        private sealed class Host
        {
            private const float CatchFloorDepth = 10;
            private readonly Scene _scene;
            private readonly GameObject _floor, _coordinates, _ground;
            private readonly bool _fog;
            private readonly List<(Transform, Vector3, Quaternion)> _moved = new List<(Transform, Vector3, Quaternion)>();
            private readonly List<Action> _undo = new List<Action>();

            public Host(Scene scene)
            {
                _scene = scene;
                _floor = Root("Floor");
                _coordinates = Root("Coordinates");
                _ground = Root("FloorCollision");
                _fog = RenderSettings.fog;
            }

            // Looked up each time: the game removes some of the scene's objects while a map loads.
            private GameObject Find(string name) => _scene.GetRootGameObjects().FirstOrDefault(r => r.name == name);

            private GameObject Root(string name) =>
                Find(name) ?? throw new InvalidOperationException($"the scene has no {name}; the game was probably updated");

            private T[] All<T>() => _scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

            public void Hide() { _floor.SetActive(false); _coordinates.SetActive(false); }

            public void Restore()
            {
                _floor.SetActive(true);
                _coordinates.SetActive(true);
                RenderSettings.fog = _fog;
                foreach (var (t, position, rotation) in _moved)
                    if (t != null) t.SetPositionAndRotation(position, rotation);
                foreach (var undo in _undo) undo();
            }

            private void Move(Transform t, Vector3 position, Quaternion rotation)
            {
                _moved.Add((t, t.position, t.rotation));
                t.SetPositionAndRotation(position, rotation);
            }

            public void Become(WorldInfo info, WorldLoader loader)
            {
                loader.Root.name = WorldName;
                SetSurfaces(loader);

                // Kept active, because the game looks its GroundObject up; under the map it catches a drone that gets out.
                var ground = _ground.transform;
                Move(ground, ground.position + Vector3.up * (info.Bounds.min.y - CatchFloorDepth), ground.rotation);

                var spawn = All<DroneSpawnPoint>().First(p => p.ItemID == DroneSpawnPoint.DefaultSpawnPointID);
                var to = loader.GroundedSpawn();
                var turn = info.SpawnRotation * Quaternion.Inverse(spawn.transform.rotation);
                var from = spawn.transform.position;
                foreach (var name in new[] { "CombinedCharacter", "RCSignal" })
                {
                    // Not needed to fly, and the game may have removed the character.
                    var found = Find(name);
                    if (found == null) { Mod.Log.LogInfo($"The scene has no {name} to move"); continue; }
                    var t = found.transform;
                    Move(t, to + turn * (t.position - from), turn * t.rotation);
                }
                Move(spawn.transform, to, info.SpawnRotation);
                Safe.Run("LevelSetup.ReachWholeMap", () => ReachWholeMap(info));
                SignalLoss.Use(info.signal, loader.Root);

                loader.ResortDistance = Plugin.Instance.ResortDistance.Value;
                // A map with the wrong light is still worth flying, so this can't fail the load.
                Safe.Run("LevelSetup.SetLight", () => SetLight(info, loader));
                Safe.Run("LevelSetup.Reflect", () => loader.Reflections.Refresh());
            }

            /// <summary>The Drawing Board's radio fades out a fixed distance from the pilot; a map can be far larger.</summary>
            private void ReachWholeMap(WorldInfo info)
            {
                foreach (var radio in All<RCSignal>())
                {
                    float full = radio.fullStrengthRadius, most = radio.maxRadius, reach = info.Bounds.size.magnitude;
                    _undo.Add(() => { if (radio != null) { radio.fullStrengthRadius = full; radio.maxRadius = most; } });
                    if (full >= reach) continue;
                    radio.maxRadius = Mathf.Max(most, reach * 2);
                    radio.fullStrengthRadius = reach;
                    Mod.Log.LogInfo($"Radio: full strength to {reach:F0} m (The Drawing Board: {full:F0} m, gone at {most:F0} m)");
                }
            }

            private void SetLight(WorldInfo info, WorldLoader loader)
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = WorldInfo.Color(info.light.ambient);
                loader.Sky.Show();
                foreach (var light in All<Light>().Where(l => l.type == LightType.Directional))
                {
                    light.transform.rotation = Quaternion.Euler(info.light.sunPitch, info.light.sunYaw, 0);
                    light.intensity = info.light.sun;
                }
                var background = loader.Root.AddComponent<BackgroundColor>();
                background.Color = WorldInfo.Color(info.light.background);
            }

            /// <summary>Hit sounds, damage and friction like the host's floor, but without its loss of radio signal.</summary>
            private void SetSurfaces(WorldLoader loader)
            {
                var floor = _ground.GetComponentInChildren<DroneObjectCollider>(true);
                if (floor == null || floor.collisionMaterial == null) throw new InvalidOperationException("the host floor has no collision material");
                var surface = UnityEngine.Object.Instantiate(floor.collisionMaterial);
                surface.signalBlock = 1;  // The signal is multiplied by this.
                var layer = _ground.layer;
                void Set(Collider c)
                {
                    c.gameObject.layer = layer;
                    c.gameObject.AddComponent<DroneObjectCollider>().collisionMaterial = surface;
                }
                foreach (var c in loader.Colliders) Set(c);
                loader.ColliderAdded = c => Safe.Run("LevelSetup.ColliderAdded", () => Set(c));  // Assets change while the map is in use.
            }
        }
    }

    /// <summary>When the map has no sky, cameras clear to their own colour; this gives them the map's while the map exists.</summary>
    internal sealed class BackgroundColor : MonoBehaviour
    {
        public Color Color;
        private void OnEnable() => Camera.onPreCull += Set;
        private void OnDisable() => Camera.onPreCull -= Set;
        private void Set(Camera c) { if (c.clearFlags == CameraClearFlags.Skybox) c.backgroundColor = Color; }
    }
}
