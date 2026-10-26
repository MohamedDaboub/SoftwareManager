# SoftwareManager — Gestionnaire Avancé et Désinstallation Propre sur Windows

SoftwareManager est une application Windows complète, moderne et sécurisée permettant de détecter, analyser, évaluer l'espace disque, gérer et désinstaller proprement les logiciels, outils et composants de développement présents sur votre PC.

---

## 1. Architecture Technique

Le projet adopte une architecture modulaire stricte garantissant une séparation nette des responsabilités, la sécurité des opérations et la testabilité automatisée :

```
SoftwareManager/
├── src/
│   ├── Application.Core/          # Modèles de domaine, abstractions, dédoublonnage, versioning
│   ├── Application.Security/      # Garde-fous PathGuard & RegistryGuard (protection stricte de Windows)
│   ├── Application.Scanner/       # Moteurs de détection (Registre 32/64b, AppX, Winget/Choco/Scoop, DevTools, Portables)
│   ├── Application.Analysis/      # Calcul des tailles réelles, Nettoyage Intelligent & Résidus post-désinstallation
│   ├── Application.Uninstaller/   # Planificateur et exécuteur de désinstallation (MSI, AppX, CLI, Portables, UAC)
│   ├── Application.Storage/       # Persistance atomique JSON (historique, logs, cache, exports CSV/JSON)
│   └── Application.UI/            # Interface graphique moderne WPF XAML avec pattern MVVM et Thème Sombre
└── tests/
    └── Application.Tests/         # 81 tests automatisés xUnit (Sécurité, Détection, Nettoyage, Tailles, Désinstallation)
```

### Choix technologiques :
- **Langage & Framework** : C# 13, .NET 10 LTS (`net10.0-windows`).
- **Interface graphique** : WPF avec le pattern MVVM (`CommunityToolkit.Mvvm`) et Injection de Dépendances (`Microsoft.Extensions.DependencyInjection`).
- **Thème UI** : Sombre moderne, ergonomique, responsive, avec cartes d'indicateurs de performance et icônes claires.
- **Sécurité** : `PathGuard` et `RegistryGuard` empêchent formellement toute modification des dossiers système (`C:\Windows`, `System32`, `WindowsApps`), des ruches critiques et des données personnelles.
- **Mode hors-ligne** : Aucune donnée personnelle transmise sur Internet, fonctionnement 100% autonome et local.

---

## 2. Fonctionnalités Principales

- **Détection Multi-Sources** :
  - Applications Win32 et MSI (registre HKLM et HKCU, vues 32 et 64 bits).
  - Applications Microsoft Store et packages AppX/MSIX.
  - Gestionnaires de paquets : Winget, Chocolatey, Scoop.
  - Outils de développement : .NET SDKs & Runtimes, Visual Studio, CMake, Ninja, MSBuild, GCC, Clang, Python, Node.js, Java, Git, Rust, Go.
  - Applications portables identifiées de manière prudente dans les répertoires dédiés.
- **Calcul Précis de la Taille** :
  - Distinction claire entre la taille déclarée dans le registre et la taille réelle mesurée sur le disque.
  - Évaluation des répertoires associés (Cache AppData\Local, Données utilisateur AppData\Roaming, ProgramData).
- **Désinstallation Propre et Sécurisée** :
  - Privilégie le désinstalleur officiel enregistré, Windows Installer (`msiexec /x`) ou `Remove-AppxPackage`.
  - Intégration UAC native de Windows.
  - Jamais de suppression brutale de dossiers comme méthode par défaut.
- **Nettoyage Intelligent du PC** :
  - Classement automatisé en 4 catégories : *Probablement inutile*, *À vérifier*, *Potentiellement nécessaire*, *Composant système protégé*.
  - Explications claires des raisons et dépendances.
  - Mode simulation (*Dry Run*) sans altération du système.
- **Analyse des Résidus** :
  - Détection post-désinstallation des dossiers orphelins, fichiers temporaires, raccourcis brisés et clés de registre résiduelles.
- **Historique & Journalisation** :
  - Journal complet des opérations avec codes de sortie et espace libéré.
- **Exportations** :
  - Exportation complète de l'inventaire en CSV et JSON.

---

## 3. Guide de Lancement

Consultez le fichier complet [LANCER_APPLICATION.md](file:///c:/Users/33665/Desktop/projet/27_app-insallar/SoftwareManager/LANCER_APPLICATION.md) ou exécutez directement :

```powershell
# Lancer l'application
dotnet run --project src\Application.UI\Application.UI.csproj

# Ou double-cliquer sur le script :
Lancer.bat

# Lancer la suite de tests
dotnet test
```
