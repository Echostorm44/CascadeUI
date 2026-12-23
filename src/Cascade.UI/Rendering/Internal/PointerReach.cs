namespace Cascade.UI;

/// <summary>
/// Where in the window the last frame drew something that depends on how near the pointer is, such as a
/// divider that brightens. The pointer moving in there is what asks for another frame. A pointer that
/// rests there asks for none.
/// </summary>
internal static class PointerReach
{
    private static readonly List<Rect> areas = [];

    /// <summary>Called when a frame is about to be painted, which finds them anew.</summary>
    internal static void Clear() => areas.Clear();

    internal static void Add(Rect area) => areas.Add(area);

    /// <summary>Whether a pointer going from one place to another changes what is drawn.</summary>
    internal static bool IsCrossed(Point from, Point to)
    {
        foreach (Rect area in areas)
        {
            if (area.Contains(from) || area.Contains(to))
            {
                return true;
            }
        }

        return false;
    }
}
