using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Pictures on the graphics card, shared between models: the same file inside twenty models is there once.
    /// Main thread only. Every Take needs one Release.
    /// </summary>
    public static class Pictures
    {
        private sealed class Entry { public Texture2D Texture; public int Uses; }

        private static readonly Dictionary<string, Entry> Known = new Dictionary<string, Entry>();

        /// <summary>How many different pictures are loaded.</summary>
        public static int Count => Known.Count;

        /// <summary>The same for the same file. Any thread.</summary>
        public static string Hash(byte[] file) { using (var hash = SHA1.Create()) return BitConverter.ToString(hash.ComputeHash(file)); }

        /// <param name="hash">Hash(file), if it is known already.</param>
        /// <param name="color">False for normal maps and other data that must not be converted from sRGB.</param>
        /// <param name="key">What Release needs.</param>
        public static Texture2D Take(string name, byte[] file, bool color, out string key, string hash = null)
        {
            key = (hash ?? Hash(file)) + (color ? "" : " data");
            if (Known.TryGetValue(key, out var known)) { known.Uses++; return known.Texture; }
            // Trilinear: Unity's usual filter changes from one size of a picture to the next at once, and on a floor that is a line that
            // moves along with the camera, plain to see where the floor's bumps blur the reflection of a lamp.
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, !color) { name = name, anisoLevel = 8, filterMode = FilterMode.Trilinear };
            if (!texture.LoadImage(file, false))
            {
                UnityEngine.Object.Destroy(texture);
                throw new InvalidDataException($"{name} is not a picture Unity can read (use PNG or JPG)");
            }
            // A quarter of the memory or less. Small pictures and normal maps show the loss more than they cost.
            if (color && (long)texture.width * texture.height >= 1 << 21 && texture.width % 4 == 0 && texture.height % 4 == 0) texture.Compress(true);
            texture.Apply(false, true);
            Known.Add(key, new Entry { Texture = texture, Uses = 1 });
            return texture;
        }

        public static void Release(string key)
        {
            if (!Known.TryGetValue(key, out var entry) || --entry.Uses > 0) return;
            Known.Remove(key);
            if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
        }
    }
}
