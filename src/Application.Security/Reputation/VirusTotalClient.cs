using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Application.Security.Reputation;

public sealed class VirusTotalClient : IVirusTotalClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly ConcurrentDictionary<string, ReputationReport> _cache = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _cooldownUntilUtc = DateTimeOffset.MinValue;

    public VirusTotalClient(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient == null;
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
    }

    public async Task<ReputationReport> CheckHashAsync(
        string sha256,
        string? apiKey,
        bool hasConsent,
        CancellationToken ct = default)
    {
        var normalizedHash = sha256?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedHash))
        {
            return new ReputationReport
            {
                Sha256 = normalizedHash,
                Verdict = ReputationVerdict.Error,
                ErrorMessage = "Empreinte SHA-256 manquante."
            };
        }

        // Cache en mémoire pour éviter d'épuiser le quota gratuit (4 requêtes/minute)
        if (_cache.TryGetValue(normalizedHash, out var cached))
        {
            return cached;
        }

        if (!hasConsent)
        {
            return new ReputationReport
            {
                Sha256 = normalizedHash,
                Verdict = ReputationVerdict.ConsentRequired,
                ErrorMessage = "L'envoi réseau de l'empreinte nécessite votre accord dans les Paramètres."
            };
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ReputationReport
            {
                Sha256 = normalizedHash,
                Verdict = ReputationVerdict.NotConfigured,
                ErrorMessage = "Aucune clé API renseignée. Ajoutez votre clé dans l'onglet Paramètres."
            };
        }

        if (DateTimeOffset.UtcNow < _cooldownUntilUtc)
        {
            return new ReputationReport
            {
                Sha256 = normalizedHash,
                Verdict = ReputationVerdict.Error,
                ErrorMessage = "Quota de requêtes VirusTotal temporairement limité (429). Patientez quelques secondes."
            };
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.virustotal.com/api/v3/files/{normalizedHash}");
            request.Headers.Add("x-apikey", apiKey.Trim());
            request.Headers.Add("User-Agent", "SoftwareManager/0.0.3 (Windows Desktop)");

            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                var unknownReport = new ReputationReport
                {
                    Sha256 = normalizedHash,
                    Verdict = ReputationVerdict.Unknown,
                    Permalink = $"https://www.virustotal.com/gui/file/{normalizedHash}"
                };
                _cache[normalizedHash] = unknownReport;
                return unknownReport;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new ReputationReport
                {
                    Sha256 = normalizedHash,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = "Clé API VirusTotal non reconnue ou désactivée par le fournisseur."
                };
            }

            if (response.StatusCode == (HttpStatusCode)429)
            {
                _cooldownUntilUtc = DateTimeOffset.UtcNow.AddSeconds(15);
                return new ReputationReport
                {
                    Sha256 = normalizedHash,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = "Quota de requêtes VirusTotal atteint. Veuillez patienter avant de renouveler."
                };
            }

            if (!response.IsSuccessStatusCode)
            {
                return new ReputationReport
                {
                    Sha256 = normalizedHash,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = $"Erreur HTTP VirusTotal : {(int)response.StatusCode} {response.ReasonPhrase}"
                };
            }

            var jsonStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: ct).ConfigureAwait(false);

            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data) || !data.TryGetProperty("attributes", out var attributes))
            {
                return new ReputationReport
                {
                    Sha256 = normalizedHash,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = "Format de réponse inattendu du service VirusTotal."
                };
            }

            static int TryReadInt(JsonElement obj, string propName) =>
                obj.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var val) ? val : 0;

            int malicious = 0;
            int suspicious = 0;
            int undetected = 0;
            int harmless = 0;

            if (attributes.TryGetProperty("last_analysis_stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
            {
                malicious = TryReadInt(stats, "malicious");
                suspicious = TryReadInt(stats, "suspicious");
                undetected = TryReadInt(stats, "undetected");
                harmless = TryReadInt(stats, "harmless");
            }

            int repScore = attributes.ValueKind == JsonValueKind.Object ? TryReadInt(attributes, "reputation") : 0;

            DateTime? scanDate = null;
            if (attributes.TryGetProperty("last_analysis_date", out var lad) && lad.TryGetInt64(out var epochSec))
            {
                scanDate = DateTimeOffset.FromUnixTimeSeconds(epochSec).LocalDateTime;
            }

            var threats = new List<string>();
            if (attributes.TryGetProperty("last_analysis_results", out var results))
            {
                foreach (var prop in results.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("category", out var cat))
                    {
                        var catStr = cat.GetString();
                        if (string.Equals(catStr, "malicious", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(catStr, "suspicious", StringComparison.OrdinalIgnoreCase))
                        {
                            if (prop.Value.TryGetProperty("result", out var res) && !string.IsNullOrWhiteSpace(res.GetString()))
                            {
                                threats.Add($"{prop.Name}: {res.GetString()}");
                                if (threats.Count >= 8) break; // Limiter aux 8 premiers pour clarté UI
                            }
                        }
                    }
                }
            }

            var totalFlags = malicious + suspicious;
            var verdict = totalFlags == 0
                ? ReputationVerdict.Clean
                : (totalFlags <= 3 ? ReputationVerdict.Suspicious : ReputationVerdict.Malicious);

            var report = new ReputationReport
            {
                Sha256 = normalizedHash,
                Verdict = verdict,
                MaliciousCount = malicious,
                SuspiciousCount = suspicious,
                UndetectedCount = undetected,
                HarmlessCount = harmless,
                ReputationScore = repScore,
                LastAnalysisDate = scanDate,
                TopThreatNames = threats,
                Permalink = $"https://www.virustotal.com/gui/file/{normalizedHash}"
            };

            _cache[normalizedHash] = report;
            return report;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ReputationReport
            {
                Sha256 = normalizedHash,
                Verdict = ReputationVerdict.Error,
                ErrorMessage = $"Échec de connexion au service : {ex.Message}"
            };
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }
}
