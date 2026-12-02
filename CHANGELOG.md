# Changelog

Toutes les modifications notables de **SoftwareManager** sont documentées dans ce fichier.

## [0.0.2] — 2026-12-02

### Ajouté
- **Système d'internationalisation (i18n)** complet Français / Anglais (`Strings.resx`, `Strings.fr.resx`, `Strings.en.resx`, `LocalizationManager`, extension WPF `{loc:Tr}`).
- **Système de mise à jour applicative GitHub (Stable & Nightly)** (`GitHubAppUpdateService`, vérification SemVer + pré-versions Nightly, vérification SHA-256, téléchargement et redémarrage automatique).
- **Workflows GitHub Actions** : `ci.yml` (compilation & tests Windows), `release.yml` (packaging ZIP + SHA-256 et publication GitHub Release), `nightly.yml` (pré-versions Nightly automatisées).
- Licence MIT (`LICENSE`) et tests dédiés `LocalizationAndUpdateTests`.

### Amélioré
- **Scanners multi-sources** :
  - `PackageManagerScanner` : découpage par colonnes alignées de `winget list` (FR/EN) et résolution explicite des exécutables WinGet / Chocolatey / Scoop.
  - `DevToolsScanner` : exécution parallèle des outils CLI, détection GCC / Clang et résolution des chemins d'installation via `PATH`.
  - `PortableSoftwareScanner` : scan élargi aux lecteurs fixes et `%LOCALAPPDATA%\Programs`.
  - `AppxSoftwareScanner` & `RegistrySoftwareScanner` : extraction du logo depuis `AppxManifest.xml`, lecture d'architecture binaire PE (`x86` / `x64` / `Arm64`) et support `Inno Setup: App Path`.
  - `SoftwareDeduplicator` : fusion inter-sources des outils DevTools singletons.
- **Mises à jour & Désinstallation** : support unifié `WinGet`, `Chocolatey` et `Scoop` avec journalisation dans `IRecoveryService` et connexion directe vers l'analyse des résidus.
- **Design & Fiabilité** : thème Obsidienne & Azur Machined, correction des bindings XAML, filtres, graphiques disque et prévention des faux positifs sur les processus fantômes et journaux XML d'événements.
