using Application.Core.Models;

namespace Application.Security.Pua;

public interface IPuaDetector
{
    /// <summary>
    /// Analyse un logiciel installé à partir des règles identifiées et datées.
    /// Renvoie null si aucune anomalie PUA n'est constatée.
    /// </summary>
    PuaDetection? Analyze(InstalledSoftware software);

    /// <summary>
    /// Enregistre un logiciel comme approuvé / faux positif par décision explicite de l'utilisateur.
    /// </summary>
    void MarkAsFalsePositive(string softwareId);

    /// <summary>
    /// Retire un logiciel de la liste des faux positifs approuvés.
    /// </summary>
    void UnmarkFalsePositive(string softwareId);

    /// <summary>
    /// Vérifie si un logiciel est marqué comme faux positif approuvé.
    /// </summary>
    bool IsMarkedAsFalsePositive(string softwareId);
}
