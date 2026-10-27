using System;
using System.IO;
using System.Reactive.Disposables;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace TT_Lab.Libraries;

/// <summary>
/// Hard links: another name of a file, sharing its bytes with the name it was made of. A staging folder links the disc's files instead of
/// copying gigabytes, so whatever writes into one of its files writes into the disc's: what's put in place of a linked file is a file of
/// its own moved over its name (<see cref="TT_Lab.Discs.DiscStaging"/>)
/// </summary>
internal static partial class HardLinks
{
    private const int CurrentDirectory = -100;
    private const uint StatxInode = 0x100;
    private const int StatxSize = 0x100;
    private const int StatxInodeOffset = 32;
    private const int StatxDeviceOffset = 136;
    private const int HandleInformationSize = 52;
    private const int HandleVolumeOffset = 28;
    private const int HandleIndexOffset = 44;
    private const UInt32 DeleteAccess = 0x10000;
    private const UInt32 ReadAttributesAccess = 0x80;
    private const UInt32 WriteAttributesAccess = 0x100;
    private const UInt32 ShareEverything = 0x7;
    private const UInt32 OpenExisting = 3;
    private const UInt32 OpenReparsePoint = 0x200000;
    private const Int32 FileBasicInfo = 0;
    private const Int32 FileDispositionInfo = 4;
    private const Int32 FileDispositionInfoEx = 21;
    private const UInt32 DispositionDelete = 0x1;
    private const UInt32 DispositionPosixSemantics = 0x2;
    private const UInt32 DispositionIgnoreReadOnly = 0x10;
    private const UInt32 ReadOnlyAttribute = 0x1;
    private const UInt32 NormalAttribute = 0x80;
    private const UInt32 SettableAttributes = 0x31A7;

    // Tests take the file systems that can't link (another volume, FAT) through it, for the flow they run in alone
    private static readonly AsyncLocal<bool> LinksRefused = new();

    /// <summary>
    /// Makes <paramref name="link"/> another name of <paramref name="existing"/> (a symbolic link's final target), false when the file
    /// system doesn't (another volume, a file system without hard links, a name that's there already, no permission)
    /// </summary>
    public static bool TryLink(string existing, string link)
    {
        ArgumentException.ThrowIfNullOrEmpty(existing);
        ArgumentException.ThrowIfNullOrEmpty(link);
        if (LinksRefused.Value)
        {
            return false;
        }

        var target = FinalTarget(existing);
        try
        {
            return OperatingSystem.IsWindows()
                ? CreateHardLink(Win32Path(link), Win32Path(target), IntPtr.Zero)
                : Link(target, Path.GetFullPath(link)) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Makes <paramref name="destination"/> a link to <paramref name="source"/>, or a copy of it with its write time where the file system
    /// can't link it. Whether it linked
    /// </summary>
    /// <exception cref="IOException">The destination is there already: nothing is written into it, which would be into every name of
    /// its file</exception>
    public static bool LinkOrCopy(string source, string destination)
    {
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new IOException($"{destination} is there already, a link or a copy only goes where nothing is");
        }

        if (TryLink(source, destination))
        {
            return true;
        }

        CopyKeepingTime(source, destination);
        return false;
    }

    // A copy written where nothing is, with the source's write time: a copy of its size and time is up to date
    internal static void CopyKeepingTime(string source, string destination)
    {
        var target = FinalTarget(source);
        File.Copy(target, destination, false);
        File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(target));
    }

    // Takes the name away, the file's other names keep it as it is (nothing there, nothing to do). Windows deletes no name of a read-only file,
    // and the attribute is the file's, every name's: clearing it to delete a staged link took it off the disc's file for good
    internal static void Unlink(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows() && File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
        {
            UnlinkReadOnly(path);
        }
    }

    // Deleted through a handle: since Windows 10 1809 with the flag that ignores the attribute, before it or where the file system lacks it
    // the attribute is taken off, the name marked for deletion and the attribute put back, which the file's other names keep (Cygwin's way)
    private static unsafe void UnlinkReadOnly(string path)
    {
        using var handle = CreateFile(Win32Path(path), DeleteAccess | ReadAttributesAccess | WriteAttributesAccess, ShareEverything, IntPtr.Zero, OpenExisting,
            OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException($"{path} couldn't be deleted: {Marshal.GetLastPInvokeErrorMessage()}");
        }

        var flags = DispositionDelete | DispositionPosixSemantics | DispositionIgnoreReadOnly;
        if (SetFileInformationByHandle(handle, FileDispositionInfoEx, &flags, sizeof(UInt32)))
        {
            return;
        }

        var basic = new BasicInformation();
        if (!GetFileInformationByHandleEx(handle, FileBasicInfo, &basic, (UInt32)sizeof(BasicInformation)))
        {
            throw new IOException($"{path} couldn't be deleted: {Marshal.GetLastPInvokeErrorMessage()}");
        }

        // Times of 0 are left as they are, so are attributes of 0; only the ones that can be set, with the normal one, like SetFileAttributesW
        var attributes = basic.FileAttributes & SettableAttributes;
        var writable = new BasicInformation { FileAttributes = attributes & ~ReadOnlyAttribute | NormalAttribute };
        var kept = new BasicInformation { FileAttributes = attributes | NormalAttribute };
        Byte delete = 1;
        if (!SetFileInformationByHandle(handle, FileBasicInfo, &writable, (UInt32)sizeof(BasicInformation)))
        {
            throw new IOException($"{path} couldn't be deleted: {Marshal.GetLastPInvokeErrorMessage()}");
        }

        var deleted = SetFileInformationByHandle(handle, FileDispositionInfo, &delete, sizeof(Byte));
        var error = Marshal.GetLastPInvokeErrorMessage();
        // The name goes once the handle is closed, whatever the attribute is by then
        SetFileInformationByHandle(handle, FileBasicInfo, &kept, (UInt32)sizeof(BasicInformation));
        if (!deleted)
        {
            throw new IOException($"{path} couldn't be deleted: {error}");
        }
    }

    // Whether the two names are one file (links of each other, a symbolic link's target), null when the system can't tell
    internal static bool? AreSameFile(string first, string second)
    {
        var firstId = FileId(first);
        var secondId = FileId(second);
        return firstId == null || secondId == null ? null : firstId == secondId;
    }

    // What follows refuses links, in the flow it's made in, until it's disposed
    internal static IDisposable RefuseLinks()
    {
        var before = LinksRefused.Value;
        LinksRefused.Value = true;
        return Disposable.Create(() => LinksRefused.Value = before);
    }

    // link(2) makes a link of a symbolic link itself, which points elsewhere from the link's folder, and a symbolic link's length is its own
    internal static string FinalTarget(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, true)?.FullName ?? Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Path.GetFullPath(path);
        }
    }

    // The volume and the file's number on it: Linux's device and inode, Windows' volume serial and file index
    private static unsafe (UInt64 Volume, UInt64 Index)? FileId(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var information = stackalloc Byte[HandleInformationSize];
                if (!GetFileInformationByHandle(handle, information))
                {
                    return null;
                }

                var index = (UInt64)(*(UInt32*)(information + HandleIndexOffset)) << 32 | *(UInt32*)(information + HandleIndexOffset + 4);
                return (*(UInt32*)(information + HandleVolumeOffset), index);
            }

            if (!OperatingSystem.IsLinux())
            {
                return null;
            }

            // statx's layout is the same on every architecture, stat's isn't
            var status = stackalloc Byte[StatxSize];
            if (Statx(CurrentDirectory, Path.GetFullPath(path), 0, StatxInode, status) != 0 || (*(UInt32*)status & StatxInode) == 0)
            {
                return null;
            }

            var device = (UInt64)(*(UInt32*)(status + StatxDeviceOffset)) << 32 | *(UInt32*)(status + StatxDeviceOffset + 4);
            return (device, *(UInt64*)(status + StatxInodeOffset));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    // CreateHardLinkW takes paths past MAX_PATH with the prefix that leaves them as they are, full and with backslashes
    private static string Win32Path(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return full;
        }

        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Link(string existing, string link);

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int Statx(int directory, string path, int flags, uint mask, Byte* status);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string link, string existing, IntPtr securityAttributes);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandle(SafeFileHandle file, Byte* information);

    // FILE_BASIC_INFO
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation
    {
        public Int64 CreationTime;
        public Int64 LastAccessTime;
        public Int64 LastWriteTime;
        public Int64 ChangeTime;
        public UInt32 FileAttributes;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, UInt32 desiredAccess, UInt32 shareMode, IntPtr securityAttributes, UInt32 creationDisposition,
        UInt32 flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle file, Int32 informationClass, void* information, UInt32 size);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, Int32 informationClass, void* information, UInt32 size);
}
