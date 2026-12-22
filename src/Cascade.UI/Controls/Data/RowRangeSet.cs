using System.Collections;
using System.Numerics;

namespace Cascade.UI;

/// <summary>
/// A set of row numbers, held as the ranges it consists of. What people select is nearly always a
/// few ranges, so selecting every one of 500,000 rows costs as much as selecting one, and nothing
/// is allocated per row. Rows are enumerated from the first to the last.
/// </summary>
internal sealed class RowRangeSet : IReadOnlyCollection<int>
{
    // In order, never touching each other: two that would touch are one.
    private readonly List<RowRange> ranges = [];

    internal RowRangeSet()
    {
    }

    internal RowRangeSet(RowRangeSet other)
    {
        ranges.AddRange(other.ranges);
        Count = other.Count;
    }

    /// <summary>How many rows are in the set.</summary>
    public int Count { get; private set; }

    /// <summary>The ranges, in order.</summary>
    internal IReadOnlyList<RowRange> Ranges => ranges;

    /// <summary>The first <paramref name="count"/> rows.</summary>
    internal static RowRangeSet All(int count)
    {
        RowRangeSet set = new();
        set.AddRange(0, count);
        return set;
    }

    /// <summary>The rows whose bit is set, bit 0 of the first word being row 0.</summary>
    internal static RowRangeSet FromBits(ReadOnlySpan<ulong> bits)
    {
        RowRangeSet set = new();
        int length = bits.Length * 64;
        for (int row = NextBit(bits, 0, isSet: true); row < length; row = NextBit(bits, row, isSet: true))
        {
            int end = NextBit(bits, row, isSet: false);
            set.ranges.Add(new RowRange(row, end));
            set.Count += end - row;
            row = end;
        }

        return set;
    }

    internal bool Contains(int row)
    {
        int index = IndexAtOrAfter(row);
        return index < ranges.Count && ranges[index].Start <= row;
    }

    /// <summary>Adds a row. Returns false when it was in the set already.</summary>
    internal bool Add(int row)
    {
        int before = Count;
        AddRange(row, row + 1);
        return Count != before;
    }

    /// <summary>Adds the rows from <paramref name="start"/> up to but not including <paramref name="end"/>.</summary>
    internal void AddRange(int start, int end)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        if (end <= start)
        {
            return;
        }

        // Every range that overlaps or touches the new one becomes part of it.
        int first = IndexAtOrAfter(start - 1);
        int last = first;
        while (last < ranges.Count && ranges[last].Start <= end)
        {
            start = Math.Min(start, ranges[last].Start);
            end = Math.Max(end, ranges[last].End);
            Count -= ranges[last].Length;
            last++;
        }

        Count += end - start;
        if (last == first)
        {
            ranges.Insert(first, new RowRange(start, end));
            return;
        }

        ranges[first] = new RowRange(start, end);
        ranges.RemoveRange(first + 1, last - first - 1);
    }

    /// <summary>Takes a row out. Returns false when it wasn't in the set.</summary>
    internal bool Remove(int row)
    {
        int index = IndexAtOrAfter(row);
        if (index >= ranges.Count || ranges[index].Start > row)
        {
            return false;
        }

        RowRange range = ranges[index];
        ranges.RemoveAt(index);
        if (row + 1 < range.End)
        {
            ranges.Insert(index, new RowRange(row + 1, range.End));
        }

        if (range.Start < row)
        {
            ranges.Insert(index, new RowRange(range.Start, row));
        }

        Count--;
        return true;
    }

    internal void Clear()
    {
        ranges.Clear();
        Count = 0;
    }

    /// <summary>Makes this set hold what another does, but only its rows below <paramref name="rowCount"/>.</summary>
    internal void CopyFrom(RowRangeSet other, int rowCount)
    {
        Clear();
        foreach (RowRange range in other.ranges)
        {
            if (range.Start >= rowCount)
            {
                break;
            }

            AddRange(range.Start, Math.Min(range.End, rowCount));
        }
    }

    /// <summary>Enumerates the rows without allocating.</summary>
    public Enumerator GetEnumerator() => new(ranges);

    IEnumerator<int> IEnumerable<int>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The first range that ends after <paramref name="row"/>: the one it is in, or the next.</summary>
    private int IndexAtOrAfter(int row)
    {
        int low = 0;
        int high = ranges.Count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (ranges[middle].End > row)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    /// <summary>The first bit at or after <paramref name="from"/> that is set, or that isn't; the end when there is none.</summary>
    private static int NextBit(ReadOnlySpan<ulong> bits, int from, bool isSet)
    {
        int word = from >> 6;
        if (word >= bits.Length)
        {
            return bits.Length * 64;
        }

        ulong current = (isSet ? bits[word] : ~bits[word]) & (ulong.MaxValue << (from & 63));
        while (current == 0)
        {
            if (++word == bits.Length)
            {
                return bits.Length * 64;
            }

            current = isSet ? bits[word] : ~bits[word];
        }

        return (word << 6) + BitOperations.TrailingZeroCount(current);
    }

    internal struct Enumerator : IEnumerator<int>
    {
        private readonly List<RowRange> ranges;
        private int index;

        internal Enumerator(List<RowRange> ranges)
        {
            this.ranges = ranges;
            Current = -1;
        }

        public int Current { get; private set; }

        readonly object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (index >= ranges.Count)
            {
                return false;
            }

            RowRange range = ranges[index];
            Current = Math.Max(Current + 1, range.Start);
            if (Current == range.End - 1)
            {
                index++;
            }

            return true;
        }

        public void Reset()
        {
            index = 0;
            Current = -1;
        }

        public readonly void Dispose()
        {
        }
    }
}

/// <summary>Rows from <paramref name="Start"/> up to but not including <paramref name="End"/>.</summary>
internal readonly record struct RowRange(int Start, int End)
{
    internal int Length => End - Start;
}
