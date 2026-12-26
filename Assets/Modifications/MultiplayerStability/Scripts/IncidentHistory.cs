using System;
using System.Collections.Generic;

namespace MultiplayerStability
{
    // Value types only. No references to game objects escape the simulation thread.
    internal struct TraceRow
    {
        public int Tick;
        public string Kind, Key, Value;
        public int Count;
    }

    internal sealed class TraceWindow
    {
        public int From;
        public TraceRow[] Rows;
    }

    internal sealed class IncidentHistory
    {
        private readonly TraceRow[] rows;
        private long next;
        private long sealedAt;
        private int droppedThrough = -1;

        internal IncidentHistory(int capacity) { rows = new TraceRow[capacity]; }

        internal void Reset()
        {
            Array.Clear(rows, 0, rows.Length);
            next = sealedAt = 0;
            droppedThrough = -1;
        }

        // Compress adjacent identical calls only. A,B,A must stay distinct. Never
        // extend a run that is already in the frozen first-mismatch snapshot.
        internal void Record(int tick, string kind, string key, string value = "")
        {
            if (next > sealedAt)
            {
                ref var previous = ref rows[(int)((next - 1) % rows.Length)];
                if (previous.Tick == tick && previous.Kind == kind
                    && previous.Key == key && previous.Value == value && previous.Count < int.MaxValue)
                {
                    previous.Count++;
                    return;
                }
            }
            int slot = (int)(next % rows.Length);
            if (next >= rows.Length)
                droppedThrough = Math.Max(droppedThrough, rows[slot].Tick);
            rows[slot] = new TraceRow { Tick = tick, Kind = kind, Key = key, Value = value, Count = 1 };
            next++;
        }

        internal TraceWindow Capture(int from, bool delta)
        {
            long oldest = Math.Max(0L, next - rows.Length);
            if (delta)
                oldest = Math.Max(oldest, sealedAt);
            var copy = new List<TraceRow>((int)(next - oldest));
            for (long i = oldest; i < next; i++)
            {
                var row = rows[(int)(i % rows.Length)];
                if (row.Tick >= from)
                    copy.Add(row);
            }
            sealedAt = next;
            // An overflow can bisect a busy tick. A comparator must not infer
            // unequal counts from that partial tick.
            return new TraceWindow { From = Math.Max(from, droppedThrough + 1), Rows = copy.ToArray() };
        }
    }
}
