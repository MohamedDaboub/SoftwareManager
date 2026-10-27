using System.Net;
using System.Security.Cryptography;
using System.Text;
using Application.Analysis.Security;
using Application.Core.Models;
using Application.Security.Pua;
using Application.Security.Reputation;
using Application.Security.Signatures;
using Xunit;

namespace Application.Tests;

public class SecurityAndReputationTests
{
    [Fact]
    public async Task FileHashCalculator_ComputesCorrectSha256()
    {
        var calculator = new FileHashCalculator();
        var tempFile = Path.Combine(Path.GetTempPath(), $"test_hash_{Guid.NewGuid():N}.txt");
        const string content = "SoftwareManager Version 1.8 Security Test";

        try
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            await File.WriteAllBytesAsync(tempFile, bytes);

            // Calcul attendu
            using var sha = SHA256.Create();
            var expectedBytes = sha.ComputeHash(bytes);
            var expectedHex = Convert.ToHexStringLower(expectedBytes);

            var result = await calculator.ComputeSha256Async(tempFile);
            Assert.Equal(expectedHex, result);

            var syncResult = calculator.ComputeSha256(tempFile);
            Assert.Equal(expectedHex, syncResult);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task FileHashCalculator_ReturnsNullForMissingFile()
    {
        var calculator = new FileHashCalculator();
        var result = await calculator.ComputeSha256Async(@"C:\NonExistent_Path_123456789.dll");
        Assert.Null(result);
    }

    [Fact]
    public void AuthenticodeVerifier_ValidatesWindowsSystemBinary()
    {
        var verifier = new AuthenticodeVerifier();
        var explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!File.Exists(explorerPath))
        {
            explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "reg.exe");
        }

        if (File.Exists(explorerPath))
        {
            var info = verifier.Verify(explorerPath);
            Assert.True(info.Status == AuthenticodeStatus.Valid, $"Status: {info.Status}, WVT: 0x{info.WinVerifyTrustResult:X8}, Publisher: {info.Publisher}");
            Assert.True(info.IsTrusted);
            Assert.NotNull(info.Publisher);
            Assert.Contains("Microsoft", info.Publisher);
            Assert.NotNull(info.CertificateThumbprint);
        }
    }

    [Fact]
    public void AuthenticodeVerifier_HandlesUnsignedFile()
    {
        var verifier = new AuthenticodeVerifier();
        var tempFile = Path.Combine(Path.GetTempPath(), $"unsigned_app_{Guid.NewGuid():N}.exe");

        try
        {
            // Écrire un fichier factice non signé
            File.WriteAllText(tempFile, "MZFacticeNonSigneHeader");

            var info = verifier.Verify(tempFile);
            Assert.Equal(AuthenticodeStatus.Unsigned, info.Status);
            Assert.False(info.IsTrusted);
            Assert.Contains("Non signé", info.StatusLabel);
            Assert.Contains("open-source", info.Explanation); // Respect de la règle déontologique
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void AuthenticodeVerifier_HandlesMissingFile()
    {
        var verifier = new AuthenticodeVerifier();
        var info = verifier.Verify(@"C:\Chemin_Inexistant_ABCDEF.exe");
        Assert.Equal(AuthenticodeStatus.FileNotFound, info.Status);
    }

    [Fact]
    public void PuaDetector_DetectsKnownAdwareAndHijackers()
    {
        var detector = new PuaDetector();

        // 1. Barre d'outils
        var askSw = T.Sw("Ask Toolbar for Internet Explorer", publisher: "Ask.com");
        var askDetection = detector.Analyze(askSw);
        Assert.NotNull(askDetection);
        Assert.Equal(PuaCategory.ObsoleteToolbar, askDetection.Category);
        Assert.Equal("PUA.TOOLBAR.01", askDetection.RuleId);
        Assert.Contains("ralentissent les navigateurs", askDetection.Explanation);

        // 2. Search Hijacker
        var webComp = T.Sw("Web Companion", publisher: "Lavasoft");
        var hijackDetection = detector.Analyze(webComp);
        Assert.NotNull(hijackDetection);
        Assert.Equal(PuaCategory.SearchHijacker, hijackDetection.Category);

        // 3. Scareware
        var segurazo = T.Sw("Segurazo Antivirus", publisher: "Segurazo");
        var scareDetection = detector.Analyze(segurazo);
        Assert.NotNull(scareDetection);
        Assert.Equal(PuaCategory.DeceptiveOptimizer, scareDetection.Category);

        // 4. Logiciel sain
        var vscode = T.Sw("Visual Studio Code", publisher: "Microsoft Corporation");
        var cleanDetection = detector.Analyze(vscode);
        Assert.Null(cleanDetection);
    }

    [Fact]
    public void PuaDetector_AllowsMarkingAndUnmarkingFalsePositives()
    {
        var detector = new PuaDetector();
        var software = T.Sw("Web Companion", publisher: "Lavasoft");

        // Analyse initiale -> détecté
        var initial = detector.Analyze(software);
        Assert.NotNull(initial);
        Assert.False(initial.IsWhitelisted);
        Assert.False(detector.IsMarkedAsFalsePositive(software.Id));

        // Marquer comme faux positif approuvé
        detector.MarkAsFalsePositive(software.Id);
        Assert.True(detector.IsMarkedAsFalsePositive(software.Id));

        var afterWhitelist = detector.Analyze(software);
        Assert.NotNull(afterWhitelist);
        Assert.True(afterWhitelist.IsWhitelisted);

        // Démarquer
        detector.UnmarkFalsePositive(software.Id);
        Assert.False(detector.IsMarkedAsFalsePositive(software.Id));
    }

    [Fact]
    public async Task VirusTotalClient_RequiresConsent()
    {
        var client = new VirusTotalClient();
        var report = await client.CheckHashAsync("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "test-api-key", hasConsent: false);

        Assert.Equal(ReputationVerdict.ConsentRequired, report.Verdict);
        Assert.Contains("consentement", report.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VirusTotalClient_RequiresApiKey()
    {
        var client = new VirusTotalClient();
        var report = await client.CheckHashAsync("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "", hasConsent: true);

        Assert.Equal(ReputationVerdict.NotConfigured, report.Verdict);
    }

    private class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    [Fact]
    public async Task VirusTotalClient_ParsesCleanResponse()
    {
        const string json = """
        {
          "data": {
            "attributes": {
              "last_analysis_stats": {
                "harmless": 0,
                "malicious": 0,
                "suspicious": 0,
                "undetected": 72,
                "timeout": 0
              },
              "last_analysis_results": {},
              "reputation": 45,
              "last_analysis_date": 1700000000
            }
          }
        }
        """;

        var handler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var client = new VirusTotalClient(new HttpClient(handler));
        var report = await client.CheckHashAsync("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "dummy_key", hasConsent: true);

        Assert.Equal(ReputationVerdict.Clean, report.Verdict);
        Assert.Equal(72, report.TotalEngines);
        Assert.Equal(0, report.MaliciousCount);
        Assert.Equal("0/72", report.DetectionRatio);
    }

    [Fact]
    public async Task VirusTotalClient_ParsesMaliciousResponse()
    {
        const string json = """
        {
          "data": {
            "attributes": {
              "last_analysis_stats": {
                "harmless": 0,
                "malicious": 14,
                "suspicious": 2,
                "undetected": 54,
                "timeout": 0
              },
              "last_analysis_results": {
                "Microsoft": { "category": "malicious", "result": "Trojan:Win32/Wacatac.B!ml" },
                "Kaspersky": { "category": "malicious", "result": "HEUR:Trojan.Win32.Generic" }
              },
              "reputation": -50,
              "last_analysis_date": 1700000000
            }
          }
        }
        """;

        var handler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var client = new VirusTotalClient(new HttpClient(handler));
        var report = await client.CheckHashAsync("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "dummy_key", hasConsent: true);

        Assert.Equal(ReputationVerdict.Malicious, report.Verdict);
        Assert.Equal(14, report.MaliciousCount);
        Assert.Equal(2, report.SuspiciousCount);
        Assert.Equal("16/70", report.DetectionRatio);
        Assert.NotEmpty(report.TopThreatNames);
    }

    [Fact]
    public async Task VirusTotalClient_HandlesNotFoundAsUnknown()
    {
        var handler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = new VirusTotalClient(new HttpClient(handler));
        var report = await client.CheckHashAsync("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "dummy_key", hasConsent: true);

        Assert.Equal(ReputationVerdict.Unknown, report.Verdict);
        Assert.Contains("virustotal.com/gui/file", report.Permalink);
    }

    [Fact]
    public async Task SoftwareSecurityService_AuditsSoftwareCorrectly()
    {
        var verifier = new AuthenticodeVerifier();
        var hasher = new FileHashCalculator();
        var pua = new PuaDetector();
        var vt = new VirusTotalClient();
        var service = new SoftwareSecurityService(verifier, hasher, vt, pua);

        var sw = T.Sw("Ask Toolbar", publisher: "Ask.com");
        var report = await service.AuditSoftwareAsync(sw);

        Assert.NotNull(report);
        Assert.True(report.IsAnalyzed);
        Assert.NotNull(report.PuaAlert);
        Assert.Equal(OverallSecurityStatus.Warning, report.OverallStatus);
    }
}
