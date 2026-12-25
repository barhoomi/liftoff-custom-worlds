using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>A model's meshes and materials, made once and shown any number of times.</summary>
    public sealed class Model
    {
        private readonly List<(Mesh mesh, Material material)> _parts = new List<(Mesh, Material)>();
        private readonly Dictionary<Material, float[]> _films = new Dictionary<Material, float[]>();
        private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
        private readonly List<string> _pictures = new List<string>();
        private Shader _glossy;

        /// <summary>Main thread only, a little per frame.</summary>
        public IEnumerator Build(MeshFile file, Func<string, byte[]> picture, WorldShaders shaders)
        {
            _glossy = shaders.Glossy;
            var textures = new Dictionary<string, Texture2D>();
            Texture2D Get(string name, bool color)
            {
                if (string.IsNullOrEmpty(name)) return null;
                var key = name + (color ? "" : " data");
                if (textures.TryGetValue(key, out var known)) return known;
                var texture = Pictures.Take(name, picture(name), color, out var shared);
                _pictures.Add(shared);
                return textures[key] = texture;
            }

            var materials = new Material[file.Materials.Length];
            for (var i = 0; i < materials.Length; i++)
            {
                var m = file.Materials[i];
                var material = materials[i] = Own(new Material(m.mode == "cutout" ? shaders.Cutout : m.mode == "transparent" ? shaders.Transparent : m.mode == "frosted" ? shaders.Frosted : m.mode == "glossy" ? shaders.Glossy : shaders.Opaque) { name = m.name });
                void Texture(string property, string name, bool color) { var t = Get(name, color); if (t != null) material.SetTexture(property, t); }
                // glTF colour factors are linear; Unity converts colour properties from sRGB.
                material.SetColor("_Color", new Color(m.color[0], m.color[1], m.color[2], m.color[3]).gamma);
                material.SetColor("_EmissionColor", new Color(m.emission[0], m.emission[1], m.emission[2]));  // [HDR]: not converted.
                Texture("_MainTex", m.texture, true);
                Texture("_EmissionMap", m.emissionTexture, true);
                Texture("_BumpMap", m.normalTexture, false);
                Texture("_MetallicRoughnessMap", m.metallicRoughnessTexture, false);
                Texture("_OcclusionMap", m.occlusionTexture, false);
                material.SetFloat("_BumpScale", m.normalScale);
                material.SetFloat("_Metallic", m.metallic);
                material.SetFloat("_Glossiness", m.smoothness);
                material.SetFloat("_Cutoff", m.cutoff);
                material.SetFloat("_Cull", (float)(m.doubleSided ? UnityEngine.Rendering.CullMode.Off : UnityEngine.Rendering.CullMode.Back));
                if (m.flipbook != null) _films.Add(material, m.flipbook);
                yield return null;
            }
            Material fallback = null;
            foreach (var p in file.Primitives)
            {
                var known = p.Material >= 0 && p.Material < materials.Length;
                if (!known && fallback == null) fallback = Own(new Material(shaders.Opaque));
                _parts.Add((Own(p.ToMesh(false)), known ? materials[p.Material] : fallback));
                if (_parts.Count % 50 == 0) yield return null;
            }
        }

        public void Show(Transform parent)
        {
            foreach (var (mesh, material) in _parts)
            {
                var part = new GameObject(mesh.name);
                part.transform.SetParent(parent, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = material;
                if (_films.TryGetValue(material, out var film)) part.AddComponent<Film>().Show(material, film);
                if (material.shader == _glossy) part.AddComponent<FloorMirror>();
            }
        }

        public T Own<T>(T made) where T : UnityEngine.Object { _owned.Add(made); return made; }

        /// <summary>Unity keeps meshes, materials and textures until they are destroyed one by one.</summary>
        public void Destroy()
        {
            foreach (var o in _owned) if (o != null) UnityEngine.Object.Destroy(o);
            foreach (var key in _pictures) Pictures.Release(key);
            _pictures.Clear();
            _owned.Clear();
            _parts.Clear();
            _films.Clear();
        }
    }

    /// <summary>Plays a picture that is a grid of frames, the first one top left. The mesh shows the first frame by itself.</summary>
    public sealed class Film : MonoBehaviour
    {
        private Material _material;
        private float[] _film;
        private int _shown;

        public int Frame => _shown;

        public void Show(Material material, float[] film) { _material = material; _film = film; }

        // Only called while a camera sees the surface.
        private void OnWillRenderObject()
        {
            if (_material == null) return;
            var frame = (int)(Time.timeSinceLevelLoad * (double)_film[3] % _film[2]);
            if (frame == _shown) return;
            _shown = frame;
            _material.mainTextureOffset = Offset(frame, (int)_film[0], (int)_film[1]);
        }

        // Unity counts from the bottom of a picture, so the next row is further down.
        public static Vector2 Offset(int frame, int columns, int rows) => new Vector2((float)(frame % columns) / columns, -(float)(frame / columns) / rows);
    }
}
