using Cascade.UI;

namespace LargeGrid;

/// <summary>
/// GOLDEN EXAMPLE: a <see cref="DataGrid{T}"/> over 500,000 rows that the app sorts and filters itself.
/// The grid asks for an order (<c>ExternalSort</c>) or a filter (<c>ExternalFilter</c>), the app answers with
/// another list, and <c>FindRow</c> keeps the selection on the same tracks in it.
/// </summary>
internal sealed class LibraryView : Component
{
    private TrackView view = Library.Query([], []);

    protected override Node Render()
    {
        TrackView shown = view;
        return new Column(
            spacing: 8,
            children:
            [
                new Label($"{shown.Count:N0} tracks").FontSize(20),
                new DataGrid<Track>(Bind<IReadOnlyList<Track>>(shown, _ => { }),
                    [
                        DataGridColumn<Track>.Computed("Title", Library.Title).MinWidth(120),
                        DataGridColumn<Track>.Computed("Artist", Library.Artist).MinWidth(120),
                        DataGridColumn<Track>.Computed("Album", Library.Album).MinWidth(120),
                        DataGridColumn<Track>.Computed("Year", Library.Year).Width(80).Align(ColumnAlignment.Right),
                        DataGridColumn<Track>.Computed("Length", Library.Length).Width(80).Align(ColumnAlignment.Right),
                    ])
                    .RowHeight(28)
                    .Striped(true)
                    .FilterRow(true)
                    .CellSelection(CellSelectionMode.RowOnly)
                    .ExternalSort(shown.Order, order => Show(Library.Query(order, view.Filters)))
                    .ExternalFilter(filters => Show(Library.Query(view.Order, filters)))
                    .FindRow(shown.RowOf)
                    .Grow(1),
            ]).Padding(16);
    }

    private void Show(TrackView next)
    {
        view = next;
        Invalidate();
    }
}
