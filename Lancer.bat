@echo off
title SoftwareManager - Compilation et Lancement
echo ========================================================
echo   SoftwareManager - Clean Windows Suite
echo ========================================================
echo.

echo [1/2] Fermeture des instances existantes et compilation du projet...
taskkill /F /IM Application.UI.exe >nul 2>&1
dotnet build src\Application.UI\Application.UI.csproj -c Release --nologo
if errorlevel 1 (
    echo.
    echo [ERREUR] Echec de la compilation. Verifiez les erreurs ci-dessus.
    echo.
    pause
    exit /b 1
)

echo.
echo [2/2] Lancement de l'application SoftwareManager...
dotnet run --project src\Application.UI\Application.UI.csproj -c Release --no-build
