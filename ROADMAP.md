# 🗺️ Feuille de Route (Roadmap) — SoftwareManager

Ce document présente la feuille de route du projet **SoftwareManager**, depuis le socle initial jusqu'aux versions futures planifiées de la version **1.3** à la version **2.0**.

---

```mermaid
flowchart TD
    v10["Version 1.0<br/>Socle Détection & UI Moderne"] --> v11["Version 1.1<br/>Agent IA, Icônes, Caches Dev & Dédoublonnage"]
    v11 --> v12["Version 1.2<br/>Scrollbar & Recherche Moderne, Tailles Mesurées, Orphelins & Modèles 2026"]
    v12 --> v13["Version 1.3<br/>File d'Attente par Lot (Queue Manager) & Rapports Audit HTML/PDF"]
    v13 --> v14["Version 1.4<br/>Moniteur d'Installation & Snapshot Engine Différentiel"]
    v14 --> v15["Version 1.5<br/>Analyse Disque, Profils Personas & Nettoyage Intelligent"]
    v15 --> v16["Version 1.6<br/>Magasin GUI WinGet, Scoop, Choco & MàJ Globale"]
    v16 --> v17["Version 1.7<br/>Graphe Dépendances, Runtimes & Récupération"]
    v17 --> v18["Version 1.8 (Actuelle)<br/>Sécurité, Signatures & Réputation VirusTotal"]
    v18 --> v19["Version 1.9<br/>Compaction NTFS LZX & Détecteur Doublons"]
    v19 --> v20["Version 2.0 (Entreprise)<br/>Mode CLI Complet, Intune/AD & WSL2/Docker"]
```

---

## 📌 Version 1.0 — Socle Opérationnel Initial

_État : Terminée et validée._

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
  - Mode simulation (_Dry Run_) pour tester les actions sans rien altérer.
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

_État : Terminée et validée._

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

_État : Terminée, 94 tests unitaires au vert (612 ms)._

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

_État : Terminée et validée, 97 tests unitaires au vert (214 ms)._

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

_État : Terminée et validée, 100 tests unitaires au vert (453 ms)._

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
- [x] **Système de Comparaison & Nettoyage Guidé (Désinstalleur Officiel + Niveaux de Confiance)** :
  - **Priorité au désinstalleur officiel** : Détection et exécution prioritaire de la procédure officielle de désinstallation (`UninstallString` de l'éditeur ou Windows Installer `msiexec /x`) avec arrêt ordonné des services et respect des dépendances.
  - **Analyse différentielle des résidus réels (Post-Désinstallation)** : Comparaison entre l'état actuel et la trace d'installation pour n'identifier que les éléments qui subsistent réellement sur la machine après passage du désinstalleur officiel.
  - **Classification du niveau de confiance & analyse des risques** :
    - 🟢 **Haute confiance / Sûr** : Fichiers isolés dans le répertoire exclusif de l'application, clés de registre propres (`HKLM\...\Uninstall\<App>`). Sélectionnés par défaut.
    - 🟡 **Confiance moyenne / À vérifier** : Fichiers temporaires (`%TEMP%`), caches et raccourcis utilisateur.
    - 🔴 **Risque élevé / Partagé** : Composants partagés (`Common Files`, `Windows`, `System32`, `Microsoft Shared`, `GAC`, pilotes `.sys`/`.inf`, extensions shell). **Désélectionnés par défaut avec avertissement pour protéger l'intégrité du système**.
  - **Nettoyage sélectif et sécurisé** : L'utilisateur coche et valide expressément les résidus à éliminer, avec contrôle d'intégrité par `PathGuard`.
- [x] **Interface Graphique Dédiée (`InstallationMonitorView`)** :
  - 3 onglets spécialisés : _Surveillance d'Installation_, _Traces & Désinstallation Guidée_, et _Instantanés & Comparateur_.
  - Centre de désinstallation guidée interactif avec badges colorés par niveau de confiance et filtres de sélection rapide.
  - Respect strict du design sombre moderne, boutons d'action et bordures à rayon de 5px (`CornerRadius="5"`).

---

## 📊 Version 1.5 — Analyse Disque Approfondie, Profils Personas & Nettoyage Intelligent

_État : Terminée et validée, 119 tests unitaires au vert (642 ms)._

**Objectif : faire de SoftwareManager un outil de décision fiable pour libérer de l’espace.**

### Tableau de bord de l’espace disque

- [x] **Répartition catégorisée par partition** : Affichage dynamique de l'espace par disque (Applications, Caches, Données utilisateur, Fichiers temporaires, Système Windows et Espace libre) avec barres segmentées colorées.
- [x] **Indicateurs visuels d'intégrité de partition** : Pourcentage d'espace libre, jauge colorée (vert/jaune/rouge) et métriques précises (Go libres, Go totaux).
- [x] **Explorateur des Gros Dossiers & Fichiers** : Scanner multi-niveaux détectant les répertoires volumineux (>300 Mo, `node_modules`, caches `.nuget`/`.gradle`, jeux) et gros fichiers (>100 Mo, ISO, VHD, installeurs) avec accès direct dans l'Explorateur Windows.
- [x] **Métriques d'analyse complètes** : Affichage de l'horodatage de scan, durée d'exécution, dossiers analysés et fichiers traités.
- [x] **Protection des doubles comptes** : Soustraction des caches et fichiers temporaires déjà comptabilisés dans AppData pour une exactitude mathématique totale.

### Nettoyage intelligent

- [x] **Classification à 4 niveaux de sécurité** : « Probablement inutile », « À vérifier », « Potentiellement nécessaire » et « Composant protégé ».
- [x] **Transparence algorithmique** : Justification claire et détaillée de chaque recommandation (règles métier, indices de fréquence, présence de versions plus récentes, dépendances).
- [x] **Estimation précise de l'espace récupérable** : Distinction de l'espace connu mesuré sur disque et du décompte des tailles inconnues.
- [x] **Mode simulation (Dry Run)** : Aperçu des opérations sans altération du système.
- [x] **Confirmation explicite sécurisée** : Dialogue de confirmation détaillant l'ensemble des logiciels et volumes ciblés avant toute opération réelle.
- [x] **Liste d'exclusions personnalisée (Whitelist)** : Exclusion durable de logiciels des recommandations de nettoyage avec persistance JSON locale (`exclusions.json`).

### Profils de besoins (Personas)

- [x] **5 profils d'usage configurables** :
  - 💼 **Utilisateur Standard** : Conseils équilibrés pour la bureautique et le multimédia.
  - 🎮 **Joueur PC** : Protection systématique des plateformes de jeux (Steam, Epic, Ubisoft, Riot, Battle.net) et lanceurs associés.
  - 💻 **Développeur .NET** : Préservation des SDKs et runtimes .NET récents, Visual Studio et outils de build.
  - ⚡ **Développeur C/C++** : Préservation des compilateurs MSVC, Clang, GCC, CMake et SDKs Windows.
  - 🌐 **Développeur Web** : Protection des environnements Node.js, Python, Git et serveurs locaux.
- [x] **Garantie d'intégrité** : Le profil sélectionné adapte exclusivement la pondération des conseils et n'effectue jamais aucune suppression automatique.
- [x] **Gestion des exceptions** : L'utilisateur définit et ajuste librement les outils qu'il souhaite sanctuariser via la Whitelist.

---

## 📦 Version 1.6 — Gestionnaires de Paquets et Mises à Jour (WinGet, Scoop, Chocolatey & MàJ Globale)

_État : Terminée et validée, 126 tests unitaires au vert._

**Objectif : centraliser la gestion des logiciels en utilisant les outils officiels.**

### Intégration des gestionnaires

- [x] **Détection multi-gestionnaires** : Détection automatique de la présence, du chemin d'accès et de la version de WinGet (`winget.exe`), Scoop (`scoop.cmd`/`scoop.ps1`) et Chocolatey (`choco.exe`).
- [x] **Inventaire des paquets gérés** : Affichage transparent des paquets officiels, de leur source (`winget`, `msstore`, `main`, `extras`, `chocolatey`) et de leur identifiant exact.
- [x] **Catalogue & Recherche unifiée** : Moteur de recherche direct dans les catalogues WinGet, Scoop et Chocolatey avec filtres par gestionnaire.
- [x] **Fiches détaillées officielles** : Extraction complète des métadonnées (Éditeur, Version, Licence, URL du projet, Type d'installeur, SHA-256).
- [x] **Opérations officielles transparentes** : Installation, mise à jour et désinstallation pilotées via les commandes officielles des gestionnaires.
- [x] **Prévisualisation obligatoire du plan d'action** : Modal détaillant la ligne de commande exacte (`winget install --id ... --exact`), les étapes planifiées et les consignes de sécurité avant toute exécution.
- [x] **Détection préventive des risques de conflit** : Analyse croisée avec les installations classiques non gérées pour avertir l'utilisateur d'un risque de doublon de chemin.
- [x] **Gestion de l'exécution et des erreurs** : Prise en charge des refus d'élévation UAC (code Win32 1223), détection des redémarrages recommandés (code 3010) et journalisation défilante en temps réel.

### Mises à jour globales

- [x] **Vérification à la demande** : Interrogation en direct des catalogues pour répertorier l'ensemble des mises à niveau officielles disponibles.
- [x] **Visualisation des transitions de version** : Badges clairs mettant en évidence la version installée et la version disponible (ex: `3.1.2 ➔ 4.0.1`).
- [x] **Mises à jour unitaires et groupées par lot** : Bouton individuel en 1-clic et mise à jour séquentielle par sélection (`CheckBox`).
- [x] **Transparence et non-ingérence** : Avertissement clair rappelant que les applications classiques non gérées ne sont jamais modifiées de manière arbitraire.
- [x] **Zéro mise à jour silencieuse non sollicitée** : Chaque opération exige une confirmation explicite de l'utilisateur.

### Sécurité des sources

- [x] **Inventaire des sources et dépôts configurés** : Liste des sources actives avec nom, URL/argument et indicateur de confiance officiel (`microsoft.com`, `ScoopInstaller`, `chocolatey.org`).
- [x] **Vérification des empreintes SHA-256** : Contrôle de l'empreinte cryptographique des packages fournis dans les manifestes publics.
- [x] **Mise en garde contre les dépôts non certifiés** : Consignes de sécurité intégrées pour proscrire l'ajout de dépôts tiers inconnus.

---

## 🕸️ Version 1.7 — Dépendances, Runtimes Partagés et Centre de Récupération

_État : Terminée et validée, 139 tests unitaires au vert._

**Objectif : aider à comprendre les composants partagés avant de proposer leur suppression et garantir la réversibilité.**

### Graphe de dépendances

- [x] **Relier les logiciels aux dépendances explicitement déclarées ou détectées** : Cartographie relationnelle bidirectionnelle (consommateurs ➔ prérequis).
- [x] **Distinguer dépendances confirmées, probables et inconnues** : Échelle de confiance explicite (`Confirmée`, `Probable`, `Possible`) avec badges colorés.
- [x] **Afficher la méthode ayant permis de déduire chaque relation** : Mention explicite pour chaque dépendance (Manifeste officiel WinGet/MSI, Composant Visual Studio, Importation binaire PE msvcp/vcruntime, Heuristique environnement ou Registre Windows).
- [x] **Règle de précaution** : Ne jamais conclure qu’un composant n’est pas utilisé simplement parce qu’aucune relation n’a été détectée.

### SDK et runtimes de développement

- [x] **Distinction formelle des technologies .NET** : Séparation claire entre .NET Framework (Windows), .NET SDK (Compilateur CLI) et .NET Runtime (Moteur d'exécution).
- [x] **Identification des outils de build et environnements** : CMake, Ninja, MSBuild, Visual Studio Build Tools, Python, Node.js, Java JDK/JRE, Rust, Go.
- [x] **Détection des versions multiples côte à côte (Side-by-Side)** : Affichage comparatif avec chemins réels sur disque (%ProgramFiles%\dotnet, %ProgramFiles%\Java, AppData...).
- [x] **Recommandation intelligente par version** : Conseils ciblés selon les versions actives, les dépendances et les projets détectés.
- [x] **Distinction du mode de gestion** : Badge distinctif entre outils autonomes (`Autonome`) et composants gérés par une suite (`Géré par Visual Studio`) avec recommandation d'utiliser l'outil d'origine pour éviter toute corruption.

### Composants partagés & Runtimes critiques

- [x] **Identification intégrale des redistribuables Visual C++** : 2005, 2008, 2010, 2012, 2013, 2015-2022 (x86 & x64), DirectX, OpenAL et Vulkan.
- [x] **Sanctuarisation des composants partagés** : Règle d'or absolue interdisant de désinstaller un runtime partagé en se fondant sur son ancienneté.
- [x] **Bannière de sécurité et avertissement solennel** : Explication de l'impact direct (erreurs de DLLs manquantes pour jeux et applications portables).

### Récupération & Sauvegardes

- [x] **Centre de Récupération & Sauvegardes dédié** : Volet interactif dans l'onglet Historique répertoriant chaque action sensible effectuée.
- [x] **Sauvegarde automatique du Registre (.reg)** : Exportation automatique en fichier standard `.reg` avant toute suppression de clé orpheline, avec restauration en 1-clic via `reg.exe import`.
- [x] **Instructions de rétablissement adaptées** : Instructions pas-à-pas personnalisées par type d'opération (commande de réinstallation WinGet / Scoop, lien officiel, restauration de clé).
- [x] **Signalement de réversibilité** : Distinction franche entre actions réversibles et suppressions définitives irréversibles (ex. caches).
- [x] **Transparence honnête** : Mention explicite rappelant qu'une sauvegarde partielle ou un point de restauration ne garantit pas la réinstallation magique des logiciels tiers complexes.

---

## Version 1.8 — Sécurité des fichiers et réputation

**Objectif : aider l’utilisateur à évaluer la provenance des logiciels sans présenter une analyse comme une garantie absolue.**

### Signatures numériques

- [x] **Vérification des signatures Authenticode** : Contrôle cryptographique natif WinVerifyTrust et décodage de chaîne X509Certificate2 sur les binaires exécutables (.exe, .dll).
- [x] **Métadonnées de certification complètes** : Affichage de l'éditeur certifié (CN), autorité émettrice (CA), dates de validité, algorithme de signature et empreinte SHA-1 du certificat.
- [x] **Distinction formelle des 4 statuts** : `Signé & Valide`, `Non signé`, `Signature altérée / Invalide`, `Certificat expiré ou non reconnu`.
- [x] **Règle déontologique appliquée** : Ne jamais déclarer un binaire malveillant uniquement parce qu'il n'est pas signé (explications pédagogiques sur les outils open-source et portables).

### Empreintes et réputation

- [x] **Calcul d'empreinte SHA-256 haute performance** : Calcul asynchrone non-bloquant avec accès partagé (`FileShare.ReadWrite | FileShare.Delete`) pour les exécutables actifs.
- [x] **Intégration facultative à VirusTotal (API v3)** : Interrogation de la réputation publique avec ratio de détection (ex: 0/72), score communautaire, menaces identifiées et lien direct vers le rapport.
- [x] **Consentement explicite et protection de la vie privée** : Fenêtre modale et paramètre dédié expliquant le transfert de l'empreinte ; aucun appel réseau sans validation préalable de l'utilisateur.
- [x] **Zéro téléversement de fichier** : Seule l'empreinte SHA-256 est transmise par l'URL d'API ; aucun octet de binaire n'est envoyé sur Internet.
- [x] **Avertissement de transparence** : Les scores de réputation sont systématiquement présentés comme des indicateurs d'orientation, jamais comme une preuve absolue d'innocuité ou de malveillance.

### Logiciels potentiellement indésirables

- [x] **Catalogue identifié et daté** : Base de détection PUA v2026.10 documentée avec sources publiques (Microsoft Defender PUA Catalog, Malwarebytes Research, CERT-FR).
- [x] **Règles explicites et motivées** : Identification des adwares (`PUA.ADWARE.01`), barres d'outils obsolètes (`PUA.TOOLBAR.01`), détourneurs de recherche (`PUA.HIJACK.01`), installateurs bundleware (`PUA.BUNDLE.01`) et faux optimiseurs alarmistes (`PUA.DECEPTIVE.01`) avec explications circonstanciées.
- [x] **Gestion des faux positifs** : Bouton 1-clic pour approuver un logiciel détecté ou réactiver une alerte.
- [x] **Interdiction absolue de suppression automatique** : Aucun logiciel n'est supprimé sur la foi d'un score de réputation ; l'utilisateur conserve la maîtrise totale de son poste.

---

## Version 1.9 — Analyse avancée et optimisation du disque

**Objectif : proposer des outils avancés sans risque de suppression aveugle.**

### Détection de doublons

- [x] **Regroupement 2-phases haute performance** : Détection par taille exacte en octets d'abord, puis empreinte SHA-256 en flux pour les seuls candidats éligibles.
- [x] **Distinction cryptographique des homonymes** : Distinction formelle entre doublons identiques (même SHA-256) et faux-positifs homonymes (même nom mais contenu distinct).
- [x] **Traçabilité logicielle & Métadonnées complètes** : Affichage des chemins, tailles, dates de modification et rattachement automatique aux logiciels installés connus.
- [x] **Protection absolue du système et des DLL** : Exclusion stricte par PathGuard ; bibliothèques partagées (`.dll`, `.sys`, `.drv`, etc.) et exécutables protégés contre toute suppression automatique.
- [x] **Sélection intelligente & Révélation** : Outils « Garder le plus récent », « Garder le plus ancien », copie 1-clic et ouverture dans l'Explorateur Windows.

### Compression facultative

- [x] **Compatibilité native NTFS & CompactOS (WOF)** : Prise en charge des algorithmes `XPRESS8K`, `XPRESS4K`, `LZX` et `NTFS Standard` (LZNT1).
- [x] **Mesure physique sur clusters (`GetCompressedFileSizeW`)** : Mesure exacte de l'espace alloué réel sur disque avant et après compression sans estimation opaque.
- [x] **Transparence des compromis & Charge CPU** : Fiches techniques détaillant la vitesse de décompression, le ratio moyen, l'usage recommandé et l'impact processeur.
- [x] **Exclusion automatique des dossiers protégés** : Empêche la compression des répertoires Windows vitaux ou des binaires système sensibles.
- [x] **Décompression intégrale et réversible** : Restauration immédiate de l'état non compressé standard via commande WOF réversible.
- [x] **Absence de fausses promesses** : Pas de pourcentages fixes garantis ; affichage des résultats réels mesurés sur le disque.

### Validation

- [x] **Comparateur physique avant/après** : Mesure et affichage transparent du gain d'octets et du ratio de réduction effectif.
- [x] **Intégrité et accessibilité totale** : Fichiers compressés demeurant 100% lisibles et exécutables en mémoire sans intervention manuelle.
- [x] **Interruption fluide des scans** : Bouton d'annulation asynchrone sécurisé (`CancellationToken`) sans laisser l'interface ou le modèle dans un état incohérent.

---

## Version 1.10 — Gestionnaire de démarrage, Services tiers & Tâches planifiées

**Objectif : mesurer et maîtriser l'empreinte des logiciels au démarrage et en arrière-plan sans perturber Windows.**

### Points de démarrage (Auto-Start)

- [x] Cartographier exhaustivement les entrées de démarrage applicatives : Registre `HKCU\...\Run`, `HKLM\...\Run`, `RunOnce`, dossiers Startup utilisateur et système (`Shell:Startup`, `Shell:Common Startup`).
- [x] Associer automatiquement chaque entrée de démarrage au logiciel installé correspondant (`InstalledSoftware.Id`).
- [x] Évaluer l'impact estimé sur le temps de démarrage (Faible, Moyen, Élevé) d'après les métriques de lancement Windows.
- [x] Proposer l'activation/désactivation réversible d'un élément de démarrage avec sauvegarde dans le registre de SoftwareManager.

### Services Windows applicatifs

- [x] Énumérer les services Windows tiers créés par les logiciels installés (updaters d'arrière-plan, services de launchers, serveurs locaux).
- [x] Afficher l'état en temps réel (En cours d'exécution / Arrêté), le type de démarrage (Automatique, Manuel, Désactivé) et le compte d'exécution.
- [x] Permettre de basculer un service tiers en mode "Manuel" ou "Désactivé" pour libérer des ressources sans désinstaller l'application.
- [x] Sanctuariser strictement les services Windows natifs, pilotes matériels et composants de sécurité (Windows Defender).

### Tâches planifiées applicatives

- [x] Identifier les tâches planifiées créées dans le Planificateur de tâches Windows par des éditeurs tiers (télémétrie périodique, vérificateurs d'actualisations).
- [x] Présenter l'action exécutée, la fréquence et le statut actif/inactif.
- [x] Permettre la suspension sécurisée d'une tâche avec historique de réactivation.

---

## Version 1.11 — Santé des applications, Processus actifs & Diagnostic des verrous

**Objectif : diagnostiquer l'activité en temps réel des applications et prévenir les échecs de désinstallation.**

### Diagnostic des verrous & Restart Manager

- [x] Intégrer l'API Windows Restart Manager (`rstrtmgr.dll`) pour détecter les processus verrouillant des fichiers ou dossiers applicatifs.
- [x] Afficher clairement quel processus ou service empêche la mise à jour ou la désinstallation d'un logiciel.
- [x] Proposer une demande d'arrêt propre et gracieuse (signal de fermeture standard) avant tout recours à l'arrêt forcé.
- [x] Avertir solennellement des risques de perte de documents non enregistrés avant toute fermeture de processus.

### Empreinte mémoire & Processus actifs

- [x] Associer en temps réel les processus en cours d'exécution aux logiciels de l'inventaire.
- [x] Mesurer et agréger la consommation mémoire vive (Working Set, mémoire privée) et processeur par logiciel.
- [x] Détecter les processus d'arrière-plan "fantômes" continuant de s'exécuter après la fermeture de la fenêtre principale (ex: crash handlers orphelins, updaters résiduels).

### Journal de stabilité & Plantages

- [x] Consulter les événements d'erreur récents (Event ID 1000/1001) du Journal des applications Windows associés aux exécutables du logiciel.
- [x] Fournir un indice de stabilité indicatif permettant à l'utilisateur de comprendre pourquoi un logiciel plante fréquemment.
- [x] Ne jamais recommander la suppression sur un simple historique d'erreur sans diagnostic complémentaire.

---

## Version 1.12 — Portabilité, Sauvegarde complète & Profils de synchronisation

**Objectif : permettre l'exportation, la sauvegarde et la réplication reproductible de sa logithèque.**

### Manifestes d'installation déclaratifs (WinGet Bundle & Scoopfile)

- [ ] Générer en 1 clic un manifeste d'export standardisé (fichier JSON de bundle WinGet officiel ou script Scoopfile).
- [ ] Produire un script de déploiement automatisé PowerShell documenté pour réinstaller l'intégralité de sa logithèque après formatage ou sur un nouveau PC.
- [ ] Permettre la sélection fine des applications à inclure dans le bundle d'export.

### Sauvegarde et restauration des données et configurations

- [ ] Proposer la sauvegarde ciblée des configurations applicatives (`%AppData%\Roaming` et `%LocalAppData%`) sous forme d'archive compressée standard `.zip`.
- [ ] Permettre la restauration pas-à-pas des paramètres utilisateur après réinstallation d'un logiciel.
- [ ] Appliquer les garde-fous PathGuard pour interdire toute restauration dans des dossiers système protégés.

### Mode autonome & Comparateur multi-machines

- [ ] Assurer le fonctionnement de SoftwareManager en mode "Portable" sans installation préalable, directement depuis une clé USB ou un disque externe.
- [ ] Intégrer un comparateur d'inventaires permettant de confronter deux exports JSON (ex: PC Portable vs PC Fixe) et de visualiser les logiciels manquants d'un côté.

---

## Version 2.0 — CLI, automatisation et environnements avancés

**Objectif : offrir des fonctions avancées aux utilisateurs techniques et aux administrateurs.**

### Interface en ligne de commande

- [ ] Ajouter une CLI distincte ou un mode CLI documenté.
- [ ] Proposer l’inventaire JSON/CSV et les rapports automatisés.
- [ ] Ajouter un mode simulation par défaut pour les opérations de nettoyage automatisées.
- [ ] Exiger des options explicites et une confirmation adaptée avant les désinstallations.
- [ ] Fournir des codes de sortie stables et une documentation des commandes.
- [ ] Ne pas exécuter silencieusement des commandes de suppression provenant d’entrées non fiables.

Exemples de commandes à spécifier et tester :

```powershell
softwaremanager scan --export json --output inventaire.json
softwaremanager cleanup --dry-run --min-confidence high
softwaremanager uninstall --id "identifiant-exact"
```

### WSL2 et Docker

- [ ] Détecter les distributions WSL2, leurs emplacements et leurs disques virtuels lorsque les interfaces disponibles le permettent.
- [ ] Afficher la taille des images et conteneurs Docker détectés.
- [ ] Distinguer les données inutilisées des volumes susceptibles de contenir des données importantes.
- [ ] Proposer les commandes officielles de nettoyage avec aperçu des conséquences.
- [ ] Ne jamais supprimer automatiquement un volume, une distribution ou un disque virtuel.
- [ ] Documenter les procédures de sauvegarde et de récupération avant toute opération.

### Administration d’entreprise

- [ ] Produire des rapports d’inventaire et de conformité configurables.
- [ ] Étudier l’intégration Intune et Active Directory selon les besoins et les interfaces officiellement disponibles.
- [ ] Gérer les permissions, les journaux et les politiques d’organisation.
- [ ] Ne pas prétendre à une conformité ISO 27001 ou NIS 2 sans analyse et validation spécifiques.
- [ ] Prévoir une documentation d’administration, de déploiement et de confidentialité.

---

## Exigences transversales pour toutes les versions

### Sécurité

- [ ] Aucune suppression système automatique.
- [ ] Aucun effacement de résidus sans aperçu et confirmation.
- [ ] Aucune décision destructive prise uniquement par l’IA.
- [ ] Privilèges minimaux ; élévation seulement si nécessaire.
- [ ] Validation stricte des chemins, des cibles et des arguments.
- [ ] Journaux détaillés et gestion des erreurs.
- [ ] Consentement explicite pour les services externes et les données envoyées.
- [ ] Aucun secret, jeton ou clé API en clair dans les journaux.

### Fiabilité

- [ ] Code organisé en modules indépendants.
- [ ] MVVM, injection de dépendances et opérations longues asynchrones.
- [ ] Annulation prise en charge lorsqu’elle est sûre.
- [ ] Tests unitaires et tests d’intégration.
- [ ] Tests de régression pour les fonctions de sécurité.
- [ ] Mesures de performance et de consommation mémoire sur des inventaires de tailles différentes.
- [ ] Aucune fonctionnalité présentée comme terminée si elle est simulée ou partiellement implémentée.

### Confidentialité

- [ ] Fonctionnement hors ligne par défaut pour les tâches locales.
- [ ] Explication des données envoyées aux fournisseurs IA ou services de réputation.
- [ ] Configuration claire des services externes.
- [ ] Possibilité d’effacer les journaux et l’historique depuis l’application.
- [ ] Exports transparents sur les chemins et informations qu’ils contiennent.

### Expérience utilisateur

- [ ] Interface en français, accessible et cohérente.
- [ ] Progression, annulation et erreurs compréhensibles.
- [ ] Explications accessibles pour les termes techniques.
- [ ] Taille mesurée, taille estimée et taille déclarée clairement différenciées.
- [ ] Recommandations justifiées et niveau de confiance visible.
- [ ] Confirmation claire des actions irréversibles.

---

## Définition de « terminé » pour une version

Une version peut être marquée comme terminée seulement lorsque :

1. Les fonctionnalités annoncées sont présentes dans le code livré.
2. Les contrôles de l’interface sont reliés aux fonctions réelles.
3. Les tests unitaires et les tests d’intégration pertinents passent.
4. Les opérations sensibles ont été vérifiées dans un environnement de test.
5. Les erreurs, limites et permissions requises sont documentées.
6. Les rapports et messages ne prétendent pas à une précision supérieure à celle des mesures.
7. Aucune régression critique n’est connue.
8. Les instructions de compilation, d’exécution et de test sont à jour.

## Priorités recommandées

1. **Priorité 1 :** fiabilité et sécurité de la désinstallation.
2. **Priorité 2 :** mesure exacte ou honnêtement estimée de l’espace disque.
3. **Priorité 3 :** recommandations utiles sur les SDK, runtimes et outils de développement.
4. **Priorité 4 :** nettoyage des caches et données temporaires.
5. **Priorité 5 :** gestion des paquets et mises à jour.
6. **Priorité 6 :** fonctions avancées de compression, réputation, CLI et entreprise.

**Vision finale :** SoftwareManager doit permettre à l’utilisateur de comprendre ce qui est installé, où l’espace est utilisé, ce qui peut raisonnablement être nettoyé, pourquoi cette action est recommandée et quels risques elle présente — tout en gardant la décision finale entre ses mains.
