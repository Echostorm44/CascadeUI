using Cascade.UI;

namespace LargeGrid;

/// <summary>One track: only its number. Everything about it is looked up when it is drawn.</summary>
internal readonly record struct Track(int Id);

/// <summary>
/// Half a million made-up tracks. Titles, artists and albums are shared by many tracks, so a track costs
/// a few bytes, and an order or a filter is an array of numbers.
/// </summary>
internal static class Library
{
    internal const int Count = 500_000;

    private static readonly string[] First = ["Silver", "Quiet", "Electric", "Northern", "Paper", "Golden", "Distant", "Little", "Broken", "Velvet", "Winter", "Hollow", "Crimson", "Morning", "Second"];
    private static readonly string[] Last = ["River", "Lights", "Avenue", "Machine", "Garden", "Summer", "Letters", "Harbour", "Signal", "Mountain", "Parade", "Shadows", "Kingdom", "Radio", "Horses"];

    private static readonly string[] Titles = [.. First.SelectMany(first => Last.Select(last => $"{first} {last}"))];
    private static readonly string[] Artists = [.. Last.SelectMany(last => First.Select(first => $"The {first} {last}"))];
    private static readonly string[] Lengths = [.. Enumerable.Range(0, 600).Select(seconds => $"{seconds / 60}:{seconds % 60:00}")];
    private static readonly string[] Years = [.. Enumerable.Range(0, 70).Select(year => $"{1955 + year}")];

    internal static string Title(Track track) => Titles[Mix(track, 1) % Titles.Length];

    internal static string Artist(Track track) => Artists[Mix(track, 2) % Artists.Length];

    internal static string Album(Track track) => Titles[Mix(new Track(track.Id / 12), 3) % Titles.Length];

    internal static string Year(Track track) => Years[Mix(new Track(track.Id / 12), 4) % Years.Length];

    internal static string Length(Track track) => Lengths[90 + (Mix(track, 5) % 500)];

    /// <summary>The value of a column, by its header.</summary>
    internal static string Value(Track track, string column) => column switch
    {
        "Title" => Title(track),
        "Artist" => Artist(track),
        "Album" => Album(track),
        "Year" => Year(track),
        _ => Length(track),
    };

    /// <summary>The tracks that pass the filters, in an order.</summary>
    internal static TrackView Query(IReadOnlyList<GridSort> order, IReadOnlyList<GridColumnFilter> filters)
    {
        var ids = new List<int>(Count);
        for (int id = 0; id < Count; id++)
        {
            var track = new Track(id);
            if (filters.All(filter => Value(track, filter.Column).Contains(filter.Text, StringComparison.OrdinalIgnoreCase)))
            {
                ids.Add(id);
            }
        }

        int[] rows = [.. ids];
        if (order.Count > 0)
        {
            string column = order[0].Column;
            string[] keys = Array.ConvertAll(rows, id => column == "Length" ? Length(new Track(id)).PadLeft(5) : Value(new Track(id), column));
            Array.Sort(keys, rows, StringComparer.OrdinalIgnoreCase);
            if (order[0].Direction == SortDirection.Descending)
            {
                Array.Reverse(rows);
            }
        }

        return new TrackView(rows, order, filters);
    }

    private static int Mix(Track track, int salt) => (int)(((uint)track.Id * 2654435761u + ((uint)salt * 40503u)) >> 7);
}

/// <summary>Tracks in an order: what the grid is given. It reads only the rows it draws.</summary>
internal sealed class TrackView(int[] rows, IReadOnlyList<GridSort> order, IReadOnlyList<GridColumnFilter> filters) : IReadOnlyList<Track>
{
    private readonly int[] rowOf = RowsById(rows);

    internal IReadOnlyList<GridSort> Order => order;

    internal IReadOnlyList<GridColumnFilter> Filters => filters;

    public int Count => rows.Length;

    public Track this[int index] => new(rows[index]);

    internal int RowOf(Track track) => rowOf[track.Id];

    public IEnumerator<Track> GetEnumerator() => rows.Select(id => new Track(id)).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private static int[] RowsById(int[] rows)
    {
        int[] byId = new int[Library.Count];
        Array.Fill(byId, -1);
        for (int row = 0; row < rows.Length; row++)
        {
            byId[rows[row]] = row;
        }

        return byId;
    }
}
