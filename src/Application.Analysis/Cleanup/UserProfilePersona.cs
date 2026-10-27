using System;
using System.Collections.Generic;

namespace Application.Analysis.Cleanup;

public enum UserProfileKind
{
    StandardUser = 0,
    Gamer = 1,
    DotNetDeveloper = 2,
    CppDeveloper = 3,
    WebDeveloper = 4
}

public sealed record UserProfileDefinition(
    UserProfileKind Kind,
    string Icon,
    string Name,
    string ShortDescription,
    string AdviceDetails)
{
    public static IReadOnlyList<UserProfileDefinition> GetAllProfiles() => new[]
    {
        new UserProfileDefinition(
            Kind: UserProfileKind.StandardUser,
            Icon: "💼",
            Name: "Utilisateur Standard",
            ShortDescription: "Bureautique, navigation, multimédia",
            AdviceDetails: "Priorise le nettoyage des applications inutilisées, des versions obsolètes et des outils de développement non nécessaires."),

        new UserProfileDefinition(
            Kind: UserProfileKind.Gamer,
            Icon: "🎮",
            Name: "Joueur PC",
            ShortDescription: "Jeux vidéo, lanceurs Steam/Epic, shaders GPU",
            AdviceDetails: "Protège scrupuleusement les lanceurs de jeux, identifie les vieux redistribuables et optimise les caches volumineux de shaders."),

        new UserProfileDefinition(
            Kind: UserProfileKind.DotNetDeveloper,
            Icon: "💻",
            Name: "Développeur .NET",
            ShortDescription: "C#, .NET SDKs, Visual Studio, NuGet",
            AdviceDetails: "Préserve les runtimes et SDKs .NET récents, cible les anciens SDKs obsolètes et les caches NuGet massifs."),

        new UserProfileDefinition(
            Kind: UserProfileKind.CppDeveloper,
            Icon: "⚡",
            Name: "Développeur C / C++",
            ShortDescription: "CMake, Ninja, MSBuild, GCC, Clang, vcpkg",
            AdviceDetails: "Sécurise vos compilateurs C/C++ et chaînes d'outils, recommande la purge des caches de compilation intermédiaires."),

        new UserProfileDefinition(
            Kind: UserProfileKind.WebDeveloper,
            Icon: "🌐",
            Name: "Développeur Web & Mobile",
            ShortDescription: "Node.js, npm, Python, Git, Docker, Android",
            AdviceDetails: "Protège votre environnement Node.js/Python, met l'accent sur les dossiers node_modules orphelins et caches de paquets.")
    };
}
