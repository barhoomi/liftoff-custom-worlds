using System;
using System.IO;

namespace CustomWorlds
{
    /// <summary>Where a map's radio signal ends: full inside an outline seen from above and below a height, and gone some metres outside.
    /// Only plain numbers, so tests/SignalEdge can run it without Unity.</summary>
    public sealed class SignalEdge
    {
        private readonly float[][] _outline;
        private readonly float _top, _fade;

        /// <summary>The corners are [x, z], in order; it doesn't matter which way round.</summary>
        public SignalEdge(float[][] outline, float top, float fade)
        {
            if (outline.Length < 3) throw new InvalidDataException("signal.outline needs at least 3 corners");
            if (!(fade > 0)) throw new InvalidDataException("signal.fade must be above 0");
            _outline = outline; _top = top; _fade = fade;
        }

        /// <summary>From 1, full, to 0.</summary>
        public float At(float x, float y, float z)
        {
            double aside = Outside(x, z), above = Math.Max(0, y - _top);
            return (float)Math.Max(0, 1 - Math.Sqrt(aside * aside + above * above) / _fade);
        }

        /// <summary>Metres to the outline from outside it, 0 inside.</summary>
        private double Outside(float x, float z)
        {
            var inside = false;
            var best = double.MaxValue;
            for (int i = 0, j = _outline.Length - 1; i < _outline.Length; j = i++)
            {
                double ax = _outline[j][0], az = _outline[j][1], bx = _outline[i][0], bz = _outline[i][1];
                if (az > z != bz > z && x < (bx - ax) * (z - az) / (bz - az) + ax) inside = !inside;
                double dx = bx - ax, dz = bz - az, length = dx * dx + dz * dz;
                var t = length > 0 ? Math.Min(1, Math.Max(0, ((x - ax) * dx + (z - az) * dz) / length)) : 0;
                double ex = ax + t * dx - x, ez = az + t * dz - z;
                best = Math.Min(best, ex * ex + ez * ez);
            }
            return inside ? 0 : Math.Sqrt(best);
        }
    }
}
