using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// A map's sky and fog (world.json "sky" and "fog"), done as the game's own levels do it: a skybox and exponential squared fog.
    /// Everything is as before once the map is gone.
    /// </summary>
    public sealed class WorldSky : MonoBehaviour
    {
        /// <summary>A .sky file starts with this, then width, height (whole numbers) and the lowest direction in it in degrees; then the pixels, the bottom row first, as Unity's RGB9e5Float.</summary>
        private const uint Magic = 0x4B535743;  // "CWSK"
        private const int Header = 16, Widest = 8192;

        private Material _material;
        private Texture2D _picture;
        private WorldInfo.FogInfo _fog;
        private Material _oldSky;
        private (bool on, Color color, float density, FogMode mode) _oldFog;
        private bool _shown;

        /// <summary>Main thread. The sky shows only after Show.</summary>
        internal IEnumerator Load(WorldInfo info, WorldShaders shaders)
        {
            _fog = info.fog;
            if (info.sky == null) yield break;
            var reading = Task.Run(() => File.ReadAllBytes(info.PathOf(info.sky.file)));
            while (!reading.IsCompleted) yield return null;
            var data = reading.Result;
            if (data.Length < Header || BitConverter.ToUInt32(data, 0) != Magic) throw new InvalidDataException($"{info.sky.file} is not a sky (docs/map-format.md says what one looks like)");
            int width = BitConverter.ToInt32(data, 4), height = BitConverter.ToInt32(data, 8);
            var lowest = BitConverter.ToSingle(data, 12);
            if (width < 1 || height < 1 || width > Widest || height > Widest || data.Length != Header + 4L * width * height || !(lowest >= -90 && lowest < 90))
                throw new InvalidDataException($"{info.sky.file} is damaged");
            _picture = new Texture2D(width, height, TextureFormat.RGB9e5Float, false, true) { name = info.sky.file, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var pixels = _picture.GetRawTextureData<byte>();
            Unity.Collections.NativeArray<byte>.Copy(data, Header, pixels, 0, pixels.Length);
            _picture.Apply(false, true);
            _material = new Material(shaders.Sky) { name = "Sky" };
            _material.SetTexture("_MainTex", _picture);
            _material.SetFloat("_Lowest", lowest);
            _material.SetFloat("_Turn", info.sky.turn);
            _material.SetFloat("_Strength", info.sky.strength);
        }

        public bool HasSky => _material != null;

        public void Show()
        {
            if (!_shown)
            {
                _oldSky = RenderSettings.skybox;
                _oldFog = (RenderSettings.fog, RenderSettings.fogColor, RenderSettings.fogDensity, RenderSettings.fogMode);
            }
            _shown = true;
            RenderSettings.skybox = _material;
            RenderSettings.fog = _fog != null;
            if (_fog == null) return;
            // As linear light, like every colour in world.json; Unity converts this one from sRGB.
            RenderSettings.fogColor = WorldInfo.Color(_fog.color).gamma;
            RenderSettings.fogDensity = _fog.density;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
        }

        private void OnDestroy()
        {
            if (_shown)
            {
                RenderSettings.skybox = _oldSky;
                (RenderSettings.fog, RenderSettings.fogColor, RenderSettings.fogDensity, RenderSettings.fogMode) = _oldFog;
            }
            if (_material != null) Destroy(_material);
            if (_picture != null) Destroy(_picture);
        }
    }
}
