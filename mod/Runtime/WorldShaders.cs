using System.IO;
using System.Reflection;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>The mod's shaders, compiled by unity/ and embedded in the DLL.</summary>
    public sealed class WorldShaders
    {
        public Shader Splats, Opaque, Flat, Cutout, Transparent, Frosted, Glossy, Sky, MirrorClean;

        /// <summary>Main thread only. Throws when the shaders don't work on this computer.</summary>
        public static WorldShaders FromBundle(AssetBundle bundle)
        {
            if (bundle == null) throw new InvalidDataException("the shader bundle could not be opened");
            return new WorldShaders
            {
                Splats = Load(bundle, "Splats"), Opaque = Load(bundle, "WorldOpaque"), Flat = Load(bundle, "WorldFlat"),
                Cutout = Load(bundle, "WorldCutout"), Transparent = Load(bundle, "WorldTransparent"),
                Frosted = Load(bundle, "WorldFrosted"), Glossy = Load(bundle, "WorldGlossy"), Sky = Load(bundle, "WorldSky"),
                MirrorClean = Load(bundle, "MirrorClean"),
            };
        }

        public static byte[] Embedded(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) return null;
                var data = new byte[stream.Length];
                var at = 0;
                while (at < data.Length) at += stream.Read(data, at, data.Length - at);
                return data;
            }
        }

        private static Shader Load(AssetBundle bundle, string name)
        {
            var shader = bundle.LoadAsset<Shader>(name);
            if (shader == null) throw new InvalidDataException($"the shader bundle has no {name}");
            if (!shader.isSupported) throw new InvalidDataException($"the {name} shader doesn't run on {SystemInfo.graphicsDeviceType}");
            return shader;
        }
    }
}
