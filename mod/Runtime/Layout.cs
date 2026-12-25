using System;
using System.IO;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>A map's layout.json (contracts/layout.schema.json): which assets stand where, and which parts of the scan are hidden.</summary>
    public sealed class Layout
    {
        public const string FileName = "layout.json";
        public static readonly Layout Empty = new Layout();

        public Placement[] Place = Array.Empty<Placement>();
        public Box[] Hide = Array.Empty<Box>();
        /// <summary>The hidden boxes as text, to see whether they changed.</summary>
        public string HideKey = "";

        public sealed class Placement { public string Asset; public Vector3 Position, Rotation; public float Scale = 1; }

        public readonly struct Box
        {
            public readonly Vector3 Center, Half;
            public readonly float Yaw;
            /// <summary>The scan has a hole where the hidden thing stood; this puts solid ground at the box's bottom.</summary>
            public readonly bool Ground;
            private readonly float _cos, _sin;

            public Box(Vector3 center, Vector3 size, float yaw, bool ground)
            {
                Center = center; Half = size / 2; Yaw = yaw; Ground = ground;
                _cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
                _sin = Mathf.Sin(yaw * Mathf.Deg2Rad);
            }

            /// <summary>Seen from the box: its middle is 0 and its sides are along the axes.</summary>
            public Vector3 ToLocal(Vector3 p) { p -= Center; return new Vector3(p.x * _cos - p.z * _sin, p.y, p.x * _sin + p.z * _cos); }
            public Vector3 ToWorld(Vector3 p) => new Vector3(p.x * _cos + p.z * _sin, p.y, p.z * _cos - p.x * _sin) + Center;

            public bool Contains(Vector3 p)
            {
                p = ToLocal(p);
                return Mathf.Abs(p.x) <= Half.x && Mathf.Abs(p.y) <= Half.y && Mathf.Abs(p.z) <= Half.z;
            }
        }

        /// <summary>Safe on any thread. A map without the file has an empty layout.</summary>
        public static Layout Read(string folder)
        {
            var path = Path.Combine(folder, FileName);
            if (!File.Exists(path)) return Empty;
            try
            {
                var json = JsonValue.Parse(File.ReadAllText(path));
                if (json["format"].Int != 1) throw new InvalidDataException($"format {json["format"].Int}; this mod reads format 1");
                var layout = new Layout
                {
                    Place = Array.ConvertAll(json["place"].Items, p => new Placement
                    {
                        Asset = p["asset"].Text, Position = WorldInfo.Vector(p["position"].Floats(3)),
                        Rotation = p.Has("rotation") ? WorldInfo.Vector(p["rotation"].Floats(3)) : Vector3.zero,
                        Scale = p.Has("scale") ? p["scale"].Float : 1,
                    }),
                    Hide = Array.ConvertAll(json["hide"].Items, b => new Box(WorldInfo.Vector(b["center"].Floats(3)), WorldInfo.Vector(b["size"].Floats(3)),
                        b.Has("yaw") ? b["yaw"].Float : 0, b.Has("ground") && b["ground"].Bool)),
                };
                foreach (var p in layout.Place)
                {
                    if (!WorldInfo.IsPlainId(p.Asset)) throw new InvalidDataException($"asset '{p.Asset}': an id is made of a-z, 0-9 and -");
                    if (!(p.Scale > 0)) throw new InvalidDataException($"{p.Asset}: scale must be above 0");
                }
                foreach (var b in layout.Hide) layout.HideKey += $"{b.Center:R}{b.Half:R}{b.Yaw:R}{b.Ground};";
                return layout;
            }
            catch (InvalidDataException e) { throw new InvalidDataException($"{FileName}: {e.Message}"); }
        }
    }
}
