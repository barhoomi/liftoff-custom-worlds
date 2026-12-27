using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using LiftoffModKit;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>Adds your own 3D maps to Liftoff as levels, also in private multiplayer rooms. See docs/how-it-works.md.</summary>
    [BepInPlugin(ModInfo.Guid, ModInfo.Name, ModInfo.Version)]
    public class Plugin : ModPlugin
    {
        internal static Plugin Instance { get; private set; }
        internal ConfigEntry<bool> ModEnabled;
        internal ConfigEntry<float> ResortDistance;
        internal ConfigEntry<bool> LiveReload, FloorReflections;
        internal ConfigEntry<GraphicsChoice> Detail;
        private IDisposable _quality;
        internal string MapsDir, AssetsDir;
        private string _message;
        private float _messageUntil;
        private bool _good;
        private GUIStyle _style;

        protected override void OnModAwake()
        {
            Instance = this;
            ModEnabled = Config.Bind("General", "Enabled", true, "Add custom maps to the game. Restart the game after changing this.");
            ResortDistance = Config.Bind("Scans", "ResortDistance", 0.05f,
                new ConfigDescription("Metres the camera moves before a scan is sorted again. Higher uses less processor time and can flicker.",
                    new AcceptableValueRange<float>(0.01f, 1f)));
            LiveReload = Config.Bind("Assets", "LiveReload", true, "Show a changed asset or layout in the running map as soon as its file is saved.");
            FloorReflections = Config.Bind("Maps", "FloorReflections", true, "Polished floors show the room in them, with Detail at Medium or High. Off draws faster.");
            Detail = Config.Bind("Maps", "Detail", GraphicsChoice.Automatic,
                "How much a map shows. Automatic follows the game's Quality setting: Fastest and Fast are Low, Simple and Good are Medium, Beautiful and Fantastic are High. Low has no reflections in floors and a coarser blur in frosted glass.");
            FloorReflections.SettingChanged += (_, __) => UseDetail();
            Detail.SettingChanged += (_, __) => UseDetail();
            _quality = GraphicsQuality.OnChanged(UseDetail);
            UseDetail();
            if (!ModEnabled.Value) { Log.LogInfo("Turned off in the config: no maps added"); return; }

            MapsDir = Path.Combine(DataDir, "maps");
            Directory.CreateDirectory(MapsDir);
            AssetsDir = Path.Combine(DataDir, "assets");  // Often a link to the asset library (tools/cw link-assets), so it isn't made here.
            Environments.ReadMaps(MapsDir);
            // The multiplayer guard comes first: without it no map may be added.
            if (!MultiplayerGuard.Apply(Patcher))
            {
                Log.LogError("The multiplayer guard could not be applied, so no custom maps are added. The game was probably updated.");
                return;
            }
            Patcher.PatchAllSafe(typeof(Plugin).Assembly);
        }

        private void UseDetail()
        {
            var level = GraphicsQuality.Resolve(Detail.Value);
            MapDetail.Use((int)level, FloorReflections.Value);
            Log.LogInfo($"Detail of maps: {level} ({Detail.Value}; the game's Quality is {GraphicsQuality.PresetName})");
        }

        protected override void OnModDestroy() => _quality?.Dispose();

        internal void Report(string mapId, string error)
        {
            Log.LogError($"{mapId}: {error}");
            Events.Emit("map_failed", o => o.Add("map", mapId).Add("error", error));
        }

        internal void Loaded(string mapId, long milliseconds, int splats, int colliders)
        {
            Log.LogInfo($"{mapId}: ready after {milliseconds} ms, {splats} splats, {colliders} colliders");
            Events.Emit("map_loaded", o => o.Add("map", mapId).Add("ms", milliseconds).Add("splats", splats).Add("colliders", colliders));
        }

        internal void Show(string message, bool good = false)
        {
            _message = message;
            _good = good;
            _messageUntil = Time.unscaledTime + (good ? 3 : 20);
        }

        /// <summary>An asset or the layout was saved while the map was in use.</summary>
        internal void Changed(string message, bool worked)
        {
            if (worked) Log.LogInfo(message); else Log.LogError(message);
            Events.Emit("asset_changed", o => o.Add("message", message).Add("ok", worked));
            Show(message, worked);
        }

        protected override void OnGuiDraw()
        {
            if (_message == null) return;
            if (Time.unscaledTime > _messageUntil) { _message = null; return; }
            _style = _style ?? new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _style.fontSize = Screen.height / 36;
            _style.normal.textColor = Color.white;
            var box = new Rect(Screen.width * 0.15f, Screen.height * 0.08f, Screen.width * 0.7f, Screen.height * (_good ? 0.06f : 0.16f));
            var old = GUI.color;
            GUI.color = _good ? new Color(0.05f, 0.3f, 0.15f, 0.9f) : new Color(0.55f, 0.05f, 0.05f, 0.95f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(box, _message, _style);
        }
    }
}
