namespace SDFormatterPro.Models;

public enum DeviceType
{
    SdCard,
    MicroSdCard,
    RemovableStorage,
    ExternalDrive,
    InternalDrive,
    Unknown
}

public enum DeviceSafetyStatus
{
    SafeRemovable,
    ProtectedSystem,
    ProtectedBoot,
    ProtectedInternal,
    RequiresReview,
    WriteProtected,
    DeviceChanged,
    Unsafe,
    EmptySlot
}

public enum FormatJobStatus
{
    Idle,
    Queued,
    Preparing,
    Formatting,
    Verifying,
    Completed,
    Failed,
    Disconnected,
    Cancelled
}

public enum TargetFileSystem
{
    Auto,
    exFAT,
    FAT32,
    NTFS
}

public enum FormatMode
{
    Quick,
    Full
}
