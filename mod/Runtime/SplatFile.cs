using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>One splat as stored in splats.bin and read by the shader: 32 bytes.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Splat
    {
        public Vector3 Position;
        public Color32 Color;
        public uint RotationXY, RotationZW;  // Signed 16-bit each.
        public uint ScaleXY, ScaleZ;         // Half floats.
    }

    public static class SplatFile
    {
        public const int Stride = 32;

        /// <summary>Safe on any thread.</summary>
        public static Splat[] Read(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                Span<byte> head = stackalloc byte[16];
                Fill(file, head);
                if (head[0] != 'C' || head[1] != 'W' || head[2] != 'S' || head[3] != 'P' || BitConverter.ToInt32(head.Slice(4)) != 1
                    || BitConverter.ToInt32(head.Slice(12)) != Stride)
                    throw new InvalidDataException("splats.bin is not a file this mod can read");
                var count = BitConverter.ToInt32(head.Slice(8));
                if (count <= 0 || 16 + (long)count * Stride > file.Length) throw new InvalidDataException("splats.bin is cut short");
                var splats = new Splat[count];
                // In pieces, because a span of bytes can't be longer than 2 GB.
                for (var i = 0; i < count; i += 1 << 20)
                    Fill(file, MemoryMarshal.AsBytes(splats.AsSpan(i, Math.Min(1 << 20, count - i))));
                return splats;
            }
        }

        private static void Fill(Stream stream, Span<byte> target)
        {
            while (target.Length > 0)
            {
                var n = stream.Read(target);
                if (n <= 0) throw new EndOfStreamException("splats.bin is cut short");
                target = target.Slice(n);
            }
        }
    }
}
