using Application.Analysis.Caches;
using Application.Scanner;
using Xunit;

namespace Application.Tests;

public class DevCacheAndStartupTests
{
    [Fact]
    public async Task DevCacheCleaner_ScansAndCleansCustomCacheFolder()
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), "DevCacheTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempFolder);

        try
        {
            var dummyFile = Path.Combine(tempFolder, "package.tar.gz");
            await File.WriteAllBytesAsync(dummyFile, new byte[1024 * 64]); // 64 KB

            var customDefs = new[]
            {
                ("test-cache", "Test Cache", "Test Tool", tempFolder, "Dossier de cache de test.")
            };

            var cleaner = new DevCacheCleaner(customDefinitions: customDefs);
            var result = await cleaner.ScanCachesAsync();

            Assert.Single(result.Items);
            var item = result.Items[0];
            Assert.Equal("Test Cache", item.Name);
            Assert.True(item.SizeBytes >= 1024 * 64);
            Assert.True(item.SafeToClean);

            // Tester le nettoyage du cache
            bool cleaned = await cleaner.CleanCacheAsync(item);
            Assert.True(cleaned);
            Assert.False(File.Exists(dummyFile));
            Assert.True(Directory.Exists(tempFolder)); // Le dossier conteneur est conservé, seul son contenu est purgé
        }
        finally
        {
            if (Directory.Exists(tempFolder))
            {
                try { Directory.Delete(tempFolder, true); } catch { }
            }
        }
    }

    [Fact]
    public void StartupSoftwareScanner_ScansRegistryWithoutError()
    {
        var items = StartupSoftwareScanner.ScanStartupItems();
        Assert.NotNull(items);
        foreach (var item in items)
        {
            Assert.NotEmpty(item.Name);
            Assert.NotEmpty(item.Command);
        }
    }
}
