using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Keeps splats ordered far to near on its own thread. It orders by distance rather than by depth, so turning the
    /// camera never needs a new order: only moving does. That matters for a drone, which turns far faster than it travels.
    /// </summary>
    public sealed class SplatSorter : IDisposable
    {
        private const int DroppedBits = 12;                              // Leaves 2048 steps for each doubling.
        private const int Farthest = (127 + 24) << (23 - DroppedBits);   // Squared metres: 2^24 is 4 km away,
        private const int Buckets = 32 << (23 - DroppedBits);            // and 32 doublings below that is 6 cm.
        private readonly Vector3[] _positions;
        private readonly ushort[] _keys;
        private readonly int[][] _counts;
        private readonly int _workers;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly object _gate = new object();
        private uint[] _back, _ready, _shown;
        private Vector3 _wanted;
        private bool _hasWanted, _stop;

        public int LastMilliseconds { get; private set; }
        public int Sorts { get; private set; }
        public Exception Failure { get; private set; }

        public SplatSorter(Vector3[] positions)
        {
            _positions = positions;
            _keys = new ushort[positions.Length];
            _back = new uint[positions.Length];
            _shown = new uint[positions.Length];
            _workers = Mathf.Clamp(System.Environment.ProcessorCount / 4, 1, 4);
            _counts = new int[_workers][];
            for (var i = 0; i < _workers; i++) _counts[i] = new int[Buckets];
            new Thread(Work) { IsBackground = true, Name = "CustomWorlds splat sort", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
        }

        /// <summary>Asks for an order seen from here. A newer request replaces one that hasn't started.</summary>
        public void Request(Vector3 eye)
        {
            lock (_gate) { _wanted = eye; _hasWanted = true; }
            _wake.Set();
        }

        /// <summary>The newest finished order, once. It stays valid until the next call that returns true.</summary>
        public bool TryTake(out uint[] order)
        {
            lock (_gate)
            {
                order = _ready;
                if (order == null) return false;
                _ready = null;
                var spare = _shown;
                _shown = order;
                if (_back == null) _back = spare; else _spare = spare;
                return true;
            }
        }
        private uint[] _spare;

        private void Work()
        {
            try
            {
                while (true)
                {
                    _wake.WaitOne();
                    Vector3 eye;
                    uint[] target;
                    lock (_gate)
                    {
                        if (_stop) return;
                        if (!_hasWanted) continue;
                        if (_back == null) { _back = _spare; _spare = null; }
                        if (_back == null)
                        {
                            // Both other buffers are in use: take back the finished one nobody has shown yet.
                            _back = _ready;
                            _ready = null;
                        }
                        eye = _wanted;
                        _hasWanted = false;
                        target = _back;
                    }
                    var started = System.Diagnostics.Stopwatch.StartNew();
                    Sort(eye, target);
                    lock (_gate)
                    {
                        LastMilliseconds = (int)started.ElapsedMilliseconds;
                        Sorts++;
                        if (_ready != null) _spare = _ready;
                        _ready = target;
                        _back = null;
                    }
                }
            }
            catch (Exception e) { Failure = e; }
        }

        /// <summary>
        /// Writes the indices of all splats into order, farthest first. A counting sort on the top bits of the squared
        /// distance as a float, which are its logarithm in small steps: 0.02% of the distance, or 2 mm at 10 m.
        /// </summary>
        public unsafe void Sort(Vector3 eye, uint[] order)
        {
            var n = _positions.Length;
            var step = (n + _workers - 1) / _workers;
            Parallel.For(0, _workers, w =>
            {
                var counts = _counts[w];
                Array.Clear(counts, 0, Buckets);
                int from = Math.Min(n, w * step), to = Math.Min(n, from + step);
                fixed (Vector3* positions = _positions)
                fixed (ushort* keys = _keys)
                fixed (int* count = counts)
                {
                    float ex = eye.x, ey = eye.y, ez = eye.z;
                    for (var i = from; i < to; i++)
                    {
                        var p = positions + i;
                        float x = p->x - ex, y = p->y - ey, z = p->z - ez, d = x * x + y * y + z * z;
                        var key = Farthest - (*(int*)&d >> DroppedBits);
                        if (key < 0) key = 0; else if (key >= Buckets) key = Buckets - 1;
                        keys[i] = (ushort)key;
                        count[key]++;
                    }
                }
            });
            var at = 0;
            for (var b = 0; b < Buckets; b++)
                for (var w = 0; w < _workers; w++) { var c = _counts[w][b]; _counts[w][b] = at; at += c; }
            Parallel.For(0, _workers, w =>
            {
                int from = Math.Min(n, w * step), to = Math.Min(n, from + step);
                fixed (ushort* keys = _keys)
                fixed (int* next = _counts[w])
                fixed (uint* target = order)
                    for (var i = from; i < to; i++) target[next[keys[i]]++] = (uint)i;
            });
        }

        public void Dispose()
        {
            lock (_gate) _stop = true;
            _wake.Set();
        }
    }
}
