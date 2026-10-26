# 🗺️ Feuille de Route (Roadmap) — SoftwareManager

Ce document présente la feuille de route du projet **SoftwareManager**, depuis la version initiale jusqu'aux évolutions en cours et futures.

---

```mermaid
flowchart LR
    v10["Version 1.0<br/>Socle Complet & UI Moderne"] --> v11["Version 1.1<br/>Agent IA, Icônes, Caches Dev & Dédoublonnage"]
    v11 --> v12["Version 1.2 (Actuelle)<br/>Entrées Orphelines, Caches IA, Opus 5.5 & Rendu"]
    v12 --> v13["Version 1.3 (Prochaine étape)<br/>Désinstallation séquentielle par lot & Rapports PDF"]
    v13 --> v20["Version 2.0 (Long terme)<br/>Mode CLI, Snapshot & Entreprise"]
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

## 🤖 Version 1.1 — Agent IA, Icônes, Caches Dev & Design 5px
*État : Terminée et validée.*

- [x] **Agent IA & Conseiller Logiciel (« À quoi sert cette application ? »)** :
  - Base de connaissances intégrée couvrant plus de 150 logiciels majeurs, outils de dev, navigateurs, runtimes, pilotes et composants.
  - Moteur d'analyse heuristique automatique pour tout logiciel non répertorié.
  - Évaluation de sécurité de la désinstallation (Sûr, À vérifier, Dépendance partagée, Composant critique).
  - Impact système (démarrage, services d'arrière-plan, consommation RAM/CPU estimée).
  - Conseils d'optimisation de l'espace disque et suggestions d'alternatives légères / open-source.
  - Chat interactif en direct avec suggestions rapides de questions.
  - Mode 100% Hors-Ligne par défaut (ultra-rapide, respect total de la vie privée).
  - Support configurable d'APIs LLM externes (Google Gemini, Claude, OpenAI, Ollama local) dans les Paramètres.
  - Bouton d'accès direct « 🤖 Demander à l'Agent IA » depuis le volet de sélection d'un logiciel.
- [x] **Harmonisation Graphique & Bords Arrondis 5px (`CornerRadius="5"`)** :
  - Application stricte de `CornerRadius="5"` sur l'ensemble des boutons, cartes, badges, champs de saisie, popups et onglets.
  - Style sombre moderne personnalisé pour les `ComboBox` et menus déroulants.
  - Style sombre moderne pour les `TabControl` et `TabItem` sous forme de pilules flottantes.
  - Scrollbars sombres discrètes intégrées à la palette sombre.
- [x] **Dédoublonnage Intelligent Multi-Critères (Union-Find)** :
  - Fusion automatique des entrées dupliquées (WoW6432Node 32-bit et registre 64-bit).
  - Élimination des bruits de nom (` (x64)`, ` (x86)`, ` (64-bit)`, préfixes redondants).
  - Consolidation par chemin d'installation identique sur le disque et code produit MSI.
- [x] **Nettoyeur de Caches de Développement Volumineux** :
  - Détection et calcul de la taille des caches : NuGet, npm, pip, Cargo, Gradle, Yarn, Visual Studio.
  - Purge globale sécurisée avec récapitulatif d'espace libéré.

---

## 🛡️ Version 1.2 — Entrées Orphelines, Caches IA, Modèles Frontier & Rendu (Version Actuelle)
*État : Terminée, 94 tests unitaires au vert (223 ms).*

- [x] **Suppression Forcée des Entrées Orphelines du Registre** :
  - Détection intelligente des applications dont le désinstalleur ou le lecteur est absent (ex: jeux ou apps installés sur un lecteur externe `D:\` non connecté, ou désinstalleur supprimé manuellement).
  - Filtre dédié « Entrées orphelines (Désinstalleur absent) ».
  - Bannière d'avertissement et bouton « 🧹 Nettoyer l'entrée orpheline (Forcer la suppression) ».
  - Suppression propre de la sous-clé de registre Windows (`HKLM`/`HKCU`, 32 & 64 bits) avec élévation UAC automatique et suppression des raccourcis brisés du menu Démarrer.
- [x] **Générateur d'Avatars Vectoriels & Résolution Universelle d'Icônes** :
  - Résolution multi-sources : `DisplayIcon`, raccourcis `.lnk` du menu Démarrer (y compris pour DaVinci Resolve) et répertoires `Program Files`.
  - Moteur d'avatars vectoriels dynamiques générant des badges élégants aux initiales avec dégradés colorés adaptés au nom de l'application.
  - **Garantie Zéro Carré Vide** : 100% des applications affichent une icône ou un avatar stylisé.
- [x] **Conseiller IA Dédié aux Caches de Développement** :
  - Panneau inspecteur interactif avec explication instantanée des conséquences et risques avant suppression.
  - Conseils précis sur la préservation des codes sources et des projets locaux.
  - Bouton d'analyse IA dédiée « 🤖 Que se passe-t-il si je vide tout ? » et purge sélective par cache.
- [x] **Intégration des Modèles Frontier LLM 2026** :
  - **Anthropic Claude** : `claude-sonnet-5-5` (défaut), `claude-opus-5-5` (intelligence maximale), `claude-haiku-5-5`, `claude-fable-5-1`, `claude-3-7-sonnet-latest`.
  - **OpenAI** : `gpt-4o` (standard), `gpt-5`, `gpt-4.5-preview`, `o3-mini`, `o1`.
  - **Google Gemini** : `gemini-2.5-flash`, `gemini-2.5-pro`, `gemini-2.0-flash`.
  - **Ollama (Local)** : `llama3.3`, `deepseek-r1`, `qwen2.5`, `phi4`.
  - Menu déroulant éditable permettant de choisir ou taper n'importe quel identifiant de modèle.
- [x] **Sélection Universelle de Texte & Élimination des Tronquages Visuels** :
  - Style `SelectableTextBox` permettant de sélectionner et copier à la souris et au clavier (`Ctrl+C`) l'ensemble des chemins, commandes, explications, messages de chat et résidus.
  - Hauteur de ligne dynamique (`MinRowHeight="38"`) et marges confortables dans le Nettoyage intelligent éliminant toute coupure verticale de texte.
- [x] **Restauration Système & Mises à Jour 1-Click** :
  - Création de points de restauration système Windows via WMI / PowerShell.
  - Mise à jour en un clic via Winget pour les applications compatibles.

---

## 🚀 Version 1.3 — File d'Attente & Rapports d'Audit (Prochaine Étape)
*Objectif : Automatiser la désinstallation en série et générer des bilans complets.*

- [ ] **Désinstallation séquentielle par lot (Queue Manager)** :
  - Sélection multiple dans la liste principale avec cases à cocher.
  - File d'attente automatisée séquentielle gérant le mutex MSI 1618 (`ERROR_INSTALL_ALREADY_RUNNING`).
- [ ] **Génération de Rapports d'Audit PDF & HTML Stylisés** :
  - Rapport imprimable des logiciels installés, de l'espace occupé et des opérations de nettoyage effectuées.
- [ ] **Surveillance des Clés de Démarrage en Temps Réel** :
  - Notification automatique lors de l'ajout d'une application au démarrage de Windows.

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
