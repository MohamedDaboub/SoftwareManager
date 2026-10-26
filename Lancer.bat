@echo off
chcp 65001 > nul
title SoftwareManager - Démarrage de l'application
echo ========================================================
echo   SoftwareManager - Gestionnaire & Désinstallateur Propre
echo ========================================================
echo.
echo Lancement de l'application Windows...
dotnet run --project src\Application.UI\Application.UI.csproj
pause
