# Gestionnaire de logiciels — Étape 1 (cœur « Nettoyage intelligent »)

## État honnête
Écrit sans pouvoir compiler (pas de SDK .NET dans l'environnement de génération). **Rien n'a été compilé ni testé.**
Lancez `dotnet build` puis `dotnet test` ; envoyez-moi les erreurs éventuelles, je les corrige.

## Contenu de l'étape 1
- Core : modèles, classification des outils de dev, dédoublonnage.
- Security : `PathGuard` (chemins protégés / suppression limitée à une racine approuvée).
- Scanner : lecture du registre (HKLM 64/32, HKCU), lecture seule.
- Analysis : `CleanupAnalyzer` (4 catégories, raisons, dépendants, tailles). Aucune référence au module de désinstallation.
- Uninstaller : planificateur, simulation, confirmation par opération, exécution (ShellExecute → UAC normal), codes de sortie.
- Tests xUnit.

## Pas encore fait (étapes suivantes)
UI WPF/MVVM (boutons « Vérifier les dépendances » / « Désinstaller les éléments sélectionnés »), AppX/MSIX, winget/choco/scoop,
détection par chemins connus (dotnet --list-sdks, vswhere…), taille mesurée, SQLite/historique, export CSV/JSON, résidus, installateur.

## Commandes
```powershell
dotnet new sln -n SoftwareManager
dotnet sln add (Get-ChildItem -Recurse src,tests -Filter *.csproj)
dotnet restore
dotnet build
dotnet test
```
Si .NET 10 n'est pas installé : remplacer `net10.0` par `net8.0` dans `Directory.Build.props` et `net10.0-windows` par `net8.0-windows` dans le projet Scanner.
