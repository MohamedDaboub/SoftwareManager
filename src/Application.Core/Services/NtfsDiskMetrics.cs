using System.Runtime.InteropServices;

namespace Application.Core.Services;

public readonly record struct NtfsFileId(uint VolumeSerialNumber, ulong FileIndex);

public readonly record struct NtfsFileMetrics(
    bool HasIdentity,
    NtfsFileId FileId,
    uint NumberOfLinks,
    long PhysicalBytes,
    long LogicalBytes,
    bool IsCloudPlaceholder);

public readonly record struct NtfsDirectoryMetrics(
    long PhysicalBytes,
    long LogicalBytes,
    long ReclaimableBytes,
    long SharedHardlinkBytes,
    int UniqueFileCount,
    int TotalFileReferenceCount,
    int ExternallyHardlinkedFileCount);

/// <summary>
/// Mesure précise de l'occupation disque Windows/NTFS :
/// - Utilise la taille physique réellement allouée sur disque (GetCompressedFileSizeW : fichiers sparse, CompactOS, NTFS compressés).
/// - Ignore les fichiers purement cloud non matérialisés (OneDrive Offline / RecallOnDataAccess).
/// - Déduplique les liens durs NTFS (hardlinks) par (VolumeSerialNumber, FileIndex) pour éviter tout double comptage.
/// - Distingue l'espace réellement libérable (tous les liens durs présents dans le dossier) de l'espace partagé (ex: magasin pnpm lié dans node_modules).
/// </summary>
public static class NtfsDiskMetrics
{
    private const uint FileShareAll = 0x00000001 | 0x00000002 | 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint InvalidFileSize = 0xFFFFFFFF;
    private const int AttrRecallOnOpen = 0x00040000;
    private const int AttrRecallOnDataAccess = 0x00400000;

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(IntPtr hFile, out ByHandleFileInformation lpFileInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);

    public static bool IsCloudOnlyPlaceholder(FileAttributes attributes)
    {
        int raw = (int)attributes;
        return (attributes & FileAttributes.Offline) != 0 ||
               (raw & AttrRecallOnDataAccess) != 0 ||
               (raw & AttrRecallOnOpen) != 0;
    }

    public static NtfsFileMetrics InspectFile(FileInfo file)
    {
        long logical = 0;
        FileAttributes attrs;
        try
        {
            attrs = file.Attributes;
            logical = file.Length;
        }
        catch
        {
            return new NtfsFileMetrics(false, default, 1, 0, 0, false);
        }

        if (!OperatingSystem.IsWindows())
        {
            return new NtfsFileMetrics(false, default, 1, logical, logical, false);
        }

        if (IsCloudOnlyPlaceholder(attrs))
        {
            return new NtfsFileMetrics(false, default, 1, 0, logical, true);
        }

        long physical = GetPhysicalSizeOnDisk(file.FullName, logical);
        if (TryGetFileIdentity(file.FullName, out var id, out uint links))
        {
            return new NtfsFileMetrics(true, id, Math.Max(1u, links), physical, logical, false);
        }

        return new NtfsFileMetrics(false, default, 1, physical, logical, false);
    }

    public static long GetPhysicalSizeOnDisk(string path, long logicalFallback)
    {
        if (!OperatingSystem.IsWindows()) return logicalFallback;
        try
        {
            uint low = GetCompressedFileSizeW(path, out uint high);
            if (low != InvalidFileSize || Marshal.GetLastWin32Error() == 0)
            {
                return ((long)high << 32) | low;
            }
        }
        catch { }

        return logicalFallback;
    }

    public static bool TryGetFileIdentity(string path, out NtfsFileId fileId, out uint numberOfLinks)
    {
        fileId = default;
        numberOfLinks = 1;
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            IntPtr handle = CreateFileW(
                path,
                0, // Query metadata only; works even on locked files
                FileShareAll,
                IntPtr.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                IntPtr.Zero);

            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                return false;

            try
            {
                if (GetFileInformationByHandle(handle, out var info))
                {
                    ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
                    fileId = new NtfsFileId(info.VolumeSerialNumber, index);
                    numberOfLinks = Math.Max(1u, info.NumberOfLinks);
                    return true;
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        catch { }

        return false;
    }

    public static NtfsDirectoryMetrics MeasureDirectory(
        string directoryPath,
        CancellationToken ct = default,
        HashSet<NtfsFileId>? externalSeenFileIds = null,
        IReadOnlySet<string>? excludedDirectories = null,
        int maxDepth = int.MaxValue)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return default;

        var rootNormalized = NormalizePath(directoryPath);
        var uniqueByInode = new Dictionary<NtfsFileId, (long Physical, long Logical, uint TotalLinks, int SeenLinks)>();
        long fallbackPhysical = 0;
        long fallbackLogical = 0;
        int fallbackFiles = 0;
        int totalRefs = 0;

        var stack = new Stack<(string Path, int Depth)>();
        stack.Push((directoryPath, 0));

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (currentDir, depth) = stack.Pop();
            if (depth > maxDepth) continue;

            if (excludedDirectories != null && excludedDirectories.Count > 0)
            {
                var normCurrent = NormalizePath(currentDir);
                if (normCurrent != rootNormalized && excludedDirectories.Contains(normCurrent))
                    continue;
            }

            DirectoryInfo dirInfo;
            try
            {
                dirInfo = new DirectoryInfo(currentDir);
                // Ne jamais suivre les jonctions/liens symboliques enfants pour éviter les boucles infinies et doubles comptes
                if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0 &&
                    !string.Equals(NormalizePath(currentDir), rootNormalized, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            try
            {
                foreach (var file in dirInfo.EnumerateFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    var m = InspectFile(file);
                    totalRefs++;

                    if (m.IsCloudPlaceholder)
                        continue;

                    if (m.HasIdentity)
                    {
                        if (uniqueByInode.TryGetValue(m.FileId, out var existing))
                        {
                            uniqueByInode[m.FileId] = (
                                Math.Max(existing.Physical, m.PhysicalBytes),
                                Math.Max(existing.Logical, m.LogicalBytes),
                                Math.Max(existing.TotalLinks, m.NumberOfLinks),
                                existing.SeenLinks + 1);
                        }
                        else
                        {
                            if (externalSeenFileIds != null && !externalSeenFileIds.Add(m.FileId))
                                continue;

                            uniqueByInode[m.FileId] = (m.PhysicalBytes, m.LogicalBytes, m.NumberOfLinks, 1);
                        }
                    }
                    else
                    {
                        fallbackPhysical += m.PhysicalBytes;
                        fallbackLogical += m.LogicalBytes;
                        fallbackFiles++;
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            if (depth >= maxDepth) continue;

            try
            {
                foreach (var subDir in dirInfo.EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;

                        if (excludedDirectories != null && excludedDirectories.Contains(NormalizePath(subDir.FullName)))
                            continue;

                        stack.Push((subDir.FullName, depth + 1));
                    }
                    catch { }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        long physicalSum = fallbackPhysical;
        long logicalSum = fallbackLogical;
        long reclaimableSum = fallbackPhysical;
        long sharedSum = 0;
        int extLinkedCount = 0;

        foreach (var entry in uniqueByInode.Values)
        {
            physicalSum += entry.Physical;
            logicalSum += entry.Logical;
            if (entry.SeenLinks >= entry.TotalLinks || entry.TotalLinks <= 1)
            {
                reclaimableSum += entry.Physical;
            }
            else
            {
                sharedSum += entry.Physical;
                extLinkedCount++;
            }
        }

        return new NtfsDirectoryMetrics(
            PhysicalBytes: physicalSum,
            LogicalBytes: logicalSum,
            ReclaimableBytes: reclaimableSum,
            SharedHardlinkBytes: sharedSum,
            UniqueFileCount: uniqueByInode.Count + fallbackFiles,
            TotalFileReferenceCount: totalRefs,
            ExternallyHardlinkedFileCount: extLinkedCount);
    }

    public static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\', '/');
        }
        catch
        {
            return path.Trim().Trim('"').TrimEnd('\\', '/');
        }
    }

    public static bool PathsOverlap(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        var na = NormalizePath(a) + "\\";
        var nb = NormalizePath(b) + "\\";
        return na.StartsWith(nb, StringComparison.OrdinalIgnoreCase) ||
               nb.StartsWith(na, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Agrège l'espace total consommé par une liste de logiciels en évitant le double comptage
    /// lorsque plusieurs entrées partagent le même InstallLocation ou qu'un dossier mesuré englobe des sous-dossiers.
    /// </summary>
    public static long ConsolidateSoftwareTotalBytes(
        IEnumerable<Models.InstalledSoftware> items,
        string? drivePrefix = null)
    {
        var withLocation = new Dictionary<string, (long Size, bool IsMeasured)>(StringComparer.OrdinalIgnoreCase);
        long unlocatedSum = 0;

        foreach (var s in items)
        {
            long sz = s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0L;
            if (sz <= 0) continue;

            bool hasLoc = !string.IsNullOrWhiteSpace(s.InstallLocation);
            if (!string.IsNullOrWhiteSpace(drivePrefix))
            {
                if (hasLoc && !s.InstallLocation!.StartsWith(drivePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!hasLoc && !drivePrefix.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            if (!hasLoc)
            {
                unlocatedSum += sz;
                continue;
            }

            string norm = NormalizePath(s.InstallLocation!);
            bool isMeasured = s.MeasuredSizeBytes.HasValue;

            if (withLocation.TryGetValue(norm, out var existing))
            {
                // Même répertoire exact : ne pas additionner deux fois
                if (sz > existing.Size || (isMeasured && !existing.IsMeasured))
                    withLocation[norm] = (sz, existing.IsMeasured || isMeasured);
            }
            else
            {
                withLocation[norm] = (sz, isMeasured);
            }
        }

        // Trier par longueur de chemin croissante : les parents mesurés englobent déjà leurs sous-dossiers
        var orderedPaths = withLocation.Keys.OrderBy(p => p.Length).ToList();
        var countedMeasuredParents = new List<string>();
        long locatedSum = 0;

        foreach (var path in orderedPaths)
        {
            string withSlash = path + "\\";
            bool insideMeasuredParent = countedMeasuredParents.Any(parent =>
                withSlash.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase));

            if (insideMeasuredParent)
                continue;

            var entry = withLocation[path];
            locatedSum += entry.Size;
            if (entry.IsMeasured)
            {
                countedMeasuredParents.Add(path);
            }
        }

        return locatedSum + unlocatedSum;
    }
}
