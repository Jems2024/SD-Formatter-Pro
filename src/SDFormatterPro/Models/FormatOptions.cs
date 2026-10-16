namespace SDFormatterPro.Models;

public class FormatOptions
{
    public TargetFileSystem FileSystem { get; set; } = TargetFileSystem.exFAT;
    public string VolumeLabel { get; set; } = "SD_CARD";
    public bool QuickFormat { get; set; } = true;
    public bool VerifyAfterFormat { get; set; } = true;
    public bool EjectAfterFormat { get; set; } = false;
    public bool IsDryRun { get; set; } = false;

    public string ResolveFileSystemForCapacity(long capacityBytes)
    {
        if (FileSystem != TargetFileSystem.Auto)
        {
            return FileSystem.ToString();
        }

        // AUTO decision rule:
        // SDSC (<= 2GB) -> FAT16/FAT32
        // SDHC (4GB - 32GB) -> FAT32
        // SDXC / SDUC (> 32GB) -> exFAT
        long thirtyTwoGb = 34359738368L; // 32 GiB
        return capacityBytes > thirtyTwoGb ? "exFAT" : "FAT32";
    }
}
