# 🗺️ Feuille de Route (Roadmap) — SoftwareManager

Ce document présente la feuille de route du projet **SoftwareManager**, depuis le socle initial jusqu'aux versions futures planifiées de la version **1.3** à la version **2.0**.

---

```mermaid
flowchart TD
    v10["Version 1.0<br/>Socle Détection & UI Moderne"] --> v11["Version 1.1<br/>Agent IA, Icônes, Caches Dev & Dédoublonnage"]
    v11 --> v12["Version 1.2<br/>Scrollbar & Recherche Moderne, Tailles Mesurées, Orphelins & Modèles 2026"]
    v12 --> v13["Version 1.3<br/>File d'Attente par Lot (Queue Manager) & Rapports Audit HTML/PDF"]
    v13 --> v14["Version 1.4 (Actuelle)<br/>Moniteur d'Installation & Snapshot Engine Différentiel"]
    v14 --> v15["Version 1.5<br/>Optimiseur Démarrage, Services & Tâches"]
    v15 --> v16["Version 1.6<br/>Magasin GUI Winget/Scoop & MàJ Globale"]
    v16 --> v17["Version 1.7<br/>Graphe Dépendances & Runtimes VC++/.NET"]
    v17 --> v18["Version 1.8<br/>Sécurité, Signatures & Réputation VirusTotal"]
    v18 --> v19["Version 1.9<br/>Compaction NTFS LZX & Détecteur Doublons"]
    v19 --> v20["Version 2.0 (Entreprise)<br/>Mode CLI Complet, Intune/AD & WSL2/Docker"]
```

---

## 📌 Version 1.0 — Socle Opérationnel Initial
*État : Terminée et validée.*

- [x] **Moteur de détection composite multi-sources** :
  - Registre Windows 32 et 64 bits (`HKLM` & `HKCU`).
  - Applications Microsoft Store et packages MSIX / AppX.
  - Détection des environnements et SDKs de développement (.NET SDK & Runtimes, Visual Studio, CMake, Ninja, MSBuild, GCC, Clang, Python, Node.js, Java, Git, Rust, Go).
  - Gestionnaires de paquets Windows (Winget, Chocolatey, Scoop).
  - Heuristique prudente pour applications portables dans les dossiers d'outils.
- [x] **Calcul précis et compartimenté de l'espace disque** :
  - Distinction formelle entre taille déclarée et taille réelle mesurée sur les fichiers.
  - Compartimentation : Répertoire d'installation, Cache local (`AppData\Local`), Données utilisateur (`AppData\Roaming`) et Données partagées (`ProgramData`).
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
- [x] **Dédoublonnage Intelligent Multi-Critères (Union-Find)** :
  - Fusion automatique des entrées dupliquées (WoW6432Node 32-bit et registre 64-bit).
  - Élimination des bruits de nom (` (x64)`, ` (x86)`, ` (64-bit)`, préfixes redondants).
  - Consolidation par chemin d'installation identique sur le disque et code produit MSI.
- [x] **Nettoyeur de Caches de Développement Volumineux** :
  - Détection et calcul de la taille des caches : NuGet, npm, pip, Cargo, Gradle, Yarn, Visual Studio.
  - Purge globale sécurisée avec récapitulatif d'espace libéré.

---

## 🛡️ Version 1.2 — Expérience Visuelle Épurée, Tailles Déduites, Orphelins & IA 2026 (Version Actuelle)
*État : Terminée, 94 tests unitaires au vert (612 ms).*

- [x] **Barre de Recherche Moderne Redessinée** :
  - Conteneur moderne arrondi avec icône loupe `🔍`, filigrane dynamique (« Rechercher un logiciel, éditeur… ») et bouton d'effacement rapide `✕`.
- [x] **Panneau Latéral Rétractable Intelligent** :
  - Masquage automatique du panneau lorsque aucun logiciel n'est sélectionné, étendant le tableau sur 100% de la largeur.
  - Apparition fluide des détails à la sélection d'une ligne avec bouton de fermeture `✕` dans l'en-tête.
- [x] **Design Global des Barres de Défilement (ScrollBars)** :
  - Scrollbars sombres ultra-fines (8px), curseur arrondi (`CornerRadius="4"`), piste transparente, suppression des boutons fléchés rétro Windows.
- [x] **Résolution et Déduction Automatique des Tailles Inconnues** :
  - Heuristique de déduction d'emplacement d'installation via l'icône (`DisplayIcon`), la chaîne de désinstallation (`UninstallString`), Scoop (`%USERPROFILE%\scoop\apps`), Chocolatey et les sous-dossiers standards de `Program Files`.
  - Mesure automatique en arrière-plan réduisant drastiquement le nombre de logiciels à « Taille inconnue ».
- [x] **Suppression Forcée des Entrées Orphelines du Registre** :
  - Détection automatique des applications dont le désinstalleur ou le lecteur est manquant (ex: jeu ou application sur disque `D:\` déconnecté).
  - Bannière d'avertissement et bouton « 🧹 Nettoyer l'entrée orpheline » avec élévation UAC automatique et suppression des raccourcis brisés.
- [x] **Résolution Universelle d'Icônes & Avatars Vectoriels Dynamiques** :
  - Extraction multi-sources (icône enregistrée, raccourcis `.lnk` du menu Démarrer, exécutable principal).
  - Générateur d'avatars vectoriels dynamiques à initiales et dégradés élégants garantissant 100% de logos affichés (zéro carré vide).
- [x] **Inspecteur de Caches de Développement Assisté par IA** :
  - Volet latéral interactif expliquant instantanément le rôle de chaque cache (NuGet, npm, pip, Cargo, Gradle, Yarn, VS).
  - Bouton « 🤖 Que se passe-t-il si je vide tout ? » pour rassurer l'utilisateur avant toute purge.
- [x] **Modèles LLM Frontier 2026 & Sélection Universelle** :
  - Modèles Claude Sonnet 5.5, Opus 5.5, GPT-5, Gemini 2.5 Pro, Ollama (Llama 3.3, DeepSeek R1).
  - Sélection universelle à la souris et copie (`Ctrl+C`) sur tous les textes, explications et commandes via `SelectableTextBox`.

---

## ⚡ Version 1.3 — File d'Attente de Désinstallation & Rapports d'Audit (Version Actuelle)
*État : Terminée et validée, 97 tests unitaires au vert (214 ms).*

- [x] **Désinstallation séquentielle par lot (Queue Manager)** :
  - Sélection multiple intuitive avec cases à cocher vectorielles sombres (`CheckBox` customisée avec `CornerRadius="4"` et coche blanche `✓`).
  - Barre flottante d'action par lot (`🎯 SÉLECTION PAR LOT`) affichant en temps réel le nombre de logiciels sélectionnés et l'espace total estimé.
  - Boutons d'action dédiés : « 🔍 Calculer les tailles », « 🗑️ Désinstaller la sélection par lot » et « ✕ Annuler ».
  - Modal d'exécution interactif en direct avec barre de progression pourcentage/étapes, affichage du logiciel en cours et journal d'exécution défilant.
  - Résolution intelligente du verrou Windows Installer MSI 1618 (`ERROR_INSTALL_ALREADY_RUNNING`) : attente automatique et nouvelle tentative sans faire échouer la file d'attente.
- [x] **Générateur de Rapports d'Audit PDF & HTML Stylisés** :
  - Génération en 1-clic d'un rapport HTML exécutif complet, autonome (sans dépendances web externes) et responsive.
  - Fiches d'indicateurs clés (KPIs) : Total logiciels, Espace disque occupé, Outils de dev, Mises à jour disponibles, Composants système, Entrées orphelines.
  - Graphique visuel en barres du Top 10 des applications les plus volumineuses.
  - Tableau d'inventaire complet avec champ de recherche instantané en JavaScript.
  - Section d'audit des désinstallations récentes avec codes de sortie et gains d'espace.
  - Bouton « 🖨️ Imprimer / PDF » avec feuille de style `@media print` optimisée pour l'impression propre sans rupture de page.
- [x] **Module d'Historique Chronologique Avancé** :
  - Journal chronologique des installations et suppressions enregistré dans le stockage persistant.

---

## 📸 Version 1.4 — Moniteur d'Installation, Snapshot Engine Différentiel & Shaders Cache (Version Actuelle)
*État : Terminée et validée, 100 tests unitaires au vert (453 ms).*

- [x] **Fusion Intelligente des Tailles de Disque (« Taille sur disque »)** :
  - Colonne unique et épurée remplaçant les colonnes redondantes (« Taille déclarée » et « Taille mesurée »).
  - Priorité absolue à la taille mesurée sur disque (en vert émeraude avec badge discret `Mesurée`).
  - Repli propre sur la taille déclarée du registre d'installation si la mesure n'a pas encore été effectuée (badge `Déclarée`).
  - Mention « Taille inconnue » lorsque aucune source n'est disponible.
- [x] **Détection et Nettoyage des Caches de Jeux et Shaders (`AppData\Local`)** :
  - Détection approfondie des caches DirectX Shader Cache (`%LOCALAPPDATA%\D3DSCache`).
  - Caches GPU NVIDIA (`DXCache`, `GLCache`, `ComputeCache`) et AMD Radeon (`DxCache`, `GLCache`).
  - Caches moteurs de jeux : Unreal Engine (`DerivedDataCache`), Unity Engine cache.
  - Caches plateformes de jeux : Steam HTML Cache (`htmlcache`) et Epic Games WebCache (`webcache`).
  - Intégration de l'Agent IA expliquant clairement le rôle des caches de shaders et rassurant l'utilisateur : vider le cache de shader n'affecte jamais les sauvegardes de jeux.
- [x] **Moteur d'Instantanés Système (Snapshot Engine)** :
  - Capture haute performance de l'état du système : dossiers d'installation (`Program Files`, `Program Files (x86)`, `AppData\Local\Programs`) et ruches de registre de désinstallation (`HKLM 64-bit`, `HKLM 32-bit (WoW6432Node)`, `HKCU`).
  - Stockage persistant au format JSON dans `%LOCALAPPDATA%\SoftwareManager\Snapshots`.
- [x] **Moteur de Calcul Différentiel (Snapshot Diff Engine)** :
  - Algorithme d'analyse comparative isolant avec précision les fichiers créés, modifiés ou supprimés ainsi que les clés de registre ajoutées lors d'une installation.
  - Calcul de l'empreinte disque exacte générée par l'installation.
- [x] **Surveillance d'Installation en Direct (Installation Monitor Service)** :
  - Cycle en 4 étapes automatisées : Empreinte initiale -> Exécution de l'installeur officiel -> Stabilisation système -> Empreinte finale et enregistrement de la trace.
  - Prise en charge des installeurs `.exe` et `.msi` avec arguments personnalisés de silence (`/S`, `/silent`, `/qn`).
- [x] **Désinstallation Chirurgicale Inverse (Rollback Sécurisé)** :
  - Suppression automatique et chirurgicale de l'ensemble des fichiers déposés et des clés de registres créées.
  - Nettoyage des dossiers orphelins résiduels vidés par l'opération.
  - Protection absolue des fichiers système critiques garantie par le `PathGuard`.
- [x] **Interface Graphique Dédiée (`InstallationMonitorView`)** :
  - 3 onglets spécialisés : *Surveillance d'Installation*, *Traces & Désinstallation Chirurgicale*, et *Instantanés & Comparateur*.
  - Inspecteur détaillé des traces avec arborescence des fichiers et des clés de registre.
  - Respect strict du design sombre moderne, boutons d'action et bordures à rayon de 5px (`CornerRadius="5"`).

---

## 🚀 Version 1.5 — Optimiseur de Démarrage, Services & Tâches Planifiées
*Objectif : Accélérer le démarrage de Windows et alléger les processus d'arrière-plan.*

- [ ] **Gestionnaire Avancé des Programmes au Démarrage** :
  - Scan exhaustif des entrées `Run`, `RunOnce`, dossiers de démarrage Startup, services tiers et tâches planifiées Windows.
- [ ] **Score d'Impact au Démarrage avec Analyse IA** :
  - Évaluation par l'IA de l'impact de chaque application sur le temps de démarrage (Élevé, Moyen, Faible, Inutile).
  - Recommandation contextualisée (« Peut être désactivé sans risque pour l'application »).
- [ ] **Désactivation Réversible en 1-Clic** :
  - Possibilité de désactiver temporairement un service ou un démarrage automatique sans supprimer sa configuration.

---

## 📦 Version 1.6 — Magasin GUI Unifié Winget, Scoop & Chocolatey
*Objectif : Gérer, installer et mettre à jour l'ensemble des logiciels du PC depuis une interface unique.*

- [ ] **Magasin Universel d'Applications GUI** :
  - Interface visuelle pour rechercher, explorer et installer des milliers de logiciels sans ouvrir PowerShell ou le terminal.
  - Fiches descriptives détaillées, captures, versions et licences.
- [ ] **Mise à Jour Globale en 1-Clic (« Tout Mettre à Jour »)** :
  - Vérification centralisée des mises à jour pour toutes les applications installées (Win32, Store, Winget, Scoop, Choco).
  - Mise à niveau en arrière-plan sans interruption.
- [ ] **Gestion des Sources et Dépôts** :
  - Ajout et configuration des dépôts personnalisés Scoop buckets ou Chocolatey sources avec vérification des empreintes SHA-256.

---

## 🔗 Version 1.7 — Graphe de Dépendances & Nettoyeur de Runtimes Orphelins
*Objectif : Clarifier les dépendances partagées et éliminer les composants obsolètes encombrants.*

- [ ] **Cartographie Visuelle des Dépendances** :
  - Graphe interactif reliant chaque logiciel à ses runtimes requis (.NET Framework, .NET Core/Desktop, Visual C++ Redistributable, DirectX, Java).
- [ ] **Détecteur de Runtimes Obsolètes et Inutilisés** :
  - Identification précise des redistribuables Visual C++ (de 2005 à 2022) qui ne sont plus requis par aucune application présente sur la machine.
- [ ] **Nettoyage Sécurisé avec Point de Restauration Obligatoire** :
  - Désinstallation sécurisée des frameworks et SDKs abandonnés avec sauvegarde préalable du registre et des variables système `PATH`.

---

## 🛡️ Version 1.8 — Sécurité, Signatures Numériques & Réputation VirusTotal
*Objectif : Vérifier l'authenticité et la sécurité de tous les logiciels installés.*

- [ ] **Vérificateur de Signatures Numériques Authenticode** :
  - Contrôle automatique de la validité des certificats de sécurité signant chaque fichier exécutable (`.exe`, `.dll`, `.sys`).
  - Signalement immédiat des logiciels non signés ou dont le certificat est révoqué / expiré.
- [ ] **Intégration de l'API VirusTotal & Calcul SHA-256** :
  - Hachage cryptographique SHA-256 de chaque application et consultation du score de réputation VirusTotal.
- [ ] **Détecteur de Logiciels Potentiellement Indésirables (PUP / Bloatware)** :
  - Détection heuristique et par liste communautaire des barres d'outils, adwares et programmes promotionnels préinstallés par les constructeurs PC.

---

## 💾 Version 1.9 — Compaction NTFS LZX & Détecteur de Doublons
*Objectif : Récupérer des dizaines de gigaoctets sans supprimer la moindre application.*

- [ ] **Compression Transparente NTFS LZX (CompactOS Engine)** :
  - Algorithme de compression transparent de Windows appliqué aux répertoires de jeux et logiciels volumineux peu modifiés.
  - Gain typique de 20% à 50% d'espace disque avec impact nul sur les temps d'accès.
- [ ] **Détecteur de Fichiers et Bibliothèques en Doublon** :
  - Scan des exécutables, bibliothèques DLL et ressources multimédias dupliqués entre plusieurs logiciels dans `Program Files`.
  - Comparaison par taille et hachage SHA-256 pour éviter toute fausse identification.
- [ ] **Treemap Interactif de l'Occupation Disque** :
  - Carte visuelle en rectangles proportionnels permettant d'identifier d'un coup d'œil les répertoires et applications les plus gourmands.

---

## 🌐 Version 2.0 — Écosystème Entreprise, CLI Autonome & Déploiement Cloud
*Objectif : Solution de référence pour les administrateurs système et utilisateurs avancés.*

- [ ] **CLI Autonome Complet (`softwaremanager.exe --cli`)** :
  - Support complet des scripts PowerShell, Bash et intégration dans les chaînes CI/CD :
    - `softwaremanager scan --export json --output inventaire.json`
    - `softwaremanager cleanup --dry-run --min-confidence High`
    - `softwaremanager uninstall --id "Git" --silent`
- [ ] **Intégration Active Directory & Microsoft Intune** :
  - Exportation de rapports d'inventaire conformes aux exigences de conformité IT (ISO 27001, NIS 2).
- [ ] **Prise en charge de WSL2 et Docker Desktop** :
  - Détection des distributions Linux WSL2, gestion des disques virtuels `.vhdx` volumineux et libération de leur espace (*shrink*).
  - Détection et nettoyage des conteneurs, images orphelines et volumes Docker Desktop.
