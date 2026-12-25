using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using LiftoffModKit;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Adds one game Environment per map: a copy of The Drawing Board's, under the map's own id. The game then lists it, saves
    /// tracks and races against that id, and opens The Drawing Board's scene, which LevelSetup turns into the map.
    /// </summary>
    internal static class Environments
    {
        private const string HostId = "TheDrawingBoard";
        private static readonly Dictionary<string, WorldInfo> Maps = new Dictionary<string, WorldInfo>();
        private static EnvironmentContainer _done;

        public static bool IsCustom(string environmentId) =>
            environmentId != null && environmentId.StartsWith(WorldInfo.IdPrefix, StringComparison.Ordinal);

        /// <summary>True for a map that is installed here.</summary>
        public static bool Has(string environmentId) => environmentId != null && Maps.ContainsKey(environmentId);

        public static Environment Host(EnvironmentContainer container) => container.GetEnvironment(HostId);

        public static WorldInfo Find(Environment environment) =>
            environment != null && Maps.TryGetValue(environment.EnvironmentId, out var info) ? info : null;

        /// <summary>Reads each map's small world.json. Called once while the game starts, so a broken map shows up in the log at once.</summary>
        public static void ReadMaps(string dir)
        {
            foreach (var folder in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.Ordinal))
            {
                if (!File.Exists(Path.Combine(folder, "world.json"))) continue;
                try
                {
                    var info = WorldInfo.Read(folder);
                    if (Maps.ContainsKey(info.EnvironmentId)) throw new InvalidDataException($"another map already uses the id {info.id}");
                    Maps.Add(info.EnvironmentId, info);
                    Mod.Log.LogInfo($"Found map {info.id}: {info.name}");
                }
                catch (Exception e) { Mod.Log.LogError($"Skipped {Path.GetFileName(folder)}: {e.Message}"); }
            }
            if (Maps.Count == 0) Mod.Log.LogInfo($"No maps in {dir}");
        }

        public static void AddTo(EnvironmentContainer container)
        {
            if (container == null || ReferenceEquals(container, _done)) return;
            _done = container;
            var list = (List<Environment>)Set(typeof(EnvironmentContainer), "environments").Get(container);
            var host = list.Find(e => e != null && e.EnvironmentId == HostId);
            if (host == null) throw new InvalidOperationException($"the game has no {HostId}; it has " + string.Join(", ", list.Select(e => e.EnvironmentId)));
            foreach (var pair in Maps)
                if (list.All(e => e.EnvironmentId != pair.Key)) list.Add(Copy(host, pair.Value));
            Mod.Log.LogInfo($"Added {Maps.Count} map(s) to the level list");
        }

        private static Environment Copy(Environment host, WorldInfo info)
        {
            var variant = UnityEngine.Object.Instantiate(host.DefaultInfo);
            variant.name = info.EnvironmentId;
            variant.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Set(typeof(EnvironmentVariant), "slipstreamAssetRef").Set(variant, null);
            Set(typeof(EnvironmentVariant), "defaultTrack").Set(variant, null);
            // A map without its picture is still a map.
            Safe.Run("Environments.ShowPictures", () => ShowPictures(variant, info));

            var copy = UnityEngine.Object.Instantiate(host);
            copy.name = info.EnvironmentId;
            copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Set(typeof(Environment), "environmentDisplayName").Set(copy, info.name);
            Set(typeof(Environment), "localizedTextKey").Set(copy, "");
            Set(typeof(Environment), "hasVisiblePlayer").Set(copy, false);
            Set(typeof(Environment), "showInMainMenu").Set(copy, false);
            Set(typeof(Environment), "environmentVariants").Set(copy, new List<EnvironmentVariant> { variant });
            var size = info.Bounds.size;
            var longest = Mathf.Max(size.x, size.z);
            copy.EnvironmentSize = longest < 60 ? Environment.Size.Compact : longest < 250 ? Environment.Size.Standard
                : longest < 800 ? Environment.Size.Large : Environment.Size.Massive;
            copy.Density = Environment.LevelDensity.Balanced;
            return copy;
        }

        private static void ShowPictures(EnvironmentVariant variant, WorldInfo info)
        {
            var card = MapPictures.PreviewOf(info);
            if (card != null)
            {
                foreach (var field in new[] { "environmentDisplayRef", "environmentBackgroundRef", "slipstreamDisplayRef" }) Set(typeof(EnvironmentVariant), field).Set(variant, card);
                Set(typeof(EnvironmentVariant), "environmentClipRef").Set(variant, new VideoClipReference(""));     // The Drawing Board's film.
            }
            var round = MapPictures.PanoramaOf(info);
            if (round != null) Set(typeof(EnvironmentVariant), "backgroundRef").Set(variant, round);
        }

        private static MemberAccessor Set(Type type, string field) => Reflect.Member(type, field).Unwrap(field);
    }

    [HarmonyPatch(typeof(EnvironmentContainer), nameof(EnvironmentContainer.use), MethodType.Getter)]
    internal static class EnvironmentContainerPatch
    {
        private static void Postfix(EnvironmentContainer __result)
        {
            PatchStats.Hit(nameof(EnvironmentContainerPatch));
            Safe.Run(nameof(EnvironmentContainerPatch), () => Environments.AddTo(__result));
        }
    }
}
