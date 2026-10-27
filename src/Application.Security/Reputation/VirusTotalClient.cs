using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Application.Security.Reputation;

public sealed class VirusTotalClient : IVirusTotalClient
{
    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, ReputationReport> _cache = new(StringComparer.OrdinalIgnoreCase);

    public VirusTotalClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
    }

    public async Task<ReputationReport> CheckHashAsync(
        string sha256,
        string? apiKey,
        bool hasConsent,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sha256))
        {
            return new ReputationReport
            {
                Sha256 = sha256 ?? "",
                Verdict = ReputationVerdict.Error,
                ErrorMessage = "Empreinte SHA-256 manquante."
            };
        }

        // Cache en mémoire pour éviter d'épuiser le quota gratuit (4 requêtes/minute)
        if (_cache.TryGetValue(sha256, out var cached))
        {
            return cached;
        }

        if (!hasConsent)
        {
            return new ReputationReport
            {
                Sha256 = sha256,
                Verdict = ReputationVerdict.ConsentRequired,
                ErrorMessage = "L'envoi réseau de l'empreinte nécessite votre accord dans les Paramètres."
            };
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ReputationReport
            {
                Sha256 = sha256,
                Verdict = ReputationVerdict.NotConfigured,
                ErrorMessage = "Aucune clé API renseignée. Ajoutez votre clé dans l'onglet Paramètres."
            };
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.virustotal.com/api/v3/files/{sha256.Trim()}");
            request.Headers.Add("x-apikey", apiKey.Trim());
            request.Headers.Add("User-Agent", "SoftwareManager/1.8 (Windows Desktop)");

            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                var unknownReport = new ReputationReport
                {
                    Sha256 = sha256,
                    Verdict = ReputationVerdict.Unknown,
                    Permalink = $"https://www.virustotal.com/gui/file/{sha256}"
                };
                _cache[sha256] = unknownReport;
                return unknownReport;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new ReputationReport
                {
                    Sha256 = sha256,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = "Clé API VirusTotal non reconnue ou désactivée par le fournisseur."
                };
            }

            if (response.StatusCode == (HttpStatusCode)429)
            {
                return new ReputationReport
                {
                    Sha256 = sha256,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = "Quota de requêtes VirusTotal atteint. Veuillez patienter avant de renouveler."
                };
            }

            if (!response.IsSuccessStatusCode)
            {
                return new ReputationReport
                {
                    Sha256 = sha256,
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
                    Sha256 = sha256,
                    Verdict = ReputationVerdict.Error,
                    ErrorMessage = "Format de réponse inattendu du service VirusTotal."
                };
            }

            int malicious = 0;
            int suspicious = 0;
            int undetected = 0;
            int harmless = 0;

            if (attributes.TryGetProperty("last_analysis_stats", out var stats))
            {
                malicious = stats.TryGetProperty("malicious", out var m) ? m.GetInt32() : 0;
                suspicious = stats.TryGetProperty("suspicious", out var s) ? s.GetInt32() : 0;
                undetected = stats.TryGetProperty("undetected", out var u) ? u.GetInt32() : 0;
                harmless = stats.TryGetProperty("harmless", out var h) ? h.GetInt32() : 0;
            }

            int repScore = 0;
            if (attributes.TryGetProperty("reputation", out var rep))
            {
                repScore = rep.GetInt32();
            }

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
                Sha256 = sha256,
                Verdict = verdict,
                MaliciousCount = malicious,
                SuspiciousCount = suspicious,
                UndetectedCount = undetected,
                HarmlessCount = harmless,
                ReputationScore = repScore,
                LastAnalysisDate = scanDate,
                TopThreatNames = threats,
                Permalink = $"https://www.virustotal.com/gui/file/{sha256}"
            };

            _cache[sha256] = report;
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
                Sha256 = sha256,
                Verdict = ReputationVerdict.Error,
                ErrorMessage = $"Échec de connexion au service : {ex.Message}"
            };
        }
    }
}
