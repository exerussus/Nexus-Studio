using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Variable-length per-element lists (classes, sheets, custom properties) packed in one array.
/// Blocks have power-of-two capacities; freed blocks are reused for the same capacity, so after
/// warm-up adding and removing allocates nothing.
/// </summary>
internal sealed class RangePool<T> where T : struct
{
    public T[] Data;
    private int used;
    private readonly int[][] free = new int[24][];
    private readonly int[] freeCount = new int[24];

    public RangePool(int capacity = 64)
    {
        Data = new T[capacity];
    }

    public int Alloc(int capacity)
    {
        int bucket = Bucket(capacity);
        if (freeCount[bucket] > 0)
        {
            return free[bucket][--freeCount[bucket]];
        }

        if (used + capacity > Data.Length)
        {
            Array.Resize(ref Data, Math.Max(Data.Length * 2, used + capacity));
        }

        int start = used;
        used += capacity;
        return start;
    }

    public void Free(int start, int capacity)
    {
        if (capacity == 0)
        {
            return;
        }

        int bucket = Bucket(capacity);
        int[]? list = free[bucket];
        if (list == null || freeCount[bucket] == list.Length)
        {
            Array.Resize(ref list, Math.Max(8, (list?.Length ?? 0) * 2));
            free[bucket] = list;
        }

        list[freeCount[bucket]++] = start;
    }

    /// <summary>Appends to the list (start, count, capacity), moving it to a larger block when full.</summary>
    public void Add(ref int start, ref int count, ref int capacity, in T value)
    {
        if (count == capacity)
        {
            int newCapacity = capacity == 0 ? 2 : capacity * 2;
            int newStart = Alloc(newCapacity);
            Array.Copy(Data, start, Data, newStart, count);
            Free(start, capacity);
            start = newStart;
            capacity = newCapacity;
        }

        Data[start + count++] = value;
    }

    public void RemoveAt(int start, ref int count, int index)
    {
        Array.Copy(Data, start + index + 1, Data, start + index, count - index - 1);
        count--;
    }

    private static int Bucket(int capacity) => 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)capacity);
}
