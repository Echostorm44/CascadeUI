namespace Cascade.UI;

/// <summary>
/// Internal data storage for <see cref="SplitView"/> fluent modifiers.
/// Populated by <see cref="SplitViewExtensions"/> and consumed by the layout solver.
/// </summary>
internal sealed class SplitViewNodeData
{
    internal float? FirstSizePixels;
    internal SplitSize? FirstSizeDescriptor;
    internal float? FirstMinPixels;
    internal float? FirstMaxPixels;
    internal float? SecondMinPixels;
    internal float? SecondMaxPixels;
    internal Bindable<bool>? CollapseFirstBind;
    internal SplitCollapseButton CollapseButton = SplitCollapseButton.None;
    internal float CollapseThreshold;
    internal string? PersistKey;
    internal Action<float>? OnResized;

    internal const string StoragePrefix = "splitview.";

    /// <summary>The nearest size to <paramref name="first"/> that both panes allow, of <paramref name="total"/> to share.</summary>
    internal float Within(float first, float total)
    {
        first = Math.Clamp(first, FirstMinPixels ?? 0f, Math.Max(FirstMinPixels ?? 0f, FirstMaxPixels ?? float.MaxValue));
        first = Math.Max(first, total - (SecondMaxPixels ?? float.MaxValue));
        return Math.Max(0f, Math.Min(first, total - (SecondMinPixels ?? 0f)));
    }

    /// <summary>The divider was let go: keeps the size when it is to be kept, and says so.</summary>
    internal void Resized(float size)
    {
        if (PersistKey is { } key)
        {
            LocalStorage.Set(StoragePrefix + key, size, PersistenceJsonContext.Default.Single);
        }

        OnResized?.Invoke(size);
    }
}
