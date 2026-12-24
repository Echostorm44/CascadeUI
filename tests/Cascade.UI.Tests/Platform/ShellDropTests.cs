using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Cascade.UI.Tests;

/// <summary>What Windows itself does with dragged files: its own folder code takes them, as when they are dropped on Explorer.</summary>
[NotInParallel]
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed partial class ShellDropTests
{
    // More with CASCADE_DROP_FILES, to see how it scales.
    private static readonly int FileCount = int.TryParse(Environment.GetEnvironmentVariable("CASCADE_DROP_FILES"), out int count) ? count : 60;

    [Test]
    public async Task AFolderCopiesThem_AndTheOriginalsStay()
    {
        string root = Directory.CreateTempSubdirectory("cascade-drop-").FullName;
        try
        {
            string from = Directory.CreateDirectory(System.IO.Path.Combine(root, "from")).FullName;
            string to = Directory.CreateDirectory(System.IO.Path.Combine(root, "to")).FullName;
            for (int index = 0; index < FileCount; index++)
            {
                await File.WriteAllTextAsync(System.IO.Path.Combine(from, $"söng {index}.txt"), $"{index}");
            }

            int asked = 0;
            uint effect = OnWindowThread(() =>
            {
                var files = new Win32DragDrop.FileData(() =>
                {
                    asked++;
                    return new OsDragExport { Files = [.. Directory.EnumerateFiles(from).Select(path => new OsExportFile(path))] };
                });
                return DropOnFolder(to, files, () => Directory.GetFiles(to).Length == FileCount);
            });

            await Assert.That(effect).IsEqualTo(OleResult.EffectCopy);
            await Assert.That(asked).IsEqualTo(1);
            await Assert.That(Directory.GetFiles(from).Length).IsEqualTo(FileCount);
            await Assert.That(Directory.GetFiles(to).Length).IsEqualTo(FileCount);
            await Assert.That(await File.ReadAllTextAsync(System.IO.Path.Combine(to, "söng 7.txt"))).IsEqualTo("7");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task AFailureInTheAppsCode_IsKept_AndNothingIsGiven()
    {
        var files = new Win32DragDrop.FileData(() => throw new InvalidOperationException("no files"));
        OleFormat format = OleFormat.Files;
        int result = files.GetData(in format, out OleMedium medium);
        await Assert.That(result).IsEqualTo(OleResult.Failed);
        await Assert.That(medium.Handle).IsEqualTo((nint)0);
        await Assert.That(() => files.Failure!.Throw()).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task WhatIsSaidOfAFile_IsWhatItIs()
    {
        string path = System.IO.Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "12345");
            var file = Win32DragDrop.Describe([path], withSizes: true).Files[0];
            await Assert.That(file).IsEqualTo(new OsDroppedFile(path, System.IO.Path.GetFileName(path), "tmp", 5));
            await Assert.That(Win32DragDrop.Describe([path], withSizes: false).Files[0].SizeBytes).IsEqualTo(0);
            await Assert.That(Win32DragDrop.Describe([System.IO.Path.GetTempPath()], withSizes: true).Files[0].SizeBytes).IsEqualTo(0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task WindowsRunsADrag_WithOurObjects_AndEndsItWhenTold()
    {
        int asked = 0;
        var source = new GivesUpAtOnce();
        uint result = OnWindowThread(() =>
        {
            // Windows asks the source when the mouse does something. Told so by a message to the window it made for
            // the drag, on this thread, the user's own mouse has no part in it.
            uint thread = GetCurrentThreadId();
            using var nudge = new Timer(_ =>
            {
                var info = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
                if (GetGUIThreadInfo(thread, ref info) && info.Capture != 0)
                {
                    PostMessageW(info.Capture, 0x0200, 1, 0); // WM_MOUSEMOVE, MK_LBUTTON
                }
            }, null, 50, 50);
            return (uint)Win32DragDrop.Drag(new Win32DragDrop.FileData(() =>
            {
                asked++;
                return new OsDragExport();
            }), source);
        });
        await Assert.That((int)result).IsEqualTo(OleResult.Cancel);
        await Assert.That(source.Asked).IsGreaterThanOrEqualTo(1);
        await Assert.That(asked).IsEqualTo(0);

        var real = new Win32DragDrop.Source();
        await Assert.That(real.QueryContinueDrag(0, 1)).IsEqualTo(OleResult.Ok);
        await Assert.That(real.QueryContinueDrag(0, 0)).IsEqualTo(OleResult.DropNow);
        await Assert.That(real.QueryContinueDrag(1, 1)).IsEqualTo(OleResult.Cancel);
    }

    [GeneratedComClass]
    internal sealed partial class GivesUpAtOnce : IOleDropSource
    {
        internal int Asked;

        public int QueryContinueDrag(int isEscapePressed, uint keys)
        {
            Asked++;
            return OleResult.Cancel;
        }

        public int GiveFeedback(uint effect) => OleResult.UseDefaultCursors;
    }

    [Test]
    public async Task AWindowTakesFiles_WhereATargetWantsThem_AndGivesThemUpWhenTheyLeave()
    {
        if (Environment.IsPrivilegedProcess)
        {
            // Windows gives such a program no drops this way, and it asks for none.
            await Assert.That(Win32DragDrop.Attach(0, () => null!, () => 1f, () => false, _ => { })).IsNull();
            return;
        }

        List<string> seen = [];
        uint over = 0;
        uint beside = 0;
        uint anywhere = 0;
        bool isOver = false;
        OnWindowThread(() =>
        {
            Node target = new Column(children: []).DropTarget(data => data is OsFileDropData { Files: [{ Name: "a.mp3", Extension: "mp3" }] } files && Note(files), (_, _) => { });
            target.LayoutData.Bounds = new Rect(0, 0, 100, 100);
            target.LayoutData.IsVisible = true;
            var input = new InputDispatcher();
            input.SetRoot(target);

            nint window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 300, 300, 0, 0, 0, 0);
            bool takesAnywhere = false;
            var dragDrop = Win32DragDrop.Attach(window, () => input, () => 1f, () => takesAnywhere, _ => { })!;
            var wrappers = new StrategyBasedComWrappers();
            var registered = (IOleDropTarget)wrappers.GetOrCreateObjectForComInstance(GetPropW(window, "OleDropTargetInterface"), CreateObjectFlags.UniqueInstance);
            nint data = Win32DragDrop.ComPointer<IOleDataObject>(new Win32DragDrop.FileData(() => new OsDragExport { Files = [new OsExportFile(@"C:\music\a.mp3")] }));

            over = OleResult.EffectCopy | OleResult.EffectLink | 2;
            registered.DragEnter(data, 1, At(50, 50), ref over);
            isOver = DragState.IsDragging && InputDispatcher.IsDragDropActive;
            beside = over;
            registered.DragOver(1, At(200, 200), ref beside);
            takesAnywhere = true;
            anywhere = OleResult.EffectCopy;
            registered.DragOver(1, At(200, 200), ref anywhere);
            registered.DragLeave();
            Marshal.Release(data);
            dragDrop.Detach();
            DestroyWindow(window);
            return 0;

            bool Note(OsFileDropData files)
            {
                seen.Add(files.Files[0].Path);
                return true;
            }

            Win32.POINT At(int x, int y)
            {
                Win32.POINT origin = default;
                Win32.ScreenToClient(window, ref origin);
                return new Win32.POINT { x = x - origin.x, y = y - origin.y };
            }
        });

        await Assert.That(over).IsEqualTo(OleResult.EffectCopy);
        await Assert.That(isOver).IsTrue();
        await Assert.That(beside).IsEqualTo(OleResult.EffectNone);
        await Assert.That(anywhere).IsEqualTo(OleResult.EffectCopy);
        await Assert.That(seen[0]).IsEqualTo(@"C:\music\a.mp3");
        await Assert.That(DragState.IsDragging).IsFalse();
        await Assert.That(InputDispatcher.IsDragDropActive).IsFalse();
    }

    private static uint OnWindowThread(Func<uint> action)
    {
        uint result = 0;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Marshal.ThrowExceptionForHR(OleInitialize(0));
                result = action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return failure is null ? result : throw new InvalidOperationException("The drop failed.", failure);
    }

    private static uint DropOnFolder(string folder, Win32DragDrop.FileData files, Func<bool> isDone)
    {
        Guid shellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        Guid uiObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5"); // BHID_SFUIObject
        Guid dropTarget = typeof(IOleDropTarget).GUID;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(folder, 0, in shellItem, out IShellItem item));
        Marshal.ThrowExceptionForHR(item.BindToHandler(0, in uiObject, in dropTarget, out nint pointer));
        var wrappers = new StrategyBasedComWrappers();
        var target = (IOleDropTarget)wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        Marshal.Release(pointer);

        nint data = Win32DragDrop.ComPointer<IOleDataObject>(files);
        const uint LeftButton = 1;
        uint effect = OleResult.EffectCopy;
        Marshal.ThrowExceptionForHR(target.DragEnter(data, LeftButton, default, ref effect));
        uint offered = effect;
        effect = OleResult.EffectCopy;
        Marshal.ThrowExceptionForHR(target.Drop(data, 0, default, ref effect));

        // The shell copies in its own time, and needs this thread's messages meanwhile.
        long end = Environment.TickCount64 + 110_000;
        while (!isDone() && Environment.TickCount64 < end)
        {
            while (Win32.PeekMessageW(out Win32.MSG message, 0, 0, 0, 1))
            {
                _ = Win32.DispatchMessageW(in message);
            }

            Thread.Sleep(5);
        }

        Marshal.Release(data);
        return offered;
    }

    [GeneratedComInterface]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    internal partial interface IShellItem
    {
        [PreserveSig]
        int BindToHandler(nint context, in Guid handler, in Guid wanted, out nint result);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread
    {
        internal int Size;
        internal uint Flags;
        internal nint Active;
        internal nint Focus;
        internal nint Capture;
        internal nint MenuOwner;
        internal nint MoveSize;
        internal nint Caret;
        internal long CaretTopLeft;
        internal long CaretBottomRight;
    }

    [LibraryImport("kernel32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint thread, ref GuiThread info);

    [LibraryImport("user32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateWindowExW(uint extended, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetPropW(nint window, string name);

    [LibraryImport("ole32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int OleInitialize(nint reserved);

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid wanted, out IShellItem item);
}
