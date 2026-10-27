# SoftwareManager — refonte du design et de l'IA (Ollama inclus)

## Pourquoi Ollama ne fonctionnait pas

`AiSoftwareAssistant` exigeait une **clé d'API non vide** avant d'appeler n'importe quel modèle.
Ollama n'a pas de clé : l'appel n'était donc jamais envoyé et l'application retombait **silencieusement**
sur le moteur hors-ligne. D'autres défauts s'ajoutaient :

- choisir un logiciel dans la liste déroulante ne lançait aucune analyse ;
- changer de fournisseur gardait l'adresse du précédent (ex. adresse de Claude pour Ollama) ;
- toute erreur (serveur éteint, modèle absent, clé refusée) était avalée sans message ;
- le modèle n'était pas modifiable (la liste déroulante n'acceptait pas la saisie) ;
- aucun streaming : l'interface restait figée jusqu'à la réponse complète.

## Utiliser Ollama (3 étapes)

1. Installer Ollama (https://ollama.com/download) et le lancer.
2. Installer un modèle, par exemple : `ollama pull llama3.2`
3. Dans l'application : **Paramètres → Assistant IA → Ollama → Tester la connexion → Enregistrer**.

L'adresse par défaut est `http://localhost:11434`. Laissez le champ « Modèle » vide pour utiliser
automatiquement le premier modèle installé. Les anciennes adresses (`…/v1/chat/completions`) sont reconnues.

## IA (Application.Core)

- Nouveau dossier `Services/Llm/` : client **Ollama natif** (`/api/chat` en flux, `/api/tags`, `/api/version`),
  client **OpenAI-compatible** (OpenAI, Gemini, LM Studio, vLLM…) et client **Claude**, tous en streaming.
- Ollama et les serveurs OpenAI-compatibles personnalisés ne demandent **aucune clé**.
- Réponses **en flux** (mot à mot) avec bouton Stop ; délais adaptés au chargement d'un modèle local.
- Analyse **structurée** : schéma JSON imposé à Ollama, parseur tolérant (blocs ```json, casse, champs manquants).
- **Règle de prudence** : un modèle peut renforcer un avertissement, jamais l'affaiblir
  (un composant système ne peut pas être déclaré « sans risque »).
- Erreurs **explicites** en français (Ollama éteint, `ollama pull X` si le modèle manque, clé refusée, limite de débit…),
  puis repli sur le moteur hors-ligne avec la raison affichée.
- Blocs de raisonnement `<think>…</think>` (deepseek-r1, qwen3…) retirés des réponses.
- Test de connexion : serveur joignable, version, modèles installés, modèle prêt ou non.
- Corrections du moteur hors-ligne : « Adobe **Digital** Editions » n'est plus pris pour Git, « pro**gram**me » pour de la RAM.

## Interface

- **Nouvelle palette** « ardoise & azur » en couches, dégradé « aurore » réservé à l'assistant IA.
- **Icônes vectorielles** (`Controls/Icon`, `Styles/Icons.xaml`) à la place des emojis dans la navigation et les en-têtes.
- **Barre latérale** par groupes, indicateur de page active (synchronisé même en navigation programmatique).
- **Ruban de métriques** unique au lieu de sept cartes ; **barre d'état** avec voyant IA cliquable.
- **Assistant IA** : sélecteur de logiciel avec recherche, fiche d'analyse (verdict coloré, sections),
  discussion avec rendu Markdown, indicateur de saisie, suggestions, copier, réinitialiser, bandeau si l'IA a échoué.
- **Paramètres** : fournisseurs en puces, bloc Ollama (modèles installés cliquables), clé masquable, test de connexion.
- Tous les contrôles restylés (boutons, champs, listes déroulantes éditables, onglets, tableaux, cases, barre de progression,
  barres de défilement, infobulles) : les vues existantes en profitent automatiquement.

## Tests

`tests/Application.Tests/AiProviderTests.cs` (11 tests, sans réseau) : Ollama sans clé, flux, modèle absent,
serveur éteint, règle de prudence, JSON dans un bloc de code, test de connexion, normalisation d'URL.

## À savoir

- La couche IA (Application.Core) a été compilée et testée (53 vérifications contre de faux serveurs Ollama/OpenAI/Claude).
  Les fichiers WPF (XAML, ViewModels) ont été validés statiquement (ressources, handlers, bindings) mais **n'ont pas pu être
  compilés ni affichés** dans l'environnement où ils ont été écrits (pas de Windows) : faites un `dotnet build` puis
  parcourez les écrans ; signalez-moi tout ajustement visuel.
- La clé d'API reste stockée en clair dans le JSON des paramètres (comme avant). Piste : la chiffrer avec DPAPI.
- Quelques emojis subsistent dans des libellés de boutons des vues secondaires.
- Le dossier `publish/` de l'ancienne archive est obsolète : régénérez-le avec `dotnet publish`.
