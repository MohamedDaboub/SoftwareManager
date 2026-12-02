# SoftwareManager v0.0.2

<p align="center">
  <strong>Gestionnaire Windows avancé, désinstallateur propre, analyseur disque, auditeur de sécurité et conseiller IA local/cloud</strong>
</p>

<p align="center">
  <a href="https://github.com/MohamedDaboub/SoftwareManager/actions/workflows/ci.yml"><img src="https://github.com/MohamedDaboub/SoftwareManager/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
  <a href="https://github.com/MohamedDaboub/SoftwareManager/releases"><img src="https://img.shields.io/github/v/release/MohamedDaboub/SoftwareManager?include_prereleases" alt="Releases" /></a>
  <img src="https://img.shields.io/badge/.NET-10.0--windows-512BD4" alt=".NET 10" />
  <img src="https://img.shields.io/badge/i18n-FR%20%7C%20EN-38BDF8" alt="FR / EN" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-34D399" alt="MIT License" /></a>
</p>

---

## Nouveautés de la v0.0.2

- **Internationalisation complète (i18n FR / EN)** : bascule instantanée entre **Français** et **Anglais** depuis *Paramètres*, reposant sur des ressources `.resx` et l'extension WPF `{loc:Tr}` sans redémarrage.
- **Mises à jour applicatives Stable & Nightly** : vérification automatique et manuelle sur GitHub Releases avec support des canaux **Stable** et **Nightly** (pré-versions quotidiennes), vérification d'empreinte **SHA-256** et auto-déploiement en 1 clic.
- **Détection multi-sources enrichie** :
  - `PackageManagerScanner` : parsing aligné par colonnes `winget list` (FR/EN), résolution automatique des chemins `WinGet` / `Scoop` / `Chocolatey`.
  - `PortableSoftwareScanner` : exploration multi-lecteurs (`PortableApps`, `Tools`, `Portable`, `Apps`, `Bin`, `%LOCALAPPDATA%\Programs`).
  - `DevToolsScanner` : détection parallèle via CLI + résolution de chemins réels dans `PATH` (`dotnet`, `Visual Studio`, `Git`, `Node.js`, `Python`, `Rust`, `Go`, `CMake`, `Ninja`, `GCC`, `Clang`, `Java`).
  - `AppxSoftwareScanner` & `RegistrySoftwareScanner` : extraction du manifeste/icône AppX, détection PE x86/x64/Arm64 et dédoublonnage inter-sources (`SoftwareDeduplicator`).
- **Design Obsidienne & Azur Machined** : surfaces en couches, bordures capillaires, filigranes de recherche unifiés et contrastes haute lisibilité.

---

## Architecture Technique

```text
SoftwareManager/
├── .github/workflows/             # CI (.NET 10), Nightly builds & Release pipelines
├── src/
│   ├── Application.Core/          # Modèles de domaine, i18n (.resx), SemVer & GitHub Updater, clients LLM
│   ├── Application.Security/      # Garde-fous PathGuard & RegistryGuard (protection Windows)
│   ├── Application.Scanner/       # Détection Registre 32/64b, AppX/MSIX, WinGet/Choco/Scoop, DevTools, Portables
│   ├── Application.Analysis/      # Tailles réelles, Nettoyage, Doublons SHA-256, NTFS CompactOS, Démarrage, Santé, Dépendances, Récupération
│   ├── Application.Uninstaller/   # Planificateur et exécuteur sécurisé (MSI, Win32, AppX, WinGet, Scoop, Choco, Portable)
│   ├── Application.Storage/       # Persistance atomique JSON, historique, cache et exports CSV/JSON/HTML
│   └── Application.UI/            # Interface WPF (.NET 10, MVVM CommunityToolkit, WPF-UI & MaterialDesign)
└── tests/
    └── Application.Tests/         # Suite automatisée xUnit (Sécurité, Scanners, i18n, Updater, BAML)
```

---

## Prérequis & Lancement

- **OS** : Windows 10 / 11 (x64)
- **SDK** : [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (ou version autonome portable via [GitHub Releases](https://github.com/MohamedDaboub/SoftwareManager/releases))

```powershell
# Cloner le dépôt
git clone https://github.com/MohamedDaboub/SoftwareManager.git
cd SoftwareManager

# Restaurer, compiler et lancer les tests
dotnet test SoftwareManager.slnx

# Lancer l'application
dotnet run --project src/Application.UI/Application.UI.csproj
```

---

## Canaux de Mise à Jour (Stable & Nightly)

Dans **Paramètres → Langue & Mises à jour** :
- **Stable** : ne propose que les versions officielles taguées (`v0.0.2`, `v0.0.3`, …).
- **Nightly** : active la détection des builds pré-release générés automatiquement à chaque évolution sur `main` ou via le workflow nocturne (`v0.0.3-nightly.*`).

---

## Licence

Distribué sous licence [MIT](LICENSE).
