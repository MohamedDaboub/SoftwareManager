# 🗺️ Feuille de Route (Roadmap) — SoftwareManager

Ce document présente la feuille de route du projet **SoftwareManager**, depuis la version initiale jusqu'aux évolutions en cours et futures.

---

```mermaid
flowchart LR
    v10["Version 1.0<br/>Socle Complet & UI Moderne"] --> v11["Version 1.1 (Actuelle)<br/>Agent IA, Icônes, Caches Dev & Dédoublonnage"]
    v11 --> v12["Version 1.2 (En cours)<br/>Restauration Système & Mises à jour 1-Click"]
    v12 --> v20["Version 2.0 (Long terme)<br/>Mode CLI, Snapshot & Entreprise"]
```

---

## 📌 Version 1.0 — Socle Opérationnel Initial
*État : Terminée et validée.*

- [x] **Moteur de détection composite multi-sources** :
  - Registre Windows 32 et 64 bits (HKLM & HKCU).
  - Applications Microsoft Store et packages MSIX / AppX.
  - Détection des environnements et SDKs de développement (.NET SDK & Runtimes, Visual Studio, CMake, Ninja, MSBuild, GCC, Clang, Python, Node.js, Java, Git, Rust, Go).
  - Gestionnaires de paquets Windows (Winget, Chocolatey, Scoop).
  - Heuristique prudente pour applications portables dans les dossiers d'outils.
- [x] **Calcul précis et compartimenté de l'espace disque** :
  - Distinction formelle entre taille déclarée et taille réelle mesurée sur les fichiers.
  - Compartimentation : Répertoire d'installation, Cache local (AppData\Local), Données utilisateur (AppData\Roaming) et Données partagées (ProgramData).
  - Traversée de répertoires sécurisée évitant les points de jonction et les boucles de liens symboliques.
- [x] **Mode « Nettoyage intelligent » du PC** :
  - Classification automatique en 4 catégories (Probablement inutile, À vérifier, Potentiellement nécessaire, Composant système protégé).
  - Bouton « Vérifier les dépendances ».
  - Mode simulation (*Dry Run*) pour tester les actions sans rien altérer.
  - Récapitulatif avec confirmation explicite avant toute action.
- [x] **Désinstallation propre et sécurisée** :
  - Privilégie le désinstalleur d'origine, Windows Installer (`msiexec /x`) ou PowerShell `Remove-AppxPackage`.
  - Respect strict de l'UAC Windows.
  - Suppression encadrée des dossiers d'applications portables via `PathGuard`.
- [x] **Analyse des résidus post-désinstallation** :
  - Recherche des répertoires orphelins, fichiers temporaires, raccourcis brisés (.lnk) et clés de registre orphelines.
  - Double verrouillage de sécurité via `PathGuard` et `RegistryGuard`.
- [x] **Interface Graphique WPF Moderne (XAML, MVVM & DI)** :
  - Thème sombre moderne professionnel avec cartes d'indicateurs statistiques.
  - Navigation latérale fluide, recherche instantanée et filtres combinés.
- [x] **Persistance, Historique & Exportations** :
  - Stockage atomique JSON local pour l'historique et les journaux de désinstallation.
  - Exportation complète en CSV et JSON.

---

## 🤖 Version 1.1 — Agent IA, Icônes, Caches Dev & Design 5px (Version Actuelle)
*État : Terminée, 90 tests unitaires xUnit au vert (227 ms).*

- [x] **Agent IA & Conseiller Logiciel (« À quoi sert cette application ? »)** :
  - Base de connaissances intégrée couvrant plus de 150 logiciels majeurs, outils de dev, navigateurs, runtimes, pilotes et composants.
  - Moteur d'analyse heuristique automatique pour tout logiciel non répertorié.
  - Évaluation de sécurité de la désinstallation (Sûr, À vérifier, Dépendance partagée, Composant critique).
  - Impact système (démarrage, services d'arrière-plan, consommation RAM/CPU estimée).
  - Conseils d'optimisation de l'espace disque et suggestions d'alternatives légères / open-source.
  - Chat interactif en direct avec suggestions rapides de questions.
  - Mode 100% Hors-Ligne par défaut (ultra-rapide, respect total de la vie privée).
  - Support configurable d'APIs LLM externes (Google Gemini, OpenAI, Ollama local) dans les Paramètres.
  - Bouton d'accès direct « 🤖 Demander à l'Agent IA » depuis le volet de sélection d'un logiciel.
- [x] **Harmonisation Graphique & Bords Arrondis 5px (`CornerRadius="5"`)** :
  - Application stricte de `CornerRadius="5"` sur l'ensemble des boutons, cartes, badges, champs de saisie, popups et onglets.
  - Style sombre moderne personnalisé pour les `ComboBox` et menus déroulants (élimination du blanc par défaut de Windows).
  - Style sombre élégant pour les `TabControl` et `TabItem` (onglets modernes au lieu du rendu Windows classique).
  - Scrollbars sombres fines et discrètes intégrées à la palette sombre.
  - Résolution définitive du bogue visuel de superposition de texte (« Sélectionnez un logiciel » superposé aux détails de l'app).
- [x] **Dédoublonnage Intelligent Multi-Critères (Union-Find)** :
  - Fusion automatique des entrées dupliquées (WoW6432Node 32-bit et registre 64-bit).
  - Élimination des bruits de nom (` (x64)`, ` (x86)`, ` (64-bit)`, préfixes Microsoft redondants).
  - Consolidation par chemin d'installation identique sur le disque et code produit MSI.
  - Affichage propre et unique de logiciels comme Qt, .NET SDK, Brave, etc.
- [x] **Extraction Réelle des Icônes d'Applications** :
  - Extraction automatique des icônes réelles des exécutables (`.exe` et `.ico`) via l'API Win32 `SHGetFileInfo`.
  - Cache en mémoire haute fidélité avec fallback élégant.
- [x] **Nettoyeur de Caches de Développement Volumineux** :
  - Détection et calcul de la taille des caches : NuGet, npm, pip, Cargo, Gradle, Yarn, Visual Studio.
  - Purge sélective sécurisée avec récapitulatif d'espace libéré.

---

## 🛡️ Version 1.2 — Restauration Système & Maintenance Automatisée (Prochaine Étape)
*Objectif : Maximiser la sécurité avec la restauration Windows et maintenir les outils à jour.*

- [x] **Création de Points de Restauration Système** :
  - Intégration via PowerShell / WMI SystemRestore avant toute opération sensible.
- [x] **Mise à jour en 1-Clic via Winget** :
  - Détection des versions supérieures disponibles et mise à jour directe via `winget upgrade`.
- [x] **Détection des Programmes au Démarrage (Startup Scanner)** :
  - Scan des clés de registre `Run`, `RunOnce` et du dossier Démarrage utilisateur/machine.
- [ ] **Désinstallation séquentielle par lot (File d'attente)** :
  - Sélection multiple de logiciels et désinstallation à la chaîne avec gestion du verrou MSI 1618.
- [ ] **Génération de Rapports PDF & HTML Stylisés** :
  - Exportation d'un audit de nettoyage complet imprimable.

---

## 🌐 Version 2.0 — Surveillance Temps Réel & Écosystème Avancé (Long Terme)
*Objectif : Couverture système intégrale, traçage d'installation et version CLI.*

- [ ] **Moniteur d'installation en temps réel (Snapshot Engine)** :
  - Capture de l'état du système avant l'installation d'un logiciel inconnu.
  - Capture après l'installation pour identifier chaque fichier, dossier et clé de registre créés.
- [ ] **CLI Autonome (Command Line Interface)** :
  - `softwaremanager scan --export json`
  - `softwaremanager cleanup --dry-run`
- [ ] **Support WSL2 et Conteneurs Docker** :
  - Détection des distributions WSL2 et disques `.vhdx`.
  - Nettoyage des images et volumes orphelins Docker Desktop.
- [ ] **Base de données SQLite embarquée** :
  - Historique d'évolutions de taille dans le temps et graphiques de tendance.
