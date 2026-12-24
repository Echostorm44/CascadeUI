using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Cascade.UI;

// The OLE drag-and-drop interfaces, declared for source-generated COM. The order of the methods and the IIDs
// are those of the Windows SDK's um\oleidl.h and um\objidl.h. Data objects are raw pointers: of another
// program's only one method is called.

[StructLayout(LayoutKind.Sequential)]
internal struct OleFormat
{
    internal const uint ContentAspect = 1;
    internal const uint GlobalMemory = 1;

    internal ushort Format;
    internal nint TargetDevice;
    internal uint Aspect;
    internal int Index;
    internal uint Medium;

    internal static OleFormat Files => new() { Format = (ushort)Win32.CF_HDROP, Aspect = ContentAspect, Index = -1, Medium = GlobalMemory };

    internal readonly bool IsFiles => Format == Win32.CF_HDROP && (Aspect & ContentAspect) != 0 && (Medium & GlobalMemory) != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct OleMedium
{
    internal uint Kind;
    internal nint Handle;
    internal nint Releaser;
}

/// <summary>IDropTarget (oleidl.h).</summary>
[GeneratedComInterface]
[Guid("00000122-0000-0000-c000-000000000046")]
internal partial interface IOleDropTarget
{
    [PreserveSig]
    int DragEnter(nint dataObject, uint keys, Win32.POINT at, ref uint effect);

    [PreserveSig]
    int DragOver(uint keys, Win32.POINT at, ref uint effect);

    [PreserveSig]
    int DragLeave();

    [PreserveSig]
    int Drop(nint dataObject, uint keys, Win32.POINT at, ref uint effect);
}

/// <summary>IDropSource (oleidl.h).</summary>
[GeneratedComInterface]
[Guid("00000121-0000-0000-c000-000000000046")]
internal partial interface IOleDropSource
{
    [PreserveSig]
    int QueryContinueDrag(int isEscapePressed, uint keys);

    [PreserveSig]
    int GiveFeedback(uint effect);
}

/// <summary>IDataObject (objidl.h).</summary>
[GeneratedComInterface]
[Guid("0000010e-0000-0000-c000-000000000046")]
internal partial interface IOleDataObject
{
    [PreserveSig]
    int GetData(in OleFormat format, out OleMedium medium);

    [PreserveSig]
    int GetDataHere(in OleFormat format, ref OleMedium medium);

    [PreserveSig]
    int QueryGetData(in OleFormat format);

    [PreserveSig]
    int GetCanonicalFormatEtc(in OleFormat format, out OleFormat canonical);

    [PreserveSig]
    int SetData(in OleFormat format, in OleMedium medium, int isGivenAway);

    [PreserveSig]
    int EnumFormatEtc(uint direction, out nint formats);

    [PreserveSig]
    int DAdvise(in OleFormat format, uint flags, nint sink, out uint connection);

    [PreserveSig]
    int DUnadvise(uint connection);

    [PreserveSig]
    int EnumDAdvise(out nint connections);
}

internal static class OleResult
{
    internal const int Ok = 0;
    internal const int NotImplemented = unchecked((int)0x80004001);
    internal const int Failed = unchecked((int)0x80004005);
    internal const int AdviseNotSupported = unchecked((int)0x80040003);
    internal const int NoSuchFormat = unchecked((int)0x80040064);
    internal const int DropNow = 0x00040100;
    internal const int Cancel = 0x00040101;
    internal const int UseDefaultCursors = 0x00040102;

    internal const uint EffectNone = 0;
    internal const uint EffectCopy = 1;
    internal const uint EffectLink = 4;
}

/// <summary>Drags between the window and other programs: takes files in, and gives files out.</summary>
internal sealed partial class Win32DragDrop
{
    private readonly nint window;
    private readonly Func<InputDispatcher> input;
    private readonly Func<float> scale;
    private readonly Func<bool> takesFilesAnywhere;
    private readonly Action<string[]> filesDropped;

    private OsFileDropData? incoming;
    private object? outgoing;           // the app's own data, while a drag that began here goes on

    private Win32DragDrop(nint window, Func<InputDispatcher> input, Func<float> scale, Func<bool> takesFilesAnywhere, Action<string[]> filesDropped)
    {
        this.window = window;
        this.input = input;
        this.scale = scale;
        this.takesFilesAnywhere = takesFilesAnywhere;
        this.filesDropped = filesDropped;
    }

    /// <summary>
    /// Makes the window take part in the system's drag and drop. Null when it can't: the thread isn't one OLE works
    /// on, or the program runs as administrator, where Windows lets files in only by the older WM_DROPFILES.
    /// </summary>
    /// <param name="takesFilesAnywhere">Whether files no drop target wants are taken all the same, by <paramref name="filesDropped"/>.</param>
    internal static Win32DragDrop? Attach(nint window, Func<InputDispatcher> input, Func<float> scale, Func<bool> takesFilesAnywhere, Action<string[]> filesDropped)
    {
        if (Environment.IsPrivilegedProcess || OleInitialize(0) < 0)
        {
            return null;
        }

        var dragDrop = new Win32DragDrop(window, input, scale, takesFilesAnywhere, filesDropped);
        nint target = ComPointer<IOleDropTarget>(new Target(dragDrop));
        int result = RegisterDragDrop(window, target);
        Marshal.Release(target);
        return result >= 0 ? dragDrop : null;
    }

    /// <summary>Before the window goes.</summary>
    internal void Detach() => _ = RevokeDragDrop(window);

    /// <summary>
    /// Runs a drag until it is dropped or given up. False, with nothing done, when the mouse button isn't really
    /// down: a drag made by automation must never drop files wherever the user's pointer happens to be.
    /// </summary>
    internal bool Run(Func<OsDragExport> export, object data)
    {
        int button = Win32.GetSystemMetrics(SwapButtonMetric) != 0 ? RightButton : LeftButton;
        if (outgoing is not null || (GetAsyncKeyState(button) & 0x8000) == 0)
        {
            return false;
        }

        var files = new FileData(export);
        outgoing = data;
        try
        {
            Drag(files, new Source());
        }
        finally
        {
            outgoing = null;
        }

        files.Failure?.Throw();
        return true;
    }

    /// <summary>Has Windows run a drag from where the pointer is. Returns what came of it.</summary>
    internal static int Drag(FileData files, IOleDropSource source)
    {
        nint dataPointer = ComPointer<IOleDataObject>(files);
        nint sourcePointer = ComPointer<IOleDropSource>(source);
        try
        {
            return DoDragDrop(dataPointer, sourcePointer, OleResult.EffectCopy, out _);
        }
        finally
        {
            Marshal.Release(sourcePointer);
            Marshal.Release(dataPointer);
        }
    }

    /// <summary>The files as the app sees them, with their sizes or, while they are only over the window, without.</summary>
    internal static OsFileDropData Describe(IReadOnlyList<string> paths, bool withSizes)
    {
        var files = new OsDroppedFile[paths.Count];
        for (int index = 0; index < files.Length; index++)
        {
            string path = paths[index];
            long size = 0;
            if (withSizes && new FileInfo(path) is { Exists: true } file)
            {
                size = file.Length;
            }

#pragma warning disable CA1308 // lower case is what apps are told they get
            files[index] = new OsDroppedFile(path, System.IO.Path.GetFileName(path), System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant(), size);
#pragma warning restore CA1308
        }

        return new OsFileDropData(files);
    }

    private uint Over(Win32.POINT at, uint allowed)
    {
        if ((outgoing ?? incoming) is not { } data)
        {
            return OleResult.EffectNone;
        }

        Win32.ScreenToClient(window, ref at);
        bool isWanted = input().OsDragOver(data, at.x / scale(), at.y / scale());
        if (!isWanted && (outgoing is not null || !takesFilesAnywhere()))
        {
            return OleResult.EffectNone;
        }

        // Never a move: whoever gives the files would delete them.
        return (allowed & OleResult.EffectCopy) != 0 ? OleResult.EffectCopy : allowed & OleResult.EffectLink;
    }

    private void Drop(Win32.POINT at, uint allowed, out uint effect)
    {
        effect = Over(at, allowed);
        object? data = outgoing ?? incoming;
        incoming = null;
        if (effect == OleResult.EffectNone || data is null)
        {
            input().OsDragLeave();
            return;
        }

        // The program the files come from waits until this returns, so what the app does with them comes after.
        Dispatcher.Post(() =>
        {
            if (data is not OsFileDropData dropped)
            {
                input().OsDrop(data);
                return;
            }

            string[] paths = [.. dropped.Files.Select(file => file.Path)];
            if (!input().OsDrop(Describe(paths, withSizes: true)))
            {
                filesDropped(paths);
            }
        });
    }

    private static OsFileDropData? ReadFiles(nint dataObject)
    {
        if (dataObject == 0)
        {
            return null;
        }

        var source = (IOleDataObject)Wrappers.GetOrCreateObjectForComInstance(dataObject, CreateObjectFlags.UniqueInstance);
        OleFormat format = OleFormat.Files;
        if (source.GetData(in format, out OleMedium medium) != OleResult.Ok)
        {
            return null;
        }

        try
        {
            string[] paths = medium.Kind == OleFormat.GlobalMemory ? Win32Window.QueryDroppedFiles(medium.Handle) : [];
            return paths.Length > 0 ? Describe(paths, withSizes: false) : null;
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    [GeneratedComClass]
    private sealed partial class Target(Win32DragDrop owner) : IOleDropTarget
    {
        public int DragEnter(nint dataObject, uint keys, Win32.POINT at, ref uint effect)
        {
            owner.incoming = owner.outgoing is null ? ReadFiles(dataObject) : null;
            effect = owner.Over(at, effect);
            return OleResult.Ok;
        }

        public int DragOver(uint keys, Win32.POINT at, ref uint effect)
        {
            effect = owner.Over(at, effect);
            return OleResult.Ok;
        }

        public int DragLeave()
        {
            owner.incoming = null;
            owner.input().OsDragLeave();
            return OleResult.Ok;
        }

        public int Drop(nint dataObject, uint keys, Win32.POINT at, ref uint effect)
        {
            owner.Drop(at, effect, out effect);
            return OleResult.Ok;
        }
    }

    [GeneratedComClass]
    internal sealed partial class Source : IOleDropSource
    {
        private const uint AnyMainButton = 0x3; // MK_LBUTTON | MK_RBUTTON

        public int QueryContinueDrag(int isEscapePressed, uint keys) =>
            isEscapePressed != 0 ? OleResult.Cancel
            : (keys & AnyMainButton) == 0 ? OleResult.DropNow
            : OleResult.Ok;

        public int GiveFeedback(uint effect) => OleResult.UseDefaultCursors;
    }

    /// <summary>The dragged files, asked of the app the first time a program wants them.</summary>
    [GeneratedComClass]
    internal sealed partial class FileData(Func<OsDragExport> export) : IOleDataObject
    {
        private byte[]? block;

        /// <summary>What went wrong in the app's code: it can't be thrown through the other program.</summary>
        internal ExceptionDispatchInfo? Failure { get; private set; }

        public int GetData(in OleFormat format, out OleMedium medium)
        {
            medium = default;
            if (!format.IsFiles)
            {
                return OleResult.NoSuchFormat;
            }

            try
            {
                block ??= export().Files is { Count: > 0 } files ? Win32Clipboard.FileListBlock([.. files.Select(file => System.IO.Path.GetFullPath(file.Path))]) : [];
            }
            catch (Exception failure)
            {
                Failure ??= ExceptionDispatchInfo.Capture(failure);
                return OleResult.Failed;
            }

            if (block.Length == 0)
            {
                return OleResult.NoSuchFormat;
            }

            nint memory = Win32Clipboard.ToGlobalMemory(block);
            if (memory == 0)
            {
                return OleResult.Failed;
            }

            medium = new OleMedium { Kind = OleFormat.GlobalMemory, Handle = memory };
            return OleResult.Ok;
        }

        public int QueryGetData(in OleFormat format) => format.IsFiles ? OleResult.Ok : OleResult.NoSuchFormat;

        public int EnumFormatEtc(uint direction, out nint formats)
        {
            const uint Get = 1;
            formats = 0;
            OleFormat files = OleFormat.Files;
            return direction == Get ? SHCreateStdEnumFmtEtc(1, in files, out formats) : OleResult.NotImplemented;
        }

        public int GetDataHere(in OleFormat format, ref OleMedium medium) => OleResult.NotImplemented;

        public int GetCanonicalFormatEtc(in OleFormat format, out OleFormat canonical)
        {
            canonical = default;
            return OleResult.NotImplemented;
        }

        public int SetData(in OleFormat format, in OleMedium medium, int isGivenAway) => OleResult.NotImplemented;

        public int DAdvise(in OleFormat format, uint flags, nint sink, out uint connection)
        {
            connection = 0;
            return OleResult.AdviseNotSupported;
        }

        public int DUnadvise(uint connection) => OleResult.AdviseNotSupported;

        public int EnumDAdvise(out nint connections)
        {
            connections = 0;
            return OleResult.AdviseNotSupported;
        }
    }

    private const int SwapButtonMetric = 23;
    private const int LeftButton = 1;
    private const int RightButton = 2;

    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>An interface of a COM class of ours, for the caller to release.</summary>
    internal static nint ComPointer<TInterface>(object instance)
    {
        nint unknown = Wrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, typeof(TInterface).GUID, out nint pointer));
            return pointer;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    [LibraryImport("ole32")]
    private static partial int OleInitialize(nint reserved);

    [LibraryImport("ole32")]
    private static partial int RegisterDragDrop(nint window, nint target);

    [LibraryImport("ole32")]
    private static partial int RevokeDragDrop(nint window);

    [LibraryImport("ole32")]
    private static partial int DoDragDrop(nint dataObject, nint source, uint allowed, out uint effect);

    [LibraryImport("ole32")]
    private static partial void ReleaseStgMedium(ref OleMedium medium);

    [LibraryImport("shell32")]
    private static partial int SHCreateStdEnumFmtEtc(uint count, in OleFormat formats, out nint enumerator);

    [LibraryImport("user32")]
    private static partial short GetAsyncKeyState(int key);
}
