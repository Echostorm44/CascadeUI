namespace Cascade.UI;

/// <summary>
/// The items of some of a grid's rows, in the order the rows are shown. They are looked up as they are asked for,
/// so taking 500,000 selected rows copies none of them.
/// </summary>
public sealed class RowItems<T> : IReadOnlyList<T>
{
    private readonly IReadOnlyList<T> all;

    // The rows as shown, and where each is among all items when that isn't the same.
    private readonly IReadOnlyList<RowRange> ranges;
    private readonly int[] before;
    private readonly int[]? places;

    /// <param name="all">What <paramref name="rows"/> count in.</param>
    /// <param name="rows">Not changed any more.</param>
    /// <param name="placeOf">Where the item of a row is, when the grid sorts or filters by itself.</param>
    internal RowItems(IReadOnlyList<T> all, RowRangeSet rows, Func<int, int>? placeOf)
    {
        this.all = all;
        ranges = rows.Ranges;
        Count = rows.Count;
        places = placeOf is null ? null : [.. rows.Select(placeOf)];
        Indices = places ?? (IReadOnlyCollection<int>)rows;
        before = new int[ranges.Count];
        for (int index = 1; index < before.Length; index++)
        {
            before[index] = before[index - 1] + ranges[index - 1].Length;
        }
    }

    /// <inheritdoc/>
    public int Count { get; }

    /// <summary>Where the items are in the grid's <c>Items</c>, in the same order.</summary>
    public IReadOnlyCollection<int> Indices { get; }

    /// <inheritdoc/>
    public T this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            if (places is not null)
            {
                return all[places[index]];
            }

            int range = Array.BinarySearch(before, index);
            range = range < 0 ? ~range - 1 : range;
            return all[ranges[range].Start + index - before[range]];
        }
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator()
    {
        foreach (int index in Indices)
        {
            yield return all[index];
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
