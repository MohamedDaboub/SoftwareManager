using System.Text.RegularExpressions;

namespace Application.Core.Services.Llm;

/// <summary>Un message de conversation envoyé à un modèle (role : system, user ou assistant).</summary>
public sealed record LlmMessage(string Role, string Content);

/// <summary>Paramètres d'une requête de génération, indépendants du fournisseur.</summary>
public sealed record LlmRequest
{
    public required IReadOnlyList<LlmMessage> Messages { get; init; }
    public double Temperature { get; init; } = 0.3;
    public int MaxTokens { get; init; } = 1200;

    /// <summary>Demande une sortie JSON stricte (analyse structurée).</summary>
    public bool JsonOutput { get; init; }

    /// <summary>Schéma JSON optionnel (utilisé par Ollama pour contraindre la sortie).</summary>
    public string? JsonSchema { get; init; }
}

public enum AiErrorKind
{
    Unreachable,
    Timeout,
    Unauthorized,
    ModelNotFound,
    RateLimited,
    BadResponse,
    Other
}

/// <summary>Erreur de fournisseur IA avec un message directement affichable à l'utilisateur.</summary>
public sealed class AiProviderException : Exception
{
    public AiErrorKind Kind { get; }

    public AiProviderException(AiErrorKind kind, string message, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
    }
}

public interface ILlmClient
{
    string ProviderName { get; }
    string ActiveModel { get; }
    string Model { get; }

    /// <summary>Génère la réponse en flux : chaque élément est un fragment de texte.</summary>
    IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken ct);
}

/// <summary>Utilitaires partagés pour normaliser les conversations avant envoi.</summary>
public static class LlmMessageUtil
{
    /// <summary>
    /// Retire les messages système, fusionne les tours consécutifs du même rôle, supprime les tours
    /// « assistant » en tête (ex. message d'accueil) et garantit que la conversation finit par l'utilisateur.
    /// Indispensable pour Claude, et bénéfique pour les petits modèles locaux.
    /// </summary>
    public static List<LlmMessage> NormalizeTurns(IEnumerable<LlmMessage> messages)
    {
        var result = new List<LlmMessage>();
        foreach (var m in messages)
        {
            if (string.IsNullOrWhiteSpace(m.Content)) continue;
            string role = m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            if (m.Role.Equals("system", StringComparison.OrdinalIgnoreCase)) continue;

            if (result.Count == 0 && role == "assistant") continue;

            if (result.Count > 0 && result[^1].Role == role)
                result[^1] = result[^1] with { Content = result[^1].Content + "\n\n" + m.Content };
            else
                result.Add(new LlmMessage(role, m.Content));
        }

        while (result.Count > 0 && result[^1].Role != "user")
            result.RemoveAt(result.Count - 1);

        return result;
    }

    public static string JoinSystem(IEnumerable<LlmMessage> messages) =>
        string.Join("\n\n", messages
            .Where(m => m.Role.Equals("system", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(m.Content))
            .Select(m => m.Content));
}

/// <summary>
/// Retire les blocs de raisonnement &lt;think&gt;…&lt;/think&gt; émis par certains modèles (deepseek-r1, qwen3…).
/// </summary>
public static class ThinkTagFilter
{
    private const string Open = "<think>";
    private const string Close = "</think>";

    public static string Strip(string raw, bool final = true)
    {
        if (string.IsNullOrEmpty(raw)) return "";

        var sb = new System.Text.StringBuilder();
        int i = 0;
        while (i < raw.Length)
        {
            int start = raw.IndexOf(Open, i, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                sb.Append(raw, i, raw.Length - i);
                break;
            }

            sb.Append(raw, i, start - i);
            int end = raw.IndexOf(Close, start + Open.Length, StringComparison.OrdinalIgnoreCase);
            if (end < 0) { i = raw.Length; break; } // bloc non fermé : tout le reste est du raisonnement
            i = end + Close.Length;
        }

        string visible = sb.ToString();

        // En cours de flux, ne pas afficher un début de balise ("<thi") qui sera masqué au fragment suivant.
        if (!final)
        {
            for (int len = Math.Min(Open.Length - 1, visible.Length); len > 0; len--)
            {
                if (Open.StartsWith(visible[^len..], StringComparison.OrdinalIgnoreCase))
                {
                    visible = visible[..^len];
                    break;
                }
            }
        }

        return final ? visible.Trim() : visible.TrimStart();
    }

    /// <summary>Extrait le premier objet JSON équilibré d'un texte (gère les blocs ```json).</summary>
    public static string? ExtractJsonObject(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = Regex.Replace(text, @"```(?:json)?", "", RegexOptions.IgnoreCase);

        int start = text.IndexOf('{');
        if (start < 0) return null;

        int depth = 0;
        bool inString = false, escape = false;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (inString)
            {
                if (escape) escape = false;
                else if (c == '\\') escape = true;
                else if (c == '"') inString = false;
                continue;
            }

            if (c == '"') inString = true;
            else if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0) return text.Substring(start, i - start + 1);
            }
        }

        return null;
    }
}
