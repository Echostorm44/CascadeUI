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

    [LibraryImport("ole32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int OleInitialize(nint reserved);

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid wanted, out IShellItem item);
}
