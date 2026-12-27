using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CustomWorlds
{
    /// <summary>
    /// Work for other threads, started a few pieces ahead of the main thread, which takes the results in order. Only a few, because
    /// each finished piece waits in memory: a map's models are hundreds of megabytes. Main thread only.
    /// </summary>
    internal sealed class Ahead<TItem, TResult>
    {
        /// <summary>One processor is for the main thread and one for the game's drawing.</summary>
        private static readonly int Most = Math.Max(1, Math.Min(8, System.Environment.ProcessorCount - 2));

        private readonly IEnumerator<TItem> _items;
        private readonly Func<TItem, Task<TResult>> _start;
        private readonly Func<TItem, long> _size;
        private readonly long _largest;
        private readonly Queue<(TItem item, long size, Task<TResult> task)> _waiting = new Queue<(TItem, long, Task<TResult>)>();
        private long _held;

        /// <param name="start">Called on the main thread; returns the running task.</param>
        /// <param name="size">How much memory a piece takes, in any unit. One piece is always worked on, however large.</param>
        /// <param name="largest">How much may wait at a time, in the same unit.</param>
        public Ahead(IEnumerable<TItem> items, Func<TItem, Task<TResult>> start, Func<TItem, long> size, long largest)
        {
            _items = items.GetEnumerator(); _start = start; _size = size; _largest = largest;
            More();
        }

        /// <summary>The next piece in order; false after the last. The task may still be running, or have failed.</summary>
        public bool Next(out TItem item, out Task<TResult> task)
        {
            (item, task) = (default, null);
            if (_waiting.Count == 0) return false;
            long size;
            (item, size, task) = _waiting.Dequeue();
            _held -= size;
            More();
            return true;
        }

        private void More()
        {
            while (_waiting.Count < Most && (_waiting.Count == 0 || _held < _largest) && _items.MoveNext())
            {
                var size = _size(_items.Current);
                _held += size;
                _waiting.Enqueue((_items.Current, size, _start(_items.Current)));
            }
        }
    }
}
