using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace CustomWorlds
{
    /// <summary>One surface of a placed asset, and what it takes to draw it together with others.</summary>
    public sealed class Part
    {
        public MeshRenderer Renderer;
        public MeshFile.Primitive Shape;
        public Material Material;
        /// <summary>Surfaces with the same look can be one mesh.</summary>
        public string Look;
        /// <summary>Colour, metallic and smoothness. A surface without pictures needs nothing else, so all of those look the same.</summary>
        public Color Color;
        public Vector2 Finish;
        public bool Flat;
        public string Asset;
    }

    /// <summary>
    /// Draws the many small surfaces of a map's assets as few large ones. A furnished room has a thousand surfaces, and each one costs
    /// the processor the same whether it is a wall or a screw, once more for the mirror in the floor and once more for each of the
    /// game's screen effects. Surfaces that stand in the same room, near each other, and look the same become one mesh; the originals stay,
    /// switched off, and come back when an asset among them changes.
    /// </summary>
    public sealed class MergedParts
    {
        /// <summary>Larger surfaces stay on their own, and merged ones are kept in cubes of this size, so that what is out of sight is skipped.</summary>
        private const float Cell = 16;
        /// <summary>How far something may stick out of its room.</summary>
        private const float Slack = 0.5f;

        /// <summary>Outside the rooms, wider surfaces are drawn together too when they have fewer triangles than this, in cubes of
        /// `Wide` metres: drawing a thousand triangles that nobody sees costs far less than one more surface.</summary>
        public static int Light = 10000;
        public static float Wide = 1000;
        /// <summary>What is larger than this is no part of a room, even if a room lies within its box.</summary>
        private const float Large = 100;

        /// <summary>For tests and measurements.</summary>
        public static bool Enabled = true;

        private sealed class Group
        {
            public List<Part> Parts = new List<Part>();
            public GameObject Shown;
            public MeshRenderer Renderer;
            public bool Inside, Wide;
            public readonly List<UnityEngine.Object> Owned = new List<UnityEngine.Object>();
        }

        private sealed class Built { public Vector3[] Positions, Normals; public Vector2[] Uvs; public Color[] Colors; public int[] Indices; public bool Tangents; }

        private readonly List<Group> _groups = new List<Group>();
        private readonly Transform _parent;
        private readonly Shader _flat;
        private readonly Bounds[] _rooms;
        /// <summary>A place above the rooms. Wide surfaces take the reflections of the map there; their own box may reach into a room.</summary>
        private readonly Transform _outside;

        public int Surfaces => _groups.Count;
        public int Replaced => _groups.Sum(g => g.Parts.Count);

        public MergedParts(Transform parent, WorldShaders shaders, Bounds map, Bounds[] rooms)
        {
            _parent = parent; _flat = shaders.Flat; _rooms = rooms;
            _outside = new GameObject("Outside").transform;
            _outside.SetParent(parent, false);
            _outside.position = new Vector3(map.center.x, map.max.y - 1, map.center.z);
        }

        private static float Size(Bounds b) => Mathf.Max(b.size.x, b.size.y, b.size.z);

        /// <summary>Whether a surface may be drawn together with others.</summary>
        public static bool Fits(Bounds b, int triangles) => Size(b) <= Cell || triangles < Light;

        /// <summary>The room something is in, -1 for outside all of them, null when it is in a wall between.</summary>
        private int? Room(Bounds b)
        {
            var touches = false;
            for (var i = 0; i < _rooms.Length; i++)
            {
                var room = _rooms[i];
                if (b.Intersects(room)) touches = true;
                room.Expand(Slack * 2);
                if (room.Contains(b.min) && room.Contains(b.max)) return i;
            }
            return touches ? (int?)null : -1;
        }

        /// <summary>Main thread only, a little per frame; the shapes are put together on another one.</summary>
        public IEnumerator Build(List<Part> parts)
        {
            var sorted = new Dictionary<(string, int, Vector3Int), Group>();
            foreach (var p in parts)
            {
                if (!Enabled) break;
                var b = p.Renderer.bounds;
                var small = Size(b) <= Cell;
                if (!((Size(b) > Large ? -1 : Room(b)) is int room) || !small && room >= 0) continue;
                var key = ((small ? "" : "wide ") + p.Look, room, Vector3Int.FloorToInt(b.center / (small ? Cell : Wide)));
                if (!sorted.TryGetValue(key, out var group)) sorted.Add(key, group = new Group { Inside = room >= 0, Wide = !small });
                group.Parts.Add(p);
            }
            var ahead = new Ahead<Group, Built>(sorted.Values.Where(g => g.Parts.Count > 1), g =>
            {
                var from = g.Parts.Select(p => (p, p.Renderer.transform.localToWorldMatrix)).ToArray();
                return Task.Run(() => Together(from));
            }, g => g.Parts.Sum(p => (long)p.Shape.Positions.Length), 2000000);
            while (ahead.Next(out var group, out var building))
            {
                while (!building.IsCompleted) yield return null;
                var built = building.Result;
                var first = group.Parts[0];
                var mesh = new Mesh { name = first.Flat ? "Merged" : "Merged " + first.Material.name };
                group.Owned.Add(mesh);
                if (built.Positions.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = built.Positions;
                mesh.normals = built.Normals;
                mesh.uv = built.Uvs;
                mesh.colors = built.Colors;
                mesh.triangles = built.Indices;
                if (built.Tangents) mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                var material = new Material(first.Material) { name = mesh.name };
                group.Owned.Add(material);
                material.SetColor("_Color", Color.white);   // The vertices have it.
                if (first.Flat) material.shader = _flat;
                group.Shown = new GameObject(mesh.name);
                group.Shown.transform.SetParent(_parent, false);
                group.Shown.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = group.Shown.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                group.Renderer = renderer;
                if (group.Wide) renderer.probeAnchor = _outside;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
                foreach (var p in group.Parts) p.Renderer.enabled = false;
                _groups.Add(group);
                yield return WorldLoader.MayGoOn;
            }
        }

        /// <summary>Things in rooms aren't worth drawing from this far away, in metres: a chair is a few points large, at night, behind glass or walls.</summary>
        private const float Far = 50;

        /// <summary>Leaves out what is in rooms far from every camera. Call it now and then; `all` shows everything, for reflection pictures.</summary>
        public void Look(bool all)
        {
            var eyes = new Eyes(all);
            foreach (var group in _groups)
            {
                if (!group.Inside) continue;
                // Once shown, it goes a little later than it came.
                var near = eyes.Near(group.Renderer.bounds, Far + (group.Renderer.enabled ? 5 : 0));
                if (group.Renderer.enabled != near) group.Renderer.enabled = near;
            }
        }

        private static Built Together((Part part, Matrix4x4 place)[] from)
        {
            var count = from.Sum(f => f.part.Shape.Positions.Length);
            var to = new Built
            {
                Positions = new Vector3[count], Normals = new Vector3[count], Uvs = new Vector2[count], Colors = new Color[count],
                Indices = new int[from.Sum(f => f.part.Shape.Indices.Length)], Tangents = from.Any(f => f.part.Shape.Tangents),
            };
            int at = 0, next = 0;
            foreach (var (part, place) in from)
            {
                var s = part.Shape;
                for (var i = 0; i < s.Positions.Length; i++)
                {
                    to.Positions[at + i] = place.MultiplyPoint3x4(s.Positions[i]);
                    to.Normals[at + i] = Normals.Unit(place.MultiplyVector(s.Normals[i]));
                    to.Uvs[at + i] = part.Flat ? part.Finish : s.Uvs[i];
                    to.Colors[at + i] = part.Color * s.Colors[i];
                }
                foreach (var i in s.Indices) to.Indices[next++] = at + i;
                at += s.Positions.Length;
            }
            return to;
        }

        /// <summary>Shows an asset and those merged with it on their own again, before it changes.</summary>
        public void Split(string asset)
        {
            foreach (var group in _groups.Where(g => g.Parts.Any(p => p.Asset == asset)).ToArray())
            {
                foreach (var p in group.Parts) if (p.Renderer != null) p.Renderer.enabled = true;
                Free(group);
                _groups.Remove(group);
            }
        }

        private static void Free(Group group)
        {
            if (group.Shown != null) { group.Shown.SetActive(false); UnityEngine.Object.Destroy(group.Shown); }
            foreach (var o in group.Owned) if (o != null) UnityEngine.Object.Destroy(o);
        }

        /// <summary>Unity keeps meshes and materials until they are destroyed one by one.</summary>
        public void Destroy()
        {
            foreach (var group in _groups) Free(group);
            _groups.Clear();
        }
    }
}
