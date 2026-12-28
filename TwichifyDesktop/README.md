# Twichify Desktop

Application Windows compagnon de [Twichify](../../Twichify) : lecteur musical via Windows SMTC (sans API Spotify Web), statistiques d'écoute locales, widgets Twichify dans WebView2 et compte Twitch partagé avec le site.

> Anciennement « Spotify Bridge Test » (prototype de diagnostic SMTC).

## Prérequis

- Windows 10 version 2004 ou plus récent (Windows 11 recommandé).
- .NET 8 SDK.
- Runtime WebView2 (inclus avec Windows 11 / Edge).
- Spotify pour Windows.

## Lancer depuis les sources

Dans le dossier du projet (celui qui contient `TwichifyDesktop.csproj`) :

```powershell
dotnet restore
dotnet run
```

Ou ouvrir `TwichifyDesktop.csproj` dans Visual Studio 2022 (workload « Développement .NET Desktop »).

## État actuel

- Interface HTML/CSS/JS dans le dossier `UI`, hébergée dans WebView2.
- Moteur SMTC (C#) : titre, artiste, album, pochette, état de lecture, progression extrapolée localement.
- Pas encore : authentification Twitch, statistiques SQLite, widgets réels, synchronisation MongoDB.

## Limites

- La durée est calculée depuis `EndTime - StartTime` ; si Spotify ne publie pas de timeline exploitable, elle reste indisponible.
- La progression est extrapolée localement entre deux lectures SMTC.
- SMTC dépend de ce que Spotify publie réellement (pochette, durée, session).
