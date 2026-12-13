using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace NexusStudio.AppCore;

/// <summary>A reader's place in an event stream: slot plus generation (a stale handle reads nothing).</summary>
public readonly struct EventReader
{
    internal readonly int Slot;
    internal readonly int Generation;

    internal EventReader(int slot, int generation)
    {
        Slot = slot;
        Generation = generation;
    }

    public bool IsValid => Generation != 0;
}

/// <summary>
/// The stream of events of one type: a ring buffer written by producers and read in batches by any number of
/// readers, each with its own cursor, so no reader misses events whatever its place in the frame. The type is
/// the key: <c>Events&lt;Click&gt;</c> resolves at compile time, no names, no lookups. Nothing is stored while
/// nobody reads. Writing and reading allocate nothing once the ring has grown to the working size.
/// Main-thread API; other threads use <see cref="Post"/>.
/// </summary>
/// <summary>Readers subscribed to all event types together: a leak check (a restart must come back to the same count).</summary>
public static class EventReaders
{
    public static int Total { get; internal set; }
}

public static class Events<T> where T : unmanaged
{
    private static T[] ring = new T[64];
    private static long head;
    private static long[] cursor = new long[4];
    private static int[] generation = new int[4];
    private static bool[] used = new bool[4];
    private static int readers;
    /// <summary>A lower bound of the oldest unread position (cursors only move forward).</summary>
    private static long oldest;

    private static readonly object Gate = new();
    private static T[] pending = new T[16];
    private static int pendingCount;
    private static int registered;

    /// <summary>True when someone reads: producers may skip building events otherwise.</summary>
    public static bool HasReaders => readers > 0;

    /// <summary>Events written since start.</summary>
    public static long Written => head;

    public static int Capacity => ring.Length;

    public static EventReader Subscribe()
    {
        int slot = Array.IndexOf(used, false);
        if (slot < 0)
        {
            slot = used.Length;
            Array.Resize(ref used, slot * 2);
            Array.Resize(ref cursor, slot * 2);
            Array.Resize(ref generation, slot * 2);
        }

        used[slot] = true;
        cursor[slot] = head;
        generation[slot] = Math.Max(1, generation[slot] + 1);
        readers++;
        EventReaders.Total++;
        return new EventReader(slot, generation[slot]);
    }

    public static void Unsubscribe(ref EventReader reader)
    {
        if (Valid(reader))
        {
            used[reader.Slot] = false;
            generation[reader.Slot]++;
            readers--;
            EventReaders.Total--;
        }

        reader = default;
    }

    private static bool Valid(in EventReader r) => r.Generation != 0 && r.Slot < used.Length && used[r.Slot] && generation[r.Slot] == r.Generation;

    /// <summary>Appends an event (dropped when nobody reads).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write(in T e)
    {
        if (readers == 0)
        {
            return;
        }

        if (head - oldest >= ring.Length && head - Oldest() >= ring.Length)
        {
            Grow();
        }

        ring[head & (ring.Length - 1)] = e;
        head++;
    }

    /// <summary>Events not yet read by this reader.</summary>
    public static int Pending(in EventReader reader) => Valid(reader) ? (int)(head - cursor[reader.Slot]) : 0;

    /// <summary>Takes everything new for this reader; iterate the result with foreach (ref readonly T e in ...).</summary>
    public static EventBatch<T> Read(in EventReader reader)
    {
        if (!Valid(reader))
        {
            return default;
        }

        long from = cursor[reader.Slot];
        cursor[reader.Slot] = head;
        return new EventBatch<T>(ring, from, head);
    }

    /// <summary>From another thread: queued under a lock and appended at the next <see cref="EventPump.Flush"/>.</summary>
    public static void Post(in T e)
    {
        lock (Gate)
        {
            if (pendingCount == pending.Length)
            {
                Array.Resize(ref pending, pending.Length * 2);
            }

            pending[pendingCount++] = e;
        }

        if (Interlocked.Exchange(ref registered, 1) == 0)
        {
            EventPump.Register(new Flusher());
        }

        EventPump.MarkPending();
    }

    private sealed class Flusher : EventPump.IFlush
    {
        public void Flush()
        {
            lock (Gate)
            {
                for (int i = 0; i < pendingCount; i++)
                {
                    Write(pending[i]);
                }

                pendingCount = 0;
            }
        }
    }

    private static long Oldest()
    {
        long min = head;
        for (int i = 0; i < used.Length; i++)
        {
            if (used[i] && cursor[i] < min)
            {
                min = cursor[i];
            }
        }

        oldest = min;
        return min;
    }

    private static void Grow()
    {
        var bigger = new T[ring.Length * 2];
        int oldMask = ring.Length - 1, newMask = bigger.Length - 1;
        for (long s = oldest; s < head; s++)
        {
            bigger[s & newMask] = ring[s & oldMask];
        }

        ring = bigger;
    }
}

/// <summary>Events taken by one read: positions [from, to) of the ring as it was at the time of reading.</summary>
public readonly ref struct EventBatch<T> where T : unmanaged
{
    private readonly T[]? ring;
    private readonly long from, to;

    internal EventBatch(T[] ring, long from, long to)
    {
        this.ring = ring;
        this.from = from;
        this.to = to;
    }

    public int Count => (int)(to - from);

    public Enumerator GetEnumerator() => new(ring, from, to);

    public ref struct Enumerator
    {
        private readonly T[]? ring;
        private readonly long to;
        private long at;

        internal Enumerator(T[]? ring, long from, long to)
        {
            this.ring = ring;
            this.to = to;
            at = from - 1;
        }

        public bool MoveNext() => ++at < to;

        public ref readonly T Current => ref ring![at & (ring.Length - 1)];
    }
}

/// <summary>Moves events posted from other threads into their streams; the app loop calls <see cref="Flush"/> once per wake.</summary>
public static class EventPump
{
    internal interface IFlush
    {
        void Flush();
    }

    private static readonly object Gate = new();
    private static readonly List<IFlush> Flushers = new();
    private static int pending;

    internal static void Register(IFlush f)
    {
        lock (Gate)
        {
            Flushers.Add(f);
        }
    }

    internal static void MarkPending() => Volatile.Write(ref pending, 1);

    /// <summary>True when another thread posted something since the last flush.</summary>
    public static bool HasPending => Volatile.Read(ref pending) != 0;

    public static void Flush()
    {
        if (Interlocked.Exchange(ref pending, 0) == 0)
        {
            return;
        }

        lock (Gate)
        {
            foreach (IFlush f in Flushers)
            {
                f.Flush();
            }
        }
    }
}
