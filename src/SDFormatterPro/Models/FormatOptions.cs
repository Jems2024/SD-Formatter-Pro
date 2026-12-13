using System;
using System.Text;

namespace SDFormatterPro.Models;

public class FormatOptions
{
    public const long Fat32MaxWindowsBytes = 34359738368L; // 32 GiB

    public TargetFileSystem FileSystem { get; set; } = TargetFileSystem.exFAT;
    public string VolumeLabel { get; set; } = "SD_CARD";
    public bool AutoNumberLabels { get; set; } = false;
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
        // SDSC / SDHC (<= 32 GiB) -> FAT32
        // SDXC / SDUC (> 32 GiB) -> exFAT
        return capacityBytes > Fat32MaxWindowsBytes ? "exFAT" : "FAT32";
    }

    public static bool IsOversizedForWindowsFat32(string resolvedFileSystem, long capacityBytes)
    {
        return string.Equals(resolvedFileSystem, "FAT32", StringComparison.OrdinalIgnoreCase)
               && capacityBytes > Fat32MaxWindowsBytes;
    }

    /// <summary>
    /// Sanitizes a volume label for Windows FAT32 (max 11 chars) or exFAT/NTFS (max 15 chars),
    /// removing illegal characters and optionally appending a zero-padded batch index (_01, _02...).
    /// </summary>
    public static string SanitizeVolumeLabel(string? rawLabel, string resolvedFileSystem, int? sequenceNumber = null)
    {
        int maxLen = string.Equals(resolvedFileSystem, "FAT32", StringComparison.OrdinalIgnoreCase) ? 11 : 15;

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(rawLabel))
        {
            foreach (char c in rawLabel.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else if (char.IsWhiteSpace(c))
                {
                    sb.Append('_');
                }
            }
        }

        string cleanBase = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(cleanBase))
        {
            cleanBase = "SD_CARD";
        }

        if (sequenceNumber.HasValue && sequenceNumber.Value > 0)
        {
            string suffix = $"_{sequenceNumber.Value:D2}";
            int maxBaseLen = Math.Max(1, maxLen - suffix.Length);
            if (cleanBase.Length > maxBaseLen)
            {
                cleanBase = cleanBase.Substring(0, maxBaseLen).TrimEnd('_');
            }
            return $"{cleanBase}{suffix}";
        }

        return cleanBase.Length > maxLen ? cleanBase.Substring(0, maxLen) : cleanBase;
    }
}
