using UnityEngine;
using UnityEngine.Rendering;

namespace CustomWorlds
{
    /// <summary>
    /// What shiny surfaces reflect: a picture of the map all round, taken when it has loaded and again when an asset changes.
    /// A map of several rooms lists them (world.json "reflections") and gets a picture from the middle of each: one from the middle of
    /// the building would show the inside of a wall. Without pictures, things would reflect the game's own level.
    /// They cost nothing once taken.
    /// </summary>
    public sealed class Reflections : MonoBehaviour
    {
        /// <summary>The picture of the whole map first, then one for each room.</summary>
        public ReflectionProbe[] Probes { get; private set; }
        private bool _switchedOn;
        private int _until;

        /// <summary>While the pictures are being taken, one after another, everything has to show.</summary>
        public bool Busy => Time.frameCount < _until;

        internal static Reflections Create(Transform parent, WorldInfo info)
        {
            var made = new GameObject("Reflections").AddComponent<Reflections>();
            made.transform.SetParent(parent, false);
            made.Probes = new ReflectionProbe[1 + info.reflections.Length];
            // Both come before any probe of the game's level, and a room before the whole map.
            made.Probes[0] = Add(made.transform, "Map", info.Bounds, info, info.closed, 1000, 512);
            for (var i = 0; i < info.reflections.Length; i++)
                made.Probes[i + 1] = Add(made.transform, "Room " + i, info.reflections[i].Bounds, info, true, 1001, 256);
            return made;
        }

        private static ReflectionProbe Add(Transform parent, string name, Bounds box, WorldInfo info, bool onWalls, int importance, int resolution)
        {
            var o = new GameObject(name);
            o.transform.SetParent(parent, false);
            o.transform.position = box.center;
            var p = o.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Realtime;
            p.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            p.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;  // Spread over frames, so that it doesn't show in flight.
            p.resolution = resolution;
            p.hdr = true;
            p.size = box.size;
            // Indoors, reflections are placed on the walls, floor and ceiling instead of infinitely far away.
            p.boxProjection = onWalls;
            p.importance = importance;
            p.shadowDistance = 0;
            p.nearClipPlane = 0.05f;
            p.farClipPlane = Mathf.Max(100, info.Bounds.size.magnitude * 2);
            p.clearFlags = info.sky != null ? ReflectionProbeClearFlags.Skybox : ReflectionProbeClearFlags.SolidColor;
            p.backgroundColor = WorldInfo.Color(info.light.background);
            return p;
        }

        /// <summary>Takes the pictures again. Call it once the map's light is set.</summary>
        public void Refresh()
        {
            if (Probes == null) return;
            // Lower quality presets switch this off, and then no picture is ever taken.
            if (!QualitySettings.realtimeReflectionProbes) { QualitySettings.realtimeReflectionProbes = true; _switchedOn = true; }
            _until = Time.frameCount + 60 * Probes.Length;
            foreach (var p in Probes) if (p != null) p.RenderProbe();
        }

        private void OnDestroy() { if (_switchedOn) QualitySettings.realtimeReflectionProbes = false; }
    }
}
