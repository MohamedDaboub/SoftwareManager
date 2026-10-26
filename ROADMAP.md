# 🗺️ Feuille de Route (Roadmap) — SoftwareManager

Ce document présente la feuille de route du projet **SoftwareManager**, depuis la version actuelle opérationnelle (1.0) jusqu'aux évolutions futures prévues.

---

```mermaid
flowchart LR
    v10["Version 1.0 (Actuelle)<br/>Socle Complet & UI Moderne"] --> v11["Version 1.1 (Court terme)<br/>Icônes, Caches Dev & File d'attente"]
    v11 --> v12["Version 1.2 (Moyen terme)<br/>Restauration Système & Mises à jour 1-Click"]
    v12 --> v20["Version 2.0 (Long terme)<br/>Mode CLI, Snapshot & Entreprise"]
```

---

## 📌 Version 1.0 — Socle Opérationnel (Version Actuelle)
*État : Terminée, testée (82 tests xUnit au vert) et disponible.*

- [x] **Moteur de détection composite multi-sources** :
  - Registre Windows 32 et 64 bits (HKLM & HKCU).
  - Applications Microsoft Store et packages MSIX / AppX.
  - Détection des environnements et SDKs de développement (.NET SDK & Runtimes, Visual Studio, CMake, Ninja, MSBuild, GCC, Clang, Python, Node.js, Java, Git, Rust, Go).
  - Gestionnaires de paquets Windows (Winget, Chocolatey, Scoop).
  - Heuristique prudente pour applications portables dans les dossiers d'outils.
  - Dédoublonnage et consolidation intelligente des entrées.
- [x] **Calcul précis et compartimenté de l'espace disque** :
  - Distinction formelle entre taille déclarée et taille réelle mesurée sur les fichiers.
  - Compartimentation : Répertoire d'installation, Cache local (AppData\Local), Données utilisateur (AppData\Roaming) et Données partagées (ProgramData).
  - Traversée de répertoires sécurisée évitant les points de jonction et les boucles de liens symboliques.
- [x] **Mode « Nettoyage intelligent » du PC** :
  - Classification automatique en 4 catégories :
    1. 🟢 *Probablement inutile* (anciens correctifs .NET remplacés, outils redondants sans dépendance connue).
    2. 🟡 *À vérifier* (versions multiples dont l'usage réel nécessite vérification).
    3. 🔵 *Potentiellement nécessaire* (dernière version de branche, VC++ Redistributables, outils liés à des apps existantes).
    4. ⚪ *Composant système protégé* (composants critiques Windows non désinstallables).
  - Bouton « Vérifier les dépendances ».
  - Mode simulation (*Dry Run*) pour tester les actions sans rien altérer.
  - Récapitulatif avec confirmation explicite avant toute action.
- [x] **Désinstallation propre et sécurisée** :
  - Privilégie le désinstalleur d'origine, Windows Installer (`msiexec /x`) ou PowerShell `Remove-AppxPackage`.
  - Respect de l'UAC Windows.
  - Suppression encadrée des dossiers d'applications portables via `PathGuard`.
- [x] **Analyse des résidus post-désinstallation** :
  - Recherche des répertoires orphelins, fichiers temporaires, raccourcis brisés (.lnk) et clés de registre orphelines.
  - Double verrouillage de sécurité via `PathGuard` et `RegistryGuard`.
- [x] **Interface Graphique WPF Moderne (XAML, MVVM & DI)** :
  - Thème sombre moderne professionnel avec cartes d'indicateurs statistiques.
  - Navigation latérale fluide, recherche instantanée et filtres combinés.
  - Console de test CLI interactive pour exécuter en direct les commandes de version des outils de dev.
- [x] **Persistance, Historique & Exportations** :
  - Stockage atomique JSON local pour l'historique et les journaux de désinstallation.
  - Exportation complète en CSV et JSON.

---

## 🚀 Version 1.1 — Confort, Visuels & Caches Dev (Court Terme)
*Objectif : Améliorer l'expérience visuelle, la rapidité d'exécution et le nettoyage des caches volumineux.*

- [ ] **Extraction des icônes d'applications** :
  - Extraction automatique des icônes réelles des exécutables (`.exe` et `.ico`) via l'API Win32 `SHGetFileInfo` / `ExtractAssociatedIcon`.
  - Affichage direct de l'icône dans la grille de logiciels et le volet de détails.
- [ ] **Nettoyeur de caches de développement volumineux** :
  - Détection et calcul de la taille des caches d'outils souvent oubliés :
    - Cache NuGet (`%userprofile%\.nuget\packages`)
    - Cache npm (`%LocalAppData%\npm-cache`)
    - Cache pip (`%LocalAppData%\pip\cache`)
    - Cache Cargo (`%userprofile%\.cargo\cache`)
    - Cache Gradle (`%userprofile%\.gradle\caches`)
  - Bouton de purge sélective sécurisée.
- [ ] **Désinstallation séquentielle par lot** :
  - File d'attente d'opérations pour désinstaller plusieurs logiciels à la suite sans chevauchement de processus d'installation.
  - Gestion des verrous MSI (`ERROR_INSTALL_ALREADY_RUNNING` - 1618) avec réessai automatique.
- [ ] **Notifications Windows Toast** :
  - Notification native Windows lors de la fin d'une analyse longue ou d'une désinstallation terminée en arrière-plan.

---

## 🛡️ Version 1.2 — Sauvegardes Système & Maintenance Automatisée (Moyen Terme)
*Objectif : Maximiser la sécurité avec la restauration Windows et maintenir les outils à jour.*

- [ ] **Création automatique de Points de Restauration Système** :
  - Intégration de l'API Windows VSS (`SystemRestorePoint`) avant toute désinstallation sensible ou suppression de résidus de registre.
  - Possibilité de restaurer l'état précédent en cas d'erreur.
- [ ] **Gestionnaire de mises à jour en 1 clic** :
  - Pour les logiciels dont une mise à jour a été vérifiée via Winget, ajout d'un bouton « Mettre à jour » exécutant `winget upgrade --id <Id>`.
- [ ] **Gestionnaire de programmes au démarrage (Startup Manager)** :
  - Détection des applications qui se lancent au démarrage de Windows (clés `Run`, `RunOnce` et dossier Démarrage).
  - Possibilité d'activer ou désactiver les lancements automatiques pour accélérer le démarrage du PC.
- [ ] **Génération de rapports PDF / HTML** :
  - Export d'un bilan d'espace disque et d'état du PC sous format PDF ou HTML stylisé.

---

## 🌐 Version 2.0 — Surveillance Temps Réel & Écosystème Avancé (Long Terme)
*Objectif : Couverture système intégrale, traçage d'installation et version CLI.*

- [ ] **Moniteur d'installation en temps réel (Snapshot Engine)** :
  - Capture de l'état du système avant l'installation d'un logiciel inconnu.
  - Capture après l'installation pour identifier chaque fichier, dossier et clé de registre créés.
  - Journal de désinstallation absolue pour suppression chirurgicale sans aucun résidu.
- [ ] **CLI Autonome (Command Line Interface)** :
  - Outil en ligne de commande pour scripts d'automatisation ou serveurs :
    ```powershell
    softwaremanager scan --export json
    softwaremanager cleanup --dry-run
    softwaremanager verify-deps
    ```
- [ ] **Support WSL2 et Conteneurs** :
  - Détection des distributions WSL2 installées et calcul de l'espace occupé par leurs disques virtuels (`.vhdx`).
  - Détection des images et volumes Docker Desktop volumineux.
- [ ] **Base de données SQLite & Multi-profils** :
  - Migration facultative vers SQLite embarqué pour les inventaires volumineux et machines multi-comptes.
