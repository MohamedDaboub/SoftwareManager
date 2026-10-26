# Guide de Démarrage et Utilisation — SoftwareManager

Ce document explique pas à pas comment lancer, compiler, tester et déployer l'application **SoftwareManager**.

---

## 🚀 1. Lancement Rapide (Méthode la plus simple)

### Option A : Double-clic sur le script
Double-cliquez simplement sur le fichier :
```
Lancer.bat
```
à la racine du projet. L'application se compilera et démarrera automatiquement son interface graphique moderne.

---

### Option B : En ligne de commande (PowerShell / Terminal)
Ouvrez PowerShell dans le dossier `SoftwareManager` et tapez :

```powershell
dotnet run --project src\Application.UI\Application.UI.csproj
```

---

### Option C : Lancer directement l'exécutable compilé
L'exécutable compilé est disponible directement à l'emplacement suivant :
```
src\Application.UI\bin\Debug\net10.0-windows\Application.UI.exe
```
*(Ou dans `publish\Application.UI.exe` si vous avez généré la version publiée).*

---

## 🛠️ 2. Compilation et Tests Automatisés

### Compiler l'ensemble de la solution
```powershell
dotnet build
```

### Exécuter les 84 tests unitaires et d'intégration
```powershell
dotnet test
```
Tous les tests valident :
- La détection et classification des outils dev et runtimes (.NET, VS, Git, Node, Python, CMake, etc.).
- Les garde-fous de sécurité `PathGuard` et `RegistryGuard` (interdiction formelle de toucher à Windows, System32, aux clés système et aux documents utilisateur).
- L'algorithme du **Nettoyage Intelligent** (les 4 catégories : Probablement inutile, À vérifier, Potentiellement nécessaire, Composant système protégé).
- L'analyse des volumineux **Caches de Développement** (NuGet, npm, pip, Cargo, Gradle, Yarn) et des programmes au démarrage Windows.
- L'absence de dépendance circulaire dans le conteneur d'injection de dépendances (DI).
- La génération des plans de désinstallation (MSI, Win32, AppX/MSStore, Winget, Chocolatey, Scoop, Portables).
- Le calcul de taille réelle sur le disque (exclusion des dossiers protégés et liens symboliques).
- L'analyse des résidus post-désinstallation et la persistance des journaux et paramètres.

---

## 📦 3. Générer un Exécutable Autonome (Publication)

Pour générer un exécutable optimisé pour la distribution :

```powershell
dotnet publish src\Application.UI\Application.UI.csproj -c Release -o ./publish
```

Le dossier `publish\` contiendra :
- `Application.UI.exe` (l'application prête à l'emploi)
- Les dépendances et modules compilés

---

## 🌟 4. Fonctionnalités de l'Interface Graphique

L'application propose une interface sombre moderne en français avec navigation latérale :

1. **📦 Logiciels installés** :
   - Tableau complet de tous les logiciels avec recherche instantanée et filtres (Outils dev, MSI, Win32, Store AppX, Winget, Portables, MàJ disponibles, Taille inconnue).
   - Panneau latéral affichant les détails complets (chemins, commandes, éditeur, architecture, niveau de confiance).
   - Bouton **« Calculer la taille réelle »** : mesure l'espace physique occupé par le dossier d'installation, les caches temporaires et les données utilisateur dans AppData.
   - Bouton **« Désinstaller ce logiciel »** : exécute le désinstalleur officiel Windows avec demande UAC normale.
   - Boutons **« Exporter CSV »** et **« Exporter JSON »**.

2. **🧠 Nettoyage intelligent** :
   - Analyse automatique de vos runtimes et outils de développement.
   - Classement en 4 catégories :
     * 🟢 **Probablement inutile** (anciens correctifs .NET remplacés par une version plus récente de la même branche sans dépendance connue).
     * 🟡 **À vérifier** (versions multiples d'outils dont l'utilité exacte ne peut pas être devinée).
     * 🔵 **Potentiellement nécessaire** (dernière version de sa branche, redistribuables Visual C++, outils requis par des applications tierces).
     * ⚪ **Composant système protégé** (.NET Framework Windows, etc. — non désinstallables).
   - Case à cocher **« Mode simulation (Dry Run) »** : testez l'opération sans rien modifier sur votre ordinateur.
   - Bouton **« Vérifier les dépendances »** et **« Désinstaller la sélection »** avec récapitulatif avant action.

3. **🛠️ Outils de développement** :
   - Vue dédiée inspectant les SDKs .NET, Runtimes .NET, Visual Studio / Build Tools, et compilateurs CLI (Python, Node.js, Git, Rust, Go, CMake, Ninja, Java).
   - Bouton **« Tester la commande »** pour exécuter la CLI en direct et afficher la sortie réelle dans la console intégrée.

4. **🛡️ Résidus & Traces** :
   - Détecte les dossiers d'installation orphelins, les fichiers de cache résiduels, les raccourcis brisés du menu Démarrer et les clés de registre orphelines.
   - Validation stricte de sécurité via `PathGuard` et `RegistryGuard`.
   - Bouton **« Supprimer les résidus sélectionnés »** avec confirmation explicite.

5. **📜 Historique & Logs** :
   - Journal complet de toutes les opérations de désinstallation (date, heure, code de sortie, message Windows, espace libéré).
   - Historique des analyses système.

6. **⚙️ Paramètres & Sécurité** :
   - Préférences d'analyse et de confirmation.
   - Explications de sécurité : 100% local, aucune télémétrie, respect strict des privilèges Windows.
   - Informations système (version OS, runtime .NET 10, architecture).
