using System;
using System.IO;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>A map's world.json (contracts/world.schema.json).</summary>
    public sealed class WorldInfo
    {
        public const int Format = 1;
        /// <summary>In front of every map id, so a map can never take one of the game's own environment ids.</summary>
        public const string IdPrefix = "cw_";

        public string id, name, collision;
        public Spawn spawn;
        public Box bounds;
        public bool closed;
        public Visual[] visuals;
        /// <summary>Rooms that get reflections of their own; empty when the map doesn't list any.</summary>
        public Box[] reflections;
        public Lighting light;
        /// <summary>Null when the map has none: then everything around it has the colour light.background.</summary>
        public SkyInfo sky;
        /// <summary>Null when the map has none.</summary>
        public FogInfo fog;
        /// <summary>Where the radio signal ends. Null when the map has none: then it reaches everywhere.</summary>
        public SignalEdge signal;

        public string Folder;
        public string EnvironmentId => IdPrefix + id;

        public sealed class Spawn { public float[] position; public float yaw; }
        public sealed class Box
        {
            public float[] min, max;
            public Bounds Bounds { get { var b = new Bounds(); b.SetMinMax(Vector(min), Vector(max)); return b; } }

            internal static Box Read(JsonValue json, string name)
            {
                var box = new Box { min = json["min"].Floats(3), max = json["max"].Floats(3) };
                for (var i = 0; i < 3; i++) if (!(box.max[i] >= box.min[i])) throw new InvalidDataException($"{name}.max is below {name}.min");
                return box;
            }
        }
        /// <summary>A ball, or a tube when its ends differ. The colour is as bright as the lamp, so far above 1.</summary>
        public sealed class Visual { public string type, file; public int count; }
        public sealed class SkyInfo { public string file; public float turn, strength; }
        public sealed class FogInfo { public float[] color; public float density; }
        public sealed class Lighting { public float[] ambient, background; public float sun, sunPitch, sunYaw; }

        public Vector3 SpawnPosition => Vector(spawn.position);
        public Quaternion SpawnRotation => Quaternion.Euler(0, spawn.yaw, 0);
        public Bounds Bounds => bounds.Bounds;

        public static Vector3 Vector(float[] v) => new Vector3(v[0], v[1], v[2]);
        public static Color Color(float[] v) => new Color(v[0], v[1], v[2]);

        /// <summary>Reads and checks a map folder. Throws with a message a map author can act on.</summary>
        public static WorldInfo Read(string folder)
        {
            var json = JsonValue.Parse(File.ReadAllText(Path.Combine(folder, "world.json")));
            var format = json["format"].Int;
            if (format != Format) throw new InvalidDataException($"map format {format}; this mod reads format {Format}. Import the map again");
            JsonValue spawn = json["spawn"], light = json["light"];
            var info = new WorldInfo
            {
                id = json["id"].Text, name = json["name"].Text, collision = json["collision"].Text, closed = json["closed"].Bool,
                spawn = new Spawn { position = spawn["position"].Floats(3), yaw = spawn["yaw"].Float },
                bounds = Box.Read(json["bounds"], "bounds"),
                reflections = json.Has("reflections") ? Array.ConvertAll(json["reflections"].Items, b => Box.Read(b, "reflections")) : new Box[0],
                visuals = Array.ConvertAll(json["visuals"].Items, v => new Visual { type = v["type"].Text, file = v["file"].Text, count = v["count"].Int }),
                light = new Lighting
                {
                    ambient = light["ambient"].Floats(3), background = light["background"].Floats(3), sun = light["sun"].Float,
                    sunPitch = light["sunPitch"].Float, sunYaw = light["sunYaw"].Float,
                },
            };
            if (json.Has("sky")) { var sky = json["sky"]; info.sky = new SkyInfo { file = sky["file"].Text, turn = sky["turn"].Float, strength = sky["strength"].Float }; }
            if (json.Has("fog")) { var fog = json["fog"]; info.fog = new FogInfo { color = fog["color"].Floats(3), density = fog["density"].Float }; }
            if (json.Has("signal"))
            {
                var signal = json["signal"];
                info.signal = new SignalEdge(Array.ConvertAll(signal["outline"].Items, c => c.Floats(2)), signal["top"].Float, signal["fade"].Float);
            }
            if (!IsPlainId(info.id)) throw new InvalidDataException("id must be made of a-z, 0-9 and -");
            if (info.visuals.Length == 0) throw new InvalidDataException("the map has nothing to show (visuals is empty)");
            info.Folder = Path.GetFullPath(folder);
            if (string.IsNullOrEmpty(info.name)) info.name = info.id;
            info.PathOf(info.collision);
            foreach (var v in info.visuals) info.PathOf(v.file);
            if (info.sky != null) info.PathOf(info.sky.file);
            return info;
        }

        /// <summary>A file of this map. Refuses names that lead out of its folder: maps come from other people.</summary>
        public string PathOf(string file)
        {
            var path = Path.GetFullPath(Path.Combine(Folder, file ?? ""));
            if (string.IsNullOrEmpty(file) || !path.StartsWith(Folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException($"'{file}' is not a file inside the map's folder");
            if (!File.Exists(path)) throw new FileNotFoundException($"the map has no {file}");
            return path;
        }

        public static bool IsPlainId(string id)
        {
            if (id.Length == 0) return false;
            foreach (var c in id) if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-')) return false;
            return true;
        }
    }
}
