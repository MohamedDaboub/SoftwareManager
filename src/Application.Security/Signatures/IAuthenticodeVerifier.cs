namespace Application.Security.Signatures;

public interface IAuthenticodeVerifier
{
    /// <summary>
    /// Vérifie la signature Authenticode d'un fichier exécutable (.exe, .dll, .sys).
    /// </summary>
    /// <param name="filePath">Chemin d'accès absolu ou relatif vers le binaire.</param>
    /// <returns>Objet d'information détaillé sur la signature et la confiance.</returns>
    AuthenticodeSignatureInfo Verify(string filePath);
}
