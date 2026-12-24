using System.Diagnostics;
using SharpImageFrame = SharpImage.Image.ImageFrame;

namespace Cascade.UI.Imaging;

/// <summary>Where an <see cref="Image"/>'s picture is: not asked for yet, on its way, on show, or failed.</summary>
internal enum ImageLoadState
{
    NotStarted,
    Loading,
    Loaded,
    Failed,
}

/// <summary>How an <see cref="Image"/> wants its picture decoded; the same options share one decode.</summary>
internal sealed record ImageDecodeOptions(
    bool AutoOrient,
    ColorValue? SvgColor,
    IReadOnlyDictionary<string, ColorValue>? SvgColorMap,
    IReadOnlyList<Func<SharpImageFrame, SharpImageFrame>> Steps,
    float CornerRadius,
    string StepsKey)
{
    /// <summary>A cache key for the options.</summary>
    internal string Key
    {
        get
        {
            var key = new System.Text.StringBuilder();
            key.Append(AutoOrient ? 'o' : '-');
            if (SvgColor is { } tint)
            {
                key.Append("|t").Append(ImageCodec.ToHex(tint)).Append(tint.A.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            }
            if (SvgColorMap is { Count: > 0 } map)
            {
                foreach (var (from, to) in map.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    key.Append("|m").Append(from).Append('>').Append(ImageCodec.ToHex(to));
                }
            }
            key.Append('|').Append(StepsKey).Append("|r").Append(CornerRadius.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return key.ToString();
        }
    }
}

/// <summary>
/// One window's frames, as the picture cache sees them: a picture asked for in a window's latest frame is
/// on show there, however long ago that frame was.
/// </summary>
internal sealed class ImageFrameClock
{
    /// <summary>The latest frame, or -1 once the window is closed.</summary>
    internal long Frame { get; private set; }

    internal void Advance() => Frame++;

    internal void Close() => Frame = -1;
}

/// <summary>
/// Loads and decodes <see cref="Image"/> pictures off the UI thread (a large photo decoding on it froze
/// the app), a few at a time, and shares them by source and options. Each frame says which pictures it
/// wants: a load nothing wants any more is cancelled (tiles that scrolled by), and when the decoded
/// pictures outgrow <see cref="ImageCache.MemoryBudget"/> those longest out of sight are let go, never one
/// on show. A source that fails is remembered as failed, so it isn't fetched again every frame.
/// </summary>
internal static class ImageLoader
{
    private sealed class Entry
    {
        internal required string Key;
        internal required Func<CancellationToken, Task<ImageSource?>> Load;
        internal ImageLoadState State = ImageLoadState.Loading;
        internal ImageSource? Source;
        internal long ArrivedAt;
        internal long LastWanted;
        // Asked for outside any window's frame: nobody's frame can say it is no longer wanted.
        internal bool OutsideFrames;
        internal bool Dropped;
        internal CancellationTokenSource? Cancellation;
        internal SynchronizationContext? Ui;
        // The windows that want it and the frame each last did: nearly always one.
        internal readonly List<(ImageFrameClock Clock, long Frame)> WantedIn = new(1);

        internal long Bytes => Source is { } source ? (long)source.Width * source.Height * 4 : 0;

        internal bool IsWanted
        {
            get
            {
                foreach (var (clock, frame) in WantedIn)
                {
                    if (clock.Frame == frame)
                    {
                        return true;
                    }
                }
                return false;
            }
        }
    }

    // Decoding is processor work: enough at once to fill a screen quickly, not enough to stall the app.
    internal static readonly int MaxAtOnce = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    private static readonly List<Entry> Underway = [];
    private static readonly Queue<Entry> Waiting = new();
    private static int running;
    private static long bytesHeld;
    private static long budget = 256L * 1024 * 1024;
    private static readonly Lazy<HttpClient> Http = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(30) });

    // The window whose frame is being laid out and painted on this thread.
    [ThreadStatic]
    private static ImageFrameClock? currentClock;

    /// <summary>The HTTP client for downloads (images, Markdown sources).</summary>
    internal static HttpClient SharedHttp => Http.Value;

    internal static long Budget
    {
        get => Interlocked.Read(ref budget);
        set => Interlocked.Exchange(ref budget, value);
    }

    internal static long BytesHeld => Interlocked.Read(ref bytesHeld);

    /// <summary>Loads queued or running.</summary>
    internal static int LoadsUnderway
    {
        get
        {
            lock (Gate)
            {
                return Underway.Count;
            }
        }
    }

    /// <summary>
    /// The picture for <paramref name="key"/>, or null while it loads (or when it failed).
    /// <paramref name="start"/> false only looks (a lazy image off screen). <paramref name="load"/> runs
    /// off the UI thread; the picture it returns belongs to the cache.
    /// </summary>
    internal static ImageSource? Get(string key, Func<CancellationToken, Task<ImageSource?>> load, bool start,
        out ImageLoadState state, out long arrivedTimestamp)
    {
        lock (Gate)
        {
            if (!Entries.TryGetValue(key, out var entry))
            {
                arrivedTimestamp = 0;
                if (!start)
                {
                    state = ImageLoadState.NotStarted;
                    return null;
                }
                entry = new Entry { Key = key, Load = load, Ui = SynchronizationContext.Current };
                Entries.Add(key, entry);
                Underway.Add(entry);
                Waiting.Enqueue(entry);
                if (running < MaxAtOnce)
                {
                    running++;
                    _ = Task.Run(LoadWaitingAsync);
                }
            }

            MarkWanted(entry);
            state = entry.State;
            arrivedTimestamp = entry.ArrivedAt;
            return entry.Source;
        }
    }

    private static void MarkWanted(Entry entry)
    {
        entry.LastWanted = Stopwatch.GetTimestamp();
        if (currentClock is not { } clock)
        {
            entry.OutsideFrames = true;
            return;
        }
        for (int i = 0; i < entry.WantedIn.Count; i++)
        {
            if (ReferenceEquals(entry.WantedIn[i].Clock, clock))
            {
                entry.WantedIn[i] = (clock, clock.Frame);
                return;
            }
        }
        entry.WantedIn.RemoveAll(static wanted => wanted.Clock.Frame < 0);
        entry.WantedIn.Add((clock, clock.Frame));
    }

    private static async Task LoadWaitingAsync()
    {
        while (true)
        {
            Entry entry;
            CancellationToken token;
            lock (Gate)
            {
                Entry? next = null;
                while (next is null && Waiting.TryDequeue(out var waiting))
                {
                    next = waiting.Dropped ? null : waiting;
                }
                if (next is null)
                {
                    running--;
                    return;
                }
                entry = next;
                entry.Cancellation = new CancellationTokenSource();
                token = entry.Cancellation.Token;
            }

            ImageSource? picture;
            try
            {
                picture = await entry.Load(token).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Whatever a damaged picture or a failed download throws, the image shows its error content.
            catch (Exception)
#pragma warning restore CA1031
            {
                picture = null;
            }
            Arrived(entry, picture);
        }
    }

    private static void Arrived(Entry entry, ImageSource? picture)
    {
        lock (Gate)
        {
            entry.Cancellation?.Dispose();
            entry.Cancellation = null;
            if (entry.Dropped)
            {
                // Never drawn, so nothing of it is on a GPU.
                picture?.Dispose();
                return;
            }
            Underway.Remove(entry);
            entry.Source = picture;
            entry.State = picture is null ? ImageLoadState.Failed : ImageLoadState.Loaded;
            entry.ArrivedAt = Stopwatch.GetTimestamp();
            Interlocked.Add(ref bytesHeld, entry.Bytes);
        }

        // Frame scheduling is UI-thread affine: marshal the repaint request back.
        if (entry.Ui is { } ui)
        {
            ui.Post(static _ => SharedScheduler.Instance.RequestFrame(), null);
        }
        else
        {
            SharedScheduler.Instance.RequestFrame();
        }
    }

    /// <summary>A window's frame starts: pictures asked for on this thread until <see cref="EndFrame"/> are wanted by it.</summary>
    internal static void BeginFrame(ImageFrameClock clock)
    {
        clock.Advance();
        currentClock = clock;
    }

    /// <summary>
    /// The frame is laid out and painted: loads it no longer wants are cancelled, and pictures over the
    /// memory budget let go. On the UI thread, which owns the pictures' GPU copies.
    /// </summary>
    internal static void EndFrame()
    {
        currentClock = null;
        List<ImageSource>? letGo = null;
        lock (Gate)
        {
            for (int i = Underway.Count - 1; i >= 0; i--)
            {
                var entry = Underway[i];
                if (!entry.OutsideFrames && !entry.IsWanted)
                {
                    entry.Dropped = true;
                    entry.Cancellation?.Cancel();
                    Entries.Remove(entry.Key);
                    Underway.RemoveAt(i);
                }
            }
            if (BytesHeld > Budget)
            {
                letGo = LetGo();
            }
        }
        if (letGo is not null)
        {
            foreach (var picture in letGo)
            {
                picture.Dispose();
            }
        }
    }

    // The pictures longest out of sight, down to a little under the budget so the next few arrivals fit.
    private static List<ImageSource> LetGo()
    {
        long target = Budget - (Budget / 8);
        var outOfSight = new List<Entry>();
        foreach (var entry in Entries.Values)
        {
            if (entry.Source is not null && !entry.IsWanted)
            {
                outOfSight.Add(entry);
            }
        }
        outOfSight.Sort(static (a, b) => a.LastWanted.CompareTo(b.LastWanted));

        var letGo = new List<ImageSource>();
        foreach (var entry in outOfSight)
        {
            if (BytesHeld <= target)
            {
                break;
            }
            Interlocked.Add(ref bytesHeld, -entry.Bytes);
            Entries.Remove(entry.Key);
            letGo.Add(entry.Source!);
        }
        return letGo;
    }

    /// <summary>Decodes encoded picture bytes on the calling thread, or null when they are no picture.</summary>
    internal static ImageSource? DecodeNow(byte[] data, ImageDecodeOptions options)
    {
        try
        {
            return Decode(data, options);
        }
#pragma warning disable CA1031 // As above: a damaged picture shows the error content.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>A file or URL picture's load: fetch the bytes, then decode them.</summary>
    internal static async Task<ImageSource?> FetchAndDecodeAsync(Task<byte[]> fetch, ImageDecodeOptions options, CancellationToken cancellation)
    {
        byte[] data = await fetch.ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        return Decode(data, options);
    }
    /// <summary>Fetches a URL's bytes.</summary>
    internal static Task<byte[]> FetchUrl(string url, CancellationToken cancellation) => Http.Value.GetByteArrayAsync(new Uri(url), cancellation);

    private static ImageSource Decode(byte[] data, ImageDecodeOptions options)
    {
        (byte[] rgba, int width, int height) = ImageCodec.DecodeToRgba(data, options.AutoOrient, options.SvgColorMap, options.Steps);

        // .SvgColor: every pixel takes the colour, keeping its coverage (a one-colour icon recoloured).
        if (options.SvgColor is { } tint && FormatRegistryIsSvg(data))
        {
            (byte r, byte g, byte b) = tint.ToSrgbBytes();
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = r;
                rgba[i + 1] = g;
                rgba[i + 2] = b;
                rgba[i + 3] = (byte)Math.Round(rgba[i + 3] * Math.Clamp(tint.A, 0f, 1f));
            }
        }

        if (options.CornerRadius > 0f)
        {
            RoundCorners(rgba, width, height, options.CornerRadius);
        }
        return ImageSource.FromPixels(rgba, width, height);
    }

    private static bool FormatRegistryIsSvg(byte[] data) =>
        SharpImage.Formats.FormatRegistry.DetectFormat(data) == SharpImage.Formats.ImageFileFormat.Svg;

    // Clears the pixels outside a rounded rectangle, anti-aliasing its edge.
    private static void RoundCorners(byte[] rgba, int width, int height, float radius)
    {
        float r = Math.Min(radius, Math.Min(width, height) / 2f);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float cx = Math.Clamp(px, r, width - r);
                float cy = Math.Clamp(py, r, height - r);
                float dx = px - cx, dy = py - cy;
                if (dx == 0f && dy == 0f)
                {
                    continue;
                }
                float coverage = Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0f, 1f);
                int a = ((y * width) + x) * 4 + 3;
                rgba[a] = (byte)Math.Round(rgba[a] * coverage);
            }
        }
    }
}
