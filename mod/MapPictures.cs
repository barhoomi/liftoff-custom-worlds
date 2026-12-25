using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using LiftoffModKit;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace CustomWorlds
{
    /// <summary>
    /// A map's own pictures for the game's menus. The game asks Unity's asset catalogue (Addressables) for a level's pictures by an id;
    /// this adds ids whose pictures are files in the map's folder, so every menu that shows a level shows them:
    /// preview.jpg, the level's card and background (16:9), and panorama.jpg, what stands round the drone in the hangar (six squares
    /// side by side: right, left, up, down, front, back). Both are optional; without them the map keeps The Drawing Board's.
    /// </summary>
    internal sealed class MapPictures : ResourceProviderBase
    {
        public const string Preview = "preview.jpg", Panorama = "panorama.jpg";
        private static readonly ResourceLocationMap Ours = new ResourceLocationMap("CustomWorlds");
        private static MapPictures _provider;
        // Kept for good: there is one small picture per map, and the menus come back to them all the time.
        private readonly Dictionary<string, UnityEngine.Object> _made = new Dictionary<string, UnityEngine.Object>();

        public static SpriteReference PreviewOf(WorldInfo info) => Has(info, Preview) ? new SpriteReference(Id(info, Preview, typeof(Sprite))) : null;

        public static CubemapReference PanoramaOf(WorldInfo info) => Has(info, Panorama) ? new CubemapReference(Id(info, Panorama, typeof(Cubemap))) : null;

        private static bool Has(WorldInfo info, string file) => File.Exists(Path.Combine(info.Folder, file));

        /// <summary>Makes the file known to the asset catalogue and returns its id there, which must look like Unity's own.</summary>
        private static string Id(WorldInfo info, string file, Type type)
        {
            string id;
            using (var md5 = MD5.Create()) id = new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes("CustomWorlds/" + info.id + "/" + file))).ToString("N");
            if (_provider == null)
            {
                _provider = new MapPictures();
                Addressables.ResourceManager.ResourceProviders.Add(_provider);
                Addressables.AddResourceLocator(Ours);
            }
            if (!Ours.Locations.ContainsKey(id))
                Ours.Add(id, new ResourceLocationBase(info.EnvironmentId + "/" + file, info.PathOf(file), _provider.ProviderId, type));
            return id;
        }

        public override void Provide(ProvideHandle request)
        {
            var file = request.Location.InternalId;
            try
            {
                if (!_made.TryGetValue(file, out var picture) || picture == null)
                    _made[file] = picture = request.Location.ResourceType == typeof(Cubemap) ? (UnityEngine.Object)Surroundings(file) : Card(file);
                if (picture is Cubemap cube) request.Complete(cube, true, null);
                else request.Complete((Sprite)picture, true, null);
            }
            catch (Exception e)
            {
                Mod.Log.LogError($"The picture {file} can't be used: {e.Message}");
                request.Complete<UnityEngine.Object>(null, false, e);
            }
        }

        private static Texture2D Read(string file, bool mips)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, mips) { name = Path.GetFileName(file), wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (!texture.LoadImage(File.ReadAllBytes(file))) throw new InvalidDataException("it is not a JPG or PNG");
            return texture;
        }

        private static Sprite Card(string file)
        {
            var texture = Read(file, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }

        private static Cubemap Surroundings(string file)
        {
            var strip = Read(file, false);
            var size = strip.height;
            if (strip.width != size * 6) throw new InvalidDataException($"it is {strip.width} x {size}, and six squares side by side would be {size * 6} wide");
            var cube = new Cubemap(size, TextureFormat.RGB24, true) { name = strip.name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            for (var face = 0; face < 6; face++)
            {
                // A cube's faces are stored from the top down, a picture's rows from the bottom up.
                var from = strip.GetPixels(face * size, 0, size, size);
                var to = new Color[from.Length];
                for (var y = 0; y < size; y++) Array.Copy(from, y * size, to, (size - 1 - y) * size, size);
                cube.SetPixels(to, (CubemapFace)face);
            }
            cube.Apply(true, true);
            UnityEngine.Object.Destroy(strip);
            return cube;
        }
    }
}
