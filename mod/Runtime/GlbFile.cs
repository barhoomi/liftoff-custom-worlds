using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Reads a .glb as Blender exports it, so an asset needs no step between exporting it and seeing it in the game. Everything
    /// ends up in Unity space (Z mirrored), merged per material. Objects whose name starts with "collision" are not drawn: they
    /// are what the asset collides with. Without any, that is the visible model. Objects whose name starts with "tile" are pieces of
    /// something wide and stay apart, so that those out of sight are skipped. Safe on any thread.
    /// </summary>
    public sealed class GlbFile
    {
        private readonly JsonValue _json;
        private readonly byte[] _data;
        private readonly int _bin, _binLength;

        private sealed class Part
        {
            public readonly List<Vector3> Positions = new List<Vector3>(), Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Color32> Colors = new List<Color32>();
            public readonly List<int> Indices = new List<int>();
        }

        public static MeshFile Read(string path)
        {
            var name = Path.GetFileName(path);
            try { return new GlbFile(File.ReadAllBytes(path)).Convert(); }
            catch (InvalidDataException e) { throw new InvalidDataException($"{name}: {e.Message}"); }
            catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException) { throw new InvalidDataException($"{name} is damaged or not finished"); }
        }

        private GlbFile(byte[] data)
        {
            _data = data;
            if (data.Length < 20 || BitConverter.ToUInt32(data, 0) != 0x46546C67 || BitConverter.ToInt32(data, 4) != 2) throw new InvalidDataException("not a .glb file");
            if (BitConverter.ToUInt32(data, 8) > data.Length) throw new InvalidDataException("the file is cut short");
            var length = BitConverter.ToInt32(data, 12);
            _json = JsonValue.Parse(Encoding.UTF8.GetString(data, 20, length));
            var next = 20 + length;
            if (next + 8 <= data.Length) { _binLength = BitConverter.ToInt32(data, next); _bin = next + 8; }
            if (_bin + (long)_binLength > data.Length) throw new InvalidDataException("the file is cut short");
        }

        private static JsonValue[] List(JsonValue j, string key) => j.Has(key) ? j[key].Items : Array.Empty<JsonValue>();
        private static float Number(JsonValue j, string key, float usual) => j.Has(key) ? j[key].Float : usual;
        private static string Name(JsonValue j) => j.Has("name") ? j["name"].Text : "";

        private MeshFile Convert()
        {
            foreach (var e in List(_json, "extensionsRequired"))
                if (e.Text != "KHR_texture_transform" && e.Text != "KHR_materials_emissive_strength")
                    throw new InvalidDataException($"uses {e.Text}, which isn't supported; export it without compression");
            var file = new MeshFile { Images = new Dictionary<string, byte[]>() };
            var materials = List(_json, "materials");
            file.Materials = new MeshFile.MaterialInfo[materials.Length];
            var uvs = new Matrix4x4[materials.Length + 1];
            uvs[materials.Length] = Matrix4x4.identity;
            for (var i = 0; i < materials.Length; i++) file.Materials[i] = Material(materials[i], file.Images, out uvs[i]);

            var nodes = List(_json, "nodes");
            var parts = new SortedDictionary<(int material, string tile), Part>();
            var collision = new Part();
            var scenes = List(_json, "scenes");
            if (scenes.Length == 0) throw new InvalidDataException("has no scene in it");
            foreach (var n in List(scenes[_json.Has("scene") ? _json["scene"].Int : 0], "nodes")) Walk(nodes, n.Int, Matrix4x4.identity, false, "", parts, collision, uvs, 0);
            if (parts.Count == 0) throw new InvalidDataException("has no surfaces in it");
            file.Primitives = new MeshFile.Primitive[parts.Count];
            var at = 0;
            foreach (var pair in parts)
            {
                var p = pair.Value;
                var material = pair.Key.material == materials.Length ? -1 : pair.Key.material;
                file.Primitives[at++] = new MeshFile.Primitive
                {
                    Name = material < 0 ? "no material" : file.Materials[material].name, Material = material, Positions = p.Positions.ToArray(),
                    Normals = p.Normals.ToArray(), Uvs = p.Uvs.ToArray(), Colors = p.Colors.ToArray(), Indices = p.Indices.ToArray(),
                    Tangents = material >= 0 && file.Materials[material].normalTexture != null,
                };
            }
            if (collision.Indices.Count == 0)
            {
                foreach (var p in parts.Values)
                {
                    var first = collision.Positions.Count;
                    collision.Positions.AddRange(p.Positions);
                    foreach (var i in p.Indices) collision.Indices.Add(first + i);
                }
            }
            file.Collision = Solid(collision);
            file.ImageKeys = new Dictionary<string, string>();
            foreach (var image in file.Images) file.ImageKeys.Add(image.Key, Pictures.Hash(image.Value));
            return file;
        }

        private static MeshFile.Primitive Solid(Part p) =>
            new MeshFile.Primitive { Name = "collision", Material = -1, Positions = p.Positions.ToArray(), Indices = p.Indices.ToArray() };

        private void Walk(JsonValue[] nodes, int index, Matrix4x4 parent, bool solid, string tile, SortedDictionary<(int, string), Part> parts, Part collision, Matrix4x4[] uvs, int depth)
        {
            if (depth > 64) throw new InvalidDataException("objects are nested too deeply");
            var node = nodes[index];
            Matrix4x4 local;
            if (node.Has("matrix"))
            {
                var m = node["matrix"].Floats(16);
                local = new Matrix4x4();
                for (var i = 0; i < 16; i++) local[i] = m[i];     // Both keep columns together.
            }
            else
            {
                var t = node.Has("translation") ? node["translation"].Floats(3) : new[] { 0f, 0, 0 };
                var r = node.Has("rotation") ? node["rotation"].Floats(4) : new[] { 0f, 0, 0, 1 };
                var s = node.Has("scale") ? node["scale"].Floats(3) : new[] { 1f, 1, 1 };
                local = Matrix4x4.TRS(new Vector3(t[0], t[1], t[2]), new Quaternion(r[0], r[1], r[2], r[3]), new Vector3(s[0], s[1], s[2]));
            }
            var world = parent * local;
            solid |= Name(node).StartsWith("collision", StringComparison.OrdinalIgnoreCase);
            if (Name(node).StartsWith("tile ", StringComparison.OrdinalIgnoreCase)) tile = Name(node);
            if (node.Has("mesh"))
                foreach (var p in _json["meshes"].Items[node["mesh"].Int]["primitives"].Items)
                {
                    if (p.Has("mode") && p["mode"].Int != 4) continue;  // Loose points and lines.
                    var material = p.Has("material") ? p["material"].Int : uvs.Length - 1;
                    var part = collision;
                    if (!solid && !parts.TryGetValue((material, tile), out part)) parts.Add((material, tile), part = new Part());
                    Append(p, world, part, uvs[material]);
                }
            foreach (var c in List(node, "children")) Walk(nodes, c.Int, world, solid, tile, parts, collision, uvs, depth + 1);
        }

        private void Append(JsonValue primitive, Matrix4x4 world, Part to, Matrix4x4 uvTransform)
        {
            var attributes = primitive["attributes"];
            var positions = Read(attributes["POSITION"].Int, out _);
            var count = positions.Length / 3;
            var indices = primitive.Has("indices") ? Array.ConvertAll(Read(primitive["indices"].Int, out _, false), f => (int)f) : null;
            if (indices == null) { indices = new int[count]; for (var i = 0; i < count; i++) indices[i] = i; }
            var first = to.Positions.Count;
            for (var i = 0; i < count; i++) to.Positions.Add(Mirror(world.MultiplyPoint3x4(new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]))));

            // Mirroring turns triangles around; an object mirrored in Blender turns them around once more.
            var flip = world.determinant > 0;
            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count) throw new InvalidDataException("points at a vertex it doesn't have");
                to.Indices.Add(first + a);
                to.Indices.Add(first + (flip ? c : b));
                to.Indices.Add(first + (flip ? b : c));
            }

            if (attributes.Has("NORMAL"))
            {
                var normals = Read(attributes["NORMAL"].Int, out _);
                var turn = world.inverse.transpose;
                for (var i = 0; i < count; i++) to.Normals.Add(Normals.Unit(Mirror(turn.MultiplyVector(new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2])))));
            }
            else
            {
                var sums = new Vector3[count];
                for (var i = to.Indices.Count - indices.Length / 3 * 3; i < to.Indices.Count; i += 3)
                {
                    int a = to.Indices[i], b = to.Indices[i + 1], c = to.Indices[i + 2];
                    var n = Vector3.Cross(to.Positions[b] - to.Positions[a], to.Positions[c] - to.Positions[a]);
                    sums[a - first] += n; sums[b - first] += n; sums[c - first] += n;
                }
                foreach (var n in sums) to.Normals.Add(Normals.Unit(n));
            }
            Normals.Fill(to.Positions, to.Indices, to.Normals, first, to.Indices.Count - indices.Length / 3 * 3);

            var uv = attributes.Has("TEXCOORD_0") ? Read(attributes["TEXCOORD_0"].Int, out _) : null;
            for (var i = 0; i < count; i++)
            {
                var at = uv == null ? Vector3.zero : uvTransform.MultiplyPoint3x4(new Vector3(uv[i * 2], uv[i * 2 + 1], 0));
                to.Uvs.Add(new Vector2(at.x, 1 - at.y));     // glTF counts from the top of a picture, Unity from the bottom.
            }
            var size = 0;
            var colors = attributes.Has("COLOR_0") ? Read(attributes["COLOR_0"].Int, out size) : null;
            for (var i = 0; i < count; i++)
                to.Colors.Add(colors == null ? new Color32(255, 255, 255, 255)
                    : (Color32)new Color(colors[i * size], colors[i * size + 1], colors[i * size + 2], size == 4 ? colors[i * size + 3] : 1));
        }

        private static Vector3 Mirror(Vector3 v) => new Vector3(v.x, v.y, -v.z);

        private float[] Read(int accessor, out int size, bool scaled = true)
        {
            var a = _json["accessors"].Items[accessor];
            if (a.Has("sparse") || !a.Has("bufferView")) throw new InvalidDataException("uses sparse data, which isn't supported");
            var view = _json["bufferViews"].Items[a["bufferView"].Int];
            var type = a["componentType"].Int;
            var bytes = type == 5126 || type == 5125 ? 4 : type == 5123 || type == 5122 ? 2 : 1;
            var kind = a["type"].Text;
            size = kind == "SCALAR" ? 1 : kind == "VEC2" ? 2 : kind == "VEC3" ? 3 : kind == "VEC4" ? 4 : throw new InvalidDataException($"unexpected {kind} data");
            var stride = view.Has("byteStride") ? view["byteStride"].Int : bytes * size;
            var count = a["count"].Int;
            var start = _bin + (view.Has("byteOffset") ? view["byteOffset"].Int : 0) + (a.Has("byteOffset") ? a["byteOffset"].Int : 0);
            if (count < 0 || start < _bin || stride < 1 || start + (long)stride * (count - 1) + bytes * size > _bin + (long)_binLength) throw new InvalidDataException("the file is cut short");
            var result = new float[count * size];
            for (var i = 0; i < count; i++)
                for (var j = 0; j < size; j++)
                {
                    var at = start + i * stride + j * bytes;
                    switch (type)
                    {
                        case 5126: result[i * size + j] = BitConverter.ToSingle(_data, at); break;
                        case 5125:
                            var whole = BitConverter.ToUInt32(_data, at);
                            if (whole > 1 << 24) throw new InvalidDataException("has an object with more than 16 million vertices");  // A float holds no more.
                            result[i * size + j] = whole;
                            break;
                        case 5123: result[i * size + j] = BitConverter.ToUInt16(_data, at) / (scaled ? 65535f : 1); break;
                        case 5121: result[i * size + j] = _data[at] / (scaled ? 255f : 1); break;
                        default: throw new InvalidDataException($"unexpected number type {type}");
                    }
                }
            return result;
        }

        private MeshFile.MaterialInfo Material(JsonValue m, Dictionary<string, byte[]> images, out Matrix4x4 uv)
        {
            var moved = Matrix4x4.identity;
            var found = false;
            string Texture(JsonValue from, string key)
            {
                if (!from.Has(key)) return null;
                var use = from[key];
                if (!found)
                {
                    // One transform for the whole material: the first texture's.
                    found = true;
                    if (use.Has("extensions") && use["extensions"].Has("KHR_texture_transform"))
                    {
                        var t = use["extensions"]["KHR_texture_transform"];
                        var offset = t.Has("offset") ? t["offset"].Floats(2) : new[] { 0f, 0 };
                        var scale = t.Has("scale") ? t["scale"].Floats(2) : new[] { 1f, 1 };
                        if (Number(t, "rotation", 0) != 0) throw new InvalidDataException("turns a texture in its material; turn it in the UV map instead");
                        moved.SetRow(0, new Vector4(scale[0], 0, 0, offset[0]));
                        moved.SetRow(1, new Vector4(0, scale[1], 0, offset[1]));
                    }
                }
                var image = _json["textures"].Items[use["index"].Int]["source"].Int;
                var name = "image" + image;
                if (images.ContainsKey(name)) return name;
                var source = _json["images"].Items[image];
                if (!source.Has("bufferView")) throw new InvalidDataException("has a picture outside the file; export as a single .glb");
                var view = _json["bufferViews"].Items[source["bufferView"].Int];
                var bytes = new byte[view["byteLength"].Int];
                Array.Copy(_data, _bin + (view.Has("byteOffset") ? view["byteOffset"].Int : 0), bytes, 0, bytes.Length);
                images.Add(name, bytes);
                return name;
            }

            var info = new MeshFile.MaterialInfo { name = Name(m), color = new[] { 1f, 1, 1, 1 }, emission = new[] { 0f, 0, 0 }, metallic = 1, smoothness = 0, normalScale = 1 };
            if (m.Has("pbrMetallicRoughness"))
            {
                var p = m["pbrMetallicRoughness"];
                if (p.Has("baseColorFactor")) info.color = p["baseColorFactor"].Floats(4);
                info.texture = Texture(p, "baseColorTexture");
                info.metallic = Number(p, "metallicFactor", 1);
                info.smoothness = 1 - Number(p, "roughnessFactor", 1);
                info.metallicRoughnessTexture = Texture(p, "metallicRoughnessTexture");
            }
            info.normalTexture = Texture(m, "normalTexture");
            if (info.normalTexture != null) info.normalScale = Number(m["normalTexture"], "scale", 1);
            info.occlusionTexture = Texture(m, "occlusionTexture");
            info.emissionTexture = Texture(m, "emissiveTexture");
            if (m.Has("emissiveFactor")) info.emission = m["emissiveFactor"].Floats(3);
            if (m.Has("extensions") && m["extensions"].Has("KHR_materials_emissive_strength"))
            {
                var strength = Number(m["extensions"]["KHR_materials_emissive_strength"], "emissiveStrength", 1);
                for (var i = 0; i < 3; i++) info.emission[i] *= strength;
            }
            var mode = m.Has("alphaMode") ? m["alphaMode"].Text : "OPAQUE";
            info.mode = mode == "MASK" ? "cutout" : mode == "BLEND" ? "transparent" : "opaque";
            if (m.Has("extras") && m["extras"].Has("frosted") && m["extras"]["frosted"].Bool) info.mode = "frosted";
            if (m.Has("extras") && m["extras"].Has("glossy") && m["extras"]["glossy"].Bool) info.mode = "glossy";
            info.cutoff = Number(m, "alphaCutoff", 0.5f);
            info.doubleSided = m.Has("doubleSided") && m["doubleSided"].Bool;
            if (m.Has("extras") && m["extras"].Has("flipbook"))
            {
                var f = m["extras"]["flipbook"];
                info.flipbook = new[] { f["columns"].Int, f["rows"].Int, f["count"].Int, f["fps"].Float };
                if (info.flipbook[0] < 1 || info.flipbook[1] < 1 || info.flipbook[2] < 1 || info.flipbook[2] > info.flipbook[0] * info.flipbook[1] || !(info.flipbook[3] > 0))
                    throw new InvalidDataException($"has a flipbook in material {info.name} whose numbers don't fit together");
            }
            uv = moved;
            return info;
        }
    }
}
