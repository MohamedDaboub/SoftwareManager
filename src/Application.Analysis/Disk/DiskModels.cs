using System;
using System.Collections.Generic;
using System.IO;

namespace Application.Analysis.Disk;

public sealed record DiskDriveInfo(
    string DriveLetter,
    string VolumeLabel,
    long TotalSizeBytes,
    long FreeSpaceBytes,
    long UsedSpaceBytes,
    string DriveFormat,
    DriveType DriveType)
{
    public double PercentUsed
    {
        get => TotalSizeBytes > 0 ? (double)UsedSpaceBytes / TotalSizeBytes * 100.0 : 0.0;
        init { }
    }

    public double PercentFree
    {
        get => TotalSizeBytes > 0 ? (double)FreeSpaceBytes / TotalSizeBytes * 100.0 : 0.0;
        init { }
    }

    public string DisplayName => string.IsNullOrWhiteSpace(VolumeLabel)
        ? $"Disque local ({DriveLetter})"
        : $"{VolumeLabel} ({DriveLetter})";

    public string StatusColor => PercentUsed switch
    {
        >= 90.0 => "#EF4444", // Rouge critique
        >= 75.0 => "#F59E0B", // Orange attention
        _ => "#10B981"        // Vert sain
    };
}

public sealed record DiskCategoryBreakdown(
    long TotalDiskSizeBytes,
    long FreeSpaceBytes,
    long ApplicationsSizeBytes,
    long CachesSizeBytes,
    long UserDataSizeBytes,
    long TempFilesSizeBytes,
    long SystemAndOtherSizeBytes)
{
    public double AppsPercent => TotalDiskSizeBytes > 0 ? (double)ApplicationsSizeBytes / TotalDiskSizeBytes * 100.0 : 0.0;
    public double CachesPercent => TotalDiskSizeBytes > 0 ? (double)CachesSizeBytes / TotalDiskSizeBytes * 100.0 : 0.0;
    public double UserDataPercent => TotalDiskSizeBytes > 0 ? (double)UserDataSizeBytes / TotalDiskSizeBytes * 100.0 : 0.0;
    public double TempPercent => TotalDiskSizeBytes > 0 ? (double)TempFilesSizeBytes / TotalDiskSizeBytes * 100.0 : 0.0;
    public double SystemPercent => TotalDiskSizeBytes > 0 ? (double)SystemAndOtherSizeBytes / TotalDiskSizeBytes * 100.0 : 0.0;
    public double FreePercent => TotalDiskSizeBytes > 0 ? (double)FreeSpaceBytes / TotalDiskSizeBytes * 100.0 : 0.0;
}

public enum LargeItemKind
{
    GenericFolder,
    NodeModules,
    BuildCache,
    GameFolder,
    ArchiveOrIso,
    VirtualMachineOrVhd,
    TemporaryFolder,
    AppData
}

public sealed record LargeFolderItem(
    string FullPath,
    string Name,
    long SizeBytes,
    DateTime LastModified,
    LargeItemKind Kind,
    string Description,
    bool IsProtected);

public sealed record LargeFileItem(
    string FullPath,
    string FileName,
    string Extension,
    long SizeBytes,
    DateTime LastModified,
    string CategoryDescription,
    bool IsProtected);

public sealed record DiskScanStatistics(
    DateTime ScanDate,
    TimeSpan Duration,
    int ScannedDirectoriesCount,
    int ScannedFilesCount,
    int AccessDeniedErrorsCount);
