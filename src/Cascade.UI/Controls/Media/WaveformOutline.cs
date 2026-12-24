namespace Cascade.UI;

/// <summary>From one moment of a sound to another.</summary>
public readonly record struct TimeRange(TimeSpan Start, TimeSpan End)
{
    /// <summary>How long it lasts.</summary>
    public TimeSpan Length => End - Start;
}

/// <summary>
/// How loud a sound is over its length, in many equal parts, for a <see cref="WaveformEditor"/> to draw at any
/// size. It holds the parts at every halving of the detail, so drawing takes the same time however long the sound is.
/// </summary>
public sealed class WaveformOutline
{
    /// <summary>The parts as given, then two and two together, and so on.</summary>
    private readonly List<(float[] Peak, float[] Power)> levels = [];

    /// <summary>Takes over the arrays, which must not be changed afterwards.</summary>
    /// <param name="peak">The highest sample of each part without its sign; 1 is full scale.</param>
    /// <param name="rms">The RMS of each part on the same scale, or empty for peaks only.</param>
    /// <param name="duration">How long all the parts together last.</param>
    /// <param name="start">Where in the sound the first part begins: zero for the whole of it, and later for a closer look at some of it.</param>
    public WaveformOutline(float[] peak, float[] rms, TimeSpan duration, TimeSpan start = default)
    {
        ArgumentNullException.ThrowIfNull(peak);
        ArgumentNullException.ThrowIfNull(rms);
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(start, TimeSpan.Zero);
        if (rms.Length != 0 && rms.Length != peak.Length)
        {
            throw new ArgumentException("There must be as many RMS values as peaks, or none.", nameof(rms));
        }

        Duration = duration;
        Start = start;
        var power = new float[peak.Length];
        for (int i = 0; i < rms.Length; i++)
        {
            power[i] = rms[i] * rms[i];
        }
        levels.Add((peak, power));
        while (levels[^1].Peak.Length > 1)
        {
            levels.Add(Halved(levels[^1]));
        }
    }

    /// <summary>How long it lasts.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Where in the sound it begins.</summary>
    public TimeSpan Start { get; }

    /// <summary>How many parts it was given.</summary>
    public int Count => levels[0].Peak.Length;

    internal bool Covers(double start, double end) => Count > 0 && start >= Start.TotalSeconds - 1e-9 && end <= (Start + Duration).TotalSeconds + 1e-9;

    /// <summary>
    /// The highest peak and the RMS between two moments, in seconds of the sound. Closer together than the parts
    /// are, it runs smoothly from the middle of one part to the next.
    /// </summary>
    internal (float Peak, float Rms) Between(double from, double to)
    {
        double partsPerSecond = Duration > TimeSpan.Zero ? Count / Duration.TotalSeconds : 0;
        double first = (from - Start.TotalSeconds) * partsPerSecond;
        double last = (to - Start.TotalSeconds) * partsPerSecond;
        if (Count == 0 || partsPerSecond <= 0 || last < 0 || first > Count)
        {
            return default;
        }

        if (last - first < 1)
        {
            double middle = ((first + last) / 2) - 0.5;
            int left = (int)Math.Floor(middle);
            float along = (float)(middle - left);
            (float[] peaks, float[] powers) = levels[0];
            int a = Math.Clamp(left, 0, Count - 1), b = Math.Clamp(left + 1, 0, Count - 1);
            return (peaks[a] + ((peaks[b] - peaks[a]) * along), MathF.Sqrt(powers[a] + ((powers[b] - powers[a]) * along)));
        }

        // The level of which two or three parts lie in between.
        int level = 0;
        double scale = 1;
        while (level + 1 < levels.Count && (last - first) * scale > 4)
        {
            level++;
            scale /= 2;
        }
        (float[] peak, float[] power) = levels[level];
        int begin = Math.Clamp((int)(first * scale), 0, peak.Length - 1);
        int end = Math.Clamp((int)Math.Ceiling(last * scale), begin + 1, peak.Length);
        float highest = 0, sum = 0;
        for (int i = begin; i < end; i++)
        {
            highest = Math.Max(highest, peak[i]);
            sum += power[i];
        }
        return (highest, MathF.Sqrt(sum / (end - begin)));
    }

    private static (float[] Peak, float[] Power) Halved((float[] Peak, float[] Power) from)
    {
        int count = (from.Peak.Length + 1) / 2;
        var peak = new float[count];
        var power = new float[count];
        for (int i = 0; i < count; i++)
        {
            int left = i * 2, right = Math.Min(left + 1, from.Peak.Length - 1);
            peak[i] = Math.Max(from.Peak[left], from.Peak[right]);
            power[i] = (from.Power[left] + from.Power[right]) / 2;
        }
        return (peak, power);
    }
}
