using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>Reads the importer's mesh files (tools/cwimport/meshfile.py). Safe on any thread.</summary>
    public sealed class MeshFile
    {
        public sealed class MaterialInfo
        {
            public string name, texture, emissionTexture, mode;
            /// <summary>From .glb assets only; null when there is none.</summary>
            public string normalTexture, metallicRoughnessTexture, occlusionTexture;
            public float[] color, emission;
            public float metallic, smoothness, cutoff, normalScale = 1;
            public bool doubleSided;
            /// <summary>A looping film, for .glb assets only: columns, rows, number of frames, frames per second. Null when there is none.</summary>
            public float[] flipbook;

            public MaterialInfo() { }

            public MaterialInfo(JsonValue j)
            {
                name = j["name"].Text; texture = j["texture"].Text; emissionTexture = j["emissionTexture"].Text; mode = j["mode"].Text;
                color = j["color"].Floats(4); emission = j["emission"].Floats(3);
                metallic = j["metallic"].Float; smoothness = j["smoothness"].Float; cutoff = j["cutoff"].Float;
                doubleSided = j["doubleSided"].Bool;
            }
        }

        public sealed class Primitive
        {
            public string Name;
            public int Material;
            public Vector3[] Positions, Normals;
            public Vector2[] Uvs;
            public Color32[] Colors;
            public int[] Indices;
            /// <summary>Whether the material's normal map needs the mesh to have tangents.</summary>
            public bool Tangents;

            /// <summary>Main thread only.</summary>
            public Mesh ToMesh(bool keepReadable)
            {
                var mesh = new Mesh { name = Name };
                if (Positions.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = Positions;
                if (Normals != null) mesh.normals = Normals;
                if (Uvs != null) mesh.uv = Uvs;
                if (Colors != null) mesh.colors32 = Colors;
                mesh.triangles = Indices;
                if (Tangents) mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                if (!keepReadable) mesh.UploadMeshData(true);
                return mesh;
            }
        }

        public Primitive[] Primitives;
        public MaterialInfo[] Materials;
        /// <summary>From .glb assets only: what to collide with, and the pictures inside the file.</summary>
        public Primitive Collision;
        public Dictionary<string, byte[]> Images;
        /// <summary>Pictures.Hash of each of them, made where there is time for it.</summary>
        public Dictionary<string, string> ImageKeys;

        public static MeshFile Read(string path)
        {
            var data = File.ReadAllBytes(path);
            if (data.Length < 12 || Encoding.ASCII.GetString(data, 0, 4) != "CWMS" || BitConverter.ToInt32(data, 4) != 1)
                throw new InvalidDataException($"{Path.GetFileName(path)} is not a mesh file this mod can read");
            var length = BitConverter.ToInt32(data, 8);
            if (length < 0 || length > data.Length - 12) throw new InvalidDataException($"{Path.GetFileName(path)} is cut short");
            var head = JsonValue.Parse(Encoding.UTF8.GetString(data, 12, length));
            var start = 12 + length;
            var entries = head["primitives"].Items;
            if (entries.Length == 0) throw new InvalidDataException($"{Path.GetFileName(path)} has no surfaces in it");
            var file = new MeshFile { Materials = Array.ConvertAll(head["materials"].Items, m => new MaterialInfo(m)), Primitives = new Primitive[entries.Length] };
            for (var i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                int vertices = e["vertices"].Int, normals = e["normalsAt"].Int, uvs = e["uvsAt"].Int, colors = e["colorsAt"].Int;
                var p = file.Primitives[i] = new Primitive
                {
                    Name = e["name"].Text, Material = e["material"].Int,
                    Positions = Copy<Vector3>(data, start, e["positionsAt"].Int, vertices),
                    Indices = Copy<int>(data, start, e["indicesAt"].Int, e["indices"].Int),
                    Normals = normals < 0 ? null : Copy<Vector3>(data, start, normals, vertices),
                    Uvs = uvs < 0 ? null : Copy<Vector2>(data, start, uvs, vertices),
                    Colors = colors < 0 ? null : Copy<Color32>(data, start, colors, vertices),
                };
                foreach (var index in p.Indices)
                    if ((uint)index >= (uint)vertices) throw new InvalidDataException($"{Path.GetFileName(path)} points at a vertex it doesn't have");
                if (p.Normals != null) CustomWorlds.Normals.Fill(p.Positions, p.Indices, p.Normals);
            }
            return file;
        }

        private static T[] Copy<T>(byte[] data, int start, int at, int count) where T : struct
        {
            var bytes = (long)count * Marshal.SizeOf<T>();
            if (count < 0 || at < 0 || (long)start + at + bytes > data.Length) throw new InvalidDataException("mesh file is cut short");
            var result = new T[count];
            data.AsSpan(start + at, (int)bytes).CopyTo(MemoryMarshal.AsBytes(result.AsSpan()));
            return result;
        }
    }
}
