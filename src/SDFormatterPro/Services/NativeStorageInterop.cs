using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace SDFormatterPro.Services;

internal static class NativeStorageInterop
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;

    private const uint FSCTL_LOCK_VOLUME = 0x00090018;
    private const uint FSCTL_DISMOUNT_VOLUME = 0x00090020;
    private const uint IOCTL_STORAGE_MEDIA_REMOVAL = 0x002D4804;
    private const uint IOCTL_STORAGE_EJECT_MEDIA = 0x002D4808;

    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlushFileBuffers(IntPtr hFile);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        byte[] lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Flushes OS write buffers to physical NAND flash so cards cannot be corrupted if removed quickly.
    /// </summary>
    public static void FlushVolumeBuffers(char driveLetterChar)
    {
        string volumePath = $@"\\.\{char.ToUpperInvariant(driveLetterChar)}:";
        IntPtr handle = CreateFileW(
            volumePath,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle == INVALID_HANDLE_VALUE || handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            FlushFileBuffers(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Flushes, locks, dismounts, and safely ejects a removable SD/USB volume via Win32 IOCTLs
    /// so the operator can pull cards directly from the USB hub without corruption.
    /// </summary>
    public static bool SafeDismountAndEject(char driveLetterChar)
    {
        string volumePath = $@"\\.\{char.ToUpperInvariant(driveLetterChar)}:";
        IntPtr handle = CreateFileW(
            volumePath,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle == INVALID_HANDLE_VALUE || handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            FlushFileBuffers(handle);

            bool locked = false;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (DeviceIoControl(handle, FSCTL_LOCK_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
                {
                    locked = true;
                    break;
                }
                Thread.Sleep(200);
            }

            bool dismounted = DeviceIoControl(handle, FSCTL_DISMOUNT_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);

            byte[] allowRemoval = { 0 };
            DeviceIoControl(handle, IOCTL_STORAGE_MEDIA_REMOVAL, allowRemoval, (uint)allowRemoval.Length, IntPtr.Zero, 0, out _, IntPtr.Zero);

            bool ejected = DeviceIoControl(handle, IOCTL_STORAGE_EJECT_MEDIA, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);

            return ejected || (locked && dismounted);
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
