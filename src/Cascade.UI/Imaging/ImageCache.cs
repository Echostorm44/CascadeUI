using Cascade.UI.Imaging;

namespace Cascade.UI;

/// <summary>
/// The decoded pictures <see cref="Image"/> keeps so that one scrolled back into view is there at once:
/// files, URLs and pictures the app loads itself (not an <see cref="ImageSource"/> or a byte array the app
/// holds). Shared by every window.
/// </summary>
public static class ImageCache
{
    /// <summary>
    /// The most memory the kept pictures may take, in bytes of decoded pixels (default 256 MB; a picture
    /// that has been drawn takes about as much again on the GPU). Over it, those longest out of sight are let
    /// go and load again when next seen. Pictures on show are never let go, so a screen that needs more than
    /// the budget is still drawn whole. A lower value takes effect with the next frame.
    /// </summary>
    public static long MemoryBudget
    {
        get => ImageLoader.Budget;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ImageLoader.Budget = value;
        }
    }

    /// <summary>What the kept pictures take now, in bytes of decoded pixels.</summary>
    public static long MemoryUsed => ImageLoader.BytesHeld;
}
