# Changelog

Toutes les modifications notables de **SoftwareManager** sont documentées dans ce fichier.

## [0.0.3] — 2026-12-04

### Ajouté
- **Double Thème Clair & Sombre dynamique** (*Porcelaine & Cobalt* / *Obsidienne & Azur*) avec persistance dans `settings.json`, sélecteur dans *Paramètres* et bascule rapide dans la barre d'état ([ThemeDark.xaml](src/Application.UI/Themes/ThemeDark.xaml), [ThemeLight.xaml](src/Application.UI/Themes/ThemeLight.xaml), [ThemeManagerService.cs](src/Application.UI/Services/ThemeManagerService.cs)).
- **Service NTFS bas niveau (`NtfsDiskMetrics`)** : mesure de l'espace physique réel (`GetCompressedFileSizeW`), déduplication des liens durs NTFS (`FileIndex`/`NumberOfLinks`), séparation entre espace réellement récupérable (`ReclaimableBytes`) et liens partagés (`SharedHardlinkBytes`), exclusion des fichiers cloud-only OneDrive et consolidation anti-double comptage ([NtfsDiskMetrics.cs](src/Application.Core/Services/NtfsDiskMetrics.cs)).
- **Bouton VirusTotal dans l'inspecteur de sécurité** : câblage complet de `QueryVirusTotalCommand` et de l'état de requête dans *Sécurité & Réputation*.
- **Tests de non-régression** ([AccuracyAndThemeTests.cs](tests/Application.Tests/AccuracyAndThemeTests.cs)) : couverture de la précision NTFS/`pnpm`, des parsers SemVer/déduplication, de la sécurité `PathGuard`/`RegistryGuard`/`OrphanSoftwareCleaner`, du filtrage WER `1001` et de la parité Dark/Light (suite portée à **247 tests**).

### Corrigé & Amélioré
- **Espace disque & bug `pnpm` (30 Go)** : `DevCacheCleaner`, `DiskSizeCalculator`, `DiskSpaceAnalyzer`, `DuplicateFinderService` et `ResidualAnalyzer` mesurent l'espace physique réellement libérable sans compter les hardlinks partagés (`node_modules/.pnpm` ↔ `pnpm/store`), et `DuplicateFinderService` regroupe par taille logique tout en empêchant la suppression de la dernière copie.
- **Détection des versions & inventaire** :
  - `VersionParser` et `SoftwareDeduplicator` choisissent la meilleure version SemVer réelle (ex. `.NET SDK 10.0.103`, `Python 3.12.10` / `3.14.3`, `Docker Desktop 4.83.0`), et fusionnent les dossiers parent/enfant imbriqués.
  - `DevToolsScanner` ignore le stub Store `python.exe` (code `9009`), `PackageManagerScanner` utilise `choco list --local-only`, et `RegistrySoftwareScanner` refuse `Windows\System32` / `Package Cache` comme `InstallLocation`.
- **Sécurité & Désinstallation** :
  - Validation stricte de `s.Id` dans `OrphanSoftwareCleaner`, blocage `\\?\` / `C:foo` / jonctions NTFS dans `PathGuard`, protection `WOW6432Node` dans `RegistryGuard` et vérification `RegistryGuard` dans `SnapshotEngine`.
  - Correction fuite native + détection révoquée (`CERT_E_REVOKED`) dans `AuthenticodeVerifier`, PowerShell `-EncodedCommand` dans `SystemRestoreService`, et libération des réponses HTTP dans tous les clients LLM.
  - Élimination des deadlocks de pipes stdout/stderr sur tous les processus externes (`AppxSoftwareScanner`, `PackageManagerScanner`, `DevToolsScanner`, `FolderCompressionService`, `RecoveryService`, `PackageManagerService`, `StartupManagerService`).
- **Qualité fonctionnelle & Interface** :
  - Correction des faux positifs *Nettoyage intelligent* (`CleanupAnalyzer` sur Microsoft 365 / VS Code / Edge et protection système sous profils dev), *Démarrage* (`OneDrive` vs `Photos` + services Windows indépendants de la locale), *Magasin & Paquets* (conflits WinGet, Scoop `"Results from"` et badge `40` visible dans la barre latérale) et *Santé applicative* (WER `1001` & verrous sur répertoires).
  - Correction de la visibilité texte/contrastes en mode Clair (`MarkdownText`, `PackageStoreView`, `SoftwareListView`, `Styles.xaml`), responsive `WrapPanel` dès `1100 px`, `CultureInfo.InvariantCulture` + BOM UTF-8 dans `ExportService`, et support Nightly affiné dans `GitHubAppUpdateService`.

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
