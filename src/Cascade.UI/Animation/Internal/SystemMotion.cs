namespace Cascade.UI;

/// <summary>Whether the user has told the system that things shouldn't move ("Animation effects" off in Windows' settings).</summary>
internal static class SystemMotion
{
    /// <summary>Set by the platform when an app starts and when the user changes it. Themes can reduce motion as well.</summary>
    internal static bool IsReduced { get; set; }
}
