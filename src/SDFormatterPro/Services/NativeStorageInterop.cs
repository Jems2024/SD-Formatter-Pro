using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace SDFormatterPro.Services;

public sealed class NativeFormatOutcome
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public bool WasCancelled { get; init; }
}

internal static class NativeStorageInterop
{
    private const uint FMIFS_HARDDISK = 0x0C;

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

    private enum FmifsCallbackCommand : uint
    {
        Progress = 0,
        DoneWithStructure = 1,
        InsufficientRights = 6,
        FsNotSupported = 7,
        VolumeInUse = 8,
        Done = 11,
        ClusterSizeTooSmall = 16,
        WriteProtected = 19
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate byte FmifsCallbackDelegate(
        FmifsCallbackCommand command,
        uint subAction,
        IntPtr actionInfo);

    [DllImport("fmifs.dll", EntryPoint = "FormatEx", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern void FormatEx(
        string driveRoot,
        uint mediaFlag,
        string fileSystemName,
        string label,
        [MarshalAs(UnmanagedType.Bool)] bool quickFormat,
        uint clusterSize,
        FmifsCallbackDelegate callback);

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
    /// Formats a mounted volume natively using Windows FMIFS.dll (FormatEx) with real-time OS callbacks
    /// and clean instant cancellation without spawning any external powershell.exe process.
    /// </summary>
    public static NativeFormatOutcome FormatVolumeNative(
        char driveLetterChar,
        string fileSystem,
        string sanitizedLabel,
        bool quickFormat,
        Action<int>? onProgressPercent,
        CancellationToken cancellationToken)
    {
        string driveRoot = $"{char.ToUpperInvariant(driveLetterChar)}:\\";
        bool completedOk = false;
        bool wasCancelled = false;
        string? specificError = null;

        FmifsCallbackDelegate callback = (command, subAction, actionInfo) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                wasCancelled = true;
                return 0; // Returning FALSE (0) cleanly instructs FMIFS to abort immediately
            }

            switch (command)
            {
                case FmifsCallbackCommand.Progress:
                    if (actionInfo != IntPtr.Zero)
                    {
                        int pct = Math.Clamp(Marshal.ReadInt32(actionInfo), 0, 100);
                        onProgressPercent?.Invoke(pct);
                    }
                    break;

                case FmifsCallbackCommand.InsufficientRights:
                    specificError = "Permisos de administrador insuficientes";
                    break;

                case FmifsCallbackCommand.FsNotSupported:
                    specificError = string.Equals(fileSystem, "FAT32", StringComparison.OrdinalIgnoreCase)
                        ? "Windows limita FAT32 a 32 GB (selecciona AUTO o exFAT)"
                        : $"Sistema de archivos {fileSystem} no admitido en esta unidad";
                    break;

                case FmifsCallbackCommand.VolumeInUse:
                    specificError = "Memoria en uso por otra ventana o programa";
                    break;

                case FmifsCallbackCommand.WriteProtected:
                    specificError = "🔒 Protegida contra escritura";
                    break;

                case FmifsCallbackCommand.ClusterSizeTooSmall:
                    specificError = "Tamaño de clúster incompatible con la capacidad";
                    break;

                case FmifsCallbackCommand.Done:
                    if (actionInfo != IntPtr.Zero)
                    {
                        // FMIFS DONE passes PBOOLEAN (1-byte UCHAR), NOT a 4-byte INT
                        completedOk = Marshal.ReadByte(actionInfo) != 0;
                    }
                    break;
            }

            return 1; // TRUE (1) to continue formatting
        };

        try
        {
            FormatEx(
                driveRoot,
                FMIFS_HARDDISK,
                fileSystem,
                sanitizedLabel,
                quickFormat,
                0, // Default optimal allocation unit size for capacity
                callback);
        }
        finally
        {
            GC.KeepAlive(callback);
        }

        if (wasCancelled || cancellationToken.IsCancellationRequested)
        {
            return new NativeFormatOutcome
            {
                Success = false,
                WasCancelled = true,
                ErrorMessage = "Operación cancelada"
            };
        }

        if (!completedOk)
        {
            return new NativeFormatOutcome
            {
                Success = false,
                ErrorMessage = specificError ?? "Windows no pudo completar el formateo de la unidad"
            };
        }

        return new NativeFormatOutcome { Success = true };
    }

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
