using System.Runtime.InteropServices;

namespace Cascade.UI;

/// <summary>
/// The thumbnail toolbar of one window. Windows lets a window add its buttons once and never take one away,
/// so all seven it allows are added, and those that aren't used are hidden.
/// </summary>
/// <remarks>Lives as long as the app, as its window does, and Windows takes the last icons back when it ends.</remarks>
internal sealed unsafe class Win32TaskbarButtons
{
    internal const int Most = 7;

    // ITaskbarList3 vtable slots.
    private const int AddSlot = 15;
    private const int UpdateSlot = 16;

    private const uint HasIcon = 0x2;
    private const uint HasTooltip = 0x4;
    private const uint HasFlags = 0x8;
    private const uint Disabled = 0x1;
    private const uint Hidden = 0x8;
    private const int TooltipLength = 260;
    private const uint Clicked = 0x1800;

    private readonly nint[] icons = new nint[Most];
    private readonly Icon?[] shown = new Icon?[Most];
    private IReadOnlyList<TaskbarButton> buttons = [];
    private bool isAdded;
    private bool? isOnDark;
    private int iconSize;

    /// <summary>THUMBBUTTON.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ThumbButton
    {
        public uint Mask;
        public uint Id;
        public uint Bitmap;
        public nint Icon;
        public fixed char Tooltip[TooltipLength];
        public uint Flags;
    }

    /// <summary>Whether the taskbar has a button for the window, so that there is something to add to.</summary>
    internal bool HasTaskbarButton { get; private set; }

    /// <summary>The taskbar made its button for the window: at first, and again when Explorer was started again.</summary>
    internal void TaskbarButtonCreated(nint window)
    {
        HasTaskbarButton = true;
        isAdded = false;
        Apply(window);
    }

    internal void Show(nint window, IReadOnlyList<TaskbarButton> wanted)
    {
        buttons = wanted;
        Apply(window);
    }

    /// <summary>Windows went from light to dark, perhaps.</summary>
    internal void SettingsChanged(nint window)
    {
        if (isAdded && isOnDark != TrayMenuPopup.SystemUsesDarkMode())
        {
            Apply(window);
        }
    }

    /// <summary>Whether a WM_COMMAND was one of the buttons.</summary>
    internal bool Click(nuint wParam)
    {
        uint code = ((uint)wParam >> 16) & 0xFFFF;
        int index = (int)((uint)wParam & 0xFFFF);
        if (code != Clicked || index >= buttons.Count)
        {
            return false;
        }
        if (buttons[index].IsEnabled)
        {
            buttons[index].OnClick();
        }
        return true;
    }

    /// <summary>What Windows is told of the button in that place.</summary>
    internal static ThumbButton Describe(int index, TaskbarButton? button, nint icon)
    {
        var told = new ThumbButton { Mask = HasFlags, Id = (uint)index, Flags = Hidden };
        if (button is null)
        {
            return told;
        }
        told.Mask = HasFlags | HasTooltip | (icon != 0 ? HasIcon : 0);
        told.Flags = button.IsEnabled ? 0 : Disabled;
        told.Icon = icon;
        int length = Math.Min(button.Tooltip.Length, TooltipLength - 1);
        button.Tooltip.AsSpan(0, length).CopyTo(new Span<char>(told.Tooltip, TooltipLength));
        return told;
    }

    private void Apply(nint window)
    {
        if (window == 0 || !HasTaskbarButton || (!isAdded && buttons.Count == 0) || !Win32TaskbarProgress.TryGetTaskbar(out void* list))
        {
            return;
        }

        PrepareIcons();
        ThumbButton* told = stackalloc ThumbButton[Most];
        for (int i = 0; i < Most; i++)
        {
            told[i] = Describe(i, i < buttons.Count ? buttons[i] : null, icons[i]);
        }

        var vtable = *(void***)list;
        if (!isAdded)
        {
            isAdded = ((delegate* unmanaged[Stdcall]<void*, nint, uint, ThumbButton*, int>)vtable[AddSlot])(list, window, Most, told) >= 0;
        }
        // Also when adding failed: then they were there already.
        isAdded |= ((delegate* unmanaged[Stdcall]<void*, nint, uint, ThumbButton*, int>)vtable[UpdateSlot])(list, window, Most, told) >= 0;
    }

    private void PrepareIcons()
    {
        bool dark = TrayMenuPopup.SystemUsesDarkMode();
        int size = Math.Max(16, Win32.GetSystemMetrics(Win32.SM_CXSMICON));
        bool all = dark != isOnDark || size != iconSize;
        (isOnDark, iconSize) = (dark, size);
        for (int i = 0; i < Most; i++)
        {
            Icon? wanted = i < buttons.Count ? buttons[i].Icon : null;
            if (!all && Nullable.Equals(wanted, shown[i]))
            {
                continue;
            }
            // The taskbar keeps a copy of its own.
            Release(i);
            shown[i] = wanted;
            if (wanted is { } drawn)
            {
                icons[i] = Draw(drawn, size, new ColorValue(dark ? "#FFFFFF" : "#1A1A1A"));
            }
        }
    }

    private static nint Draw(Icon icon, int size, ColorValue color)
    {
        float width = icon.ViewBox.Width > 0 ? icon.ViewBox.Width : 24f;
        float height = icon.ViewBox.Height > 0 ? icon.ViewBox.Height : 24f;
        // The icon has the bitmap to itself; its art keeps clear of the edge.
        byte[] rgba = IconRasterizer.Rasterize(icon.Paths, width, height, size, MathF.Max(1f, 2f * size / 24f), color, 0);
        using var picture = ImageSource.FromPixels(rgba, size, size);
        return TrayIcon.CreateIcon(picture);
    }

    private void Release(int index)
    {
        if (icons[index] != 0)
        {
            Win32.DestroyIcon(icons[index]);
            icons[index] = 0;
        }
    }
}
