@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0"

echo ============================================
echo   IOFlint - One-Click GitHub Updater (main)
echo ============================================
echo.

where git >nul 2>nul
if errorlevel 1 (
    echo [ERROR] Git is not installed or not in PATH.
    echo Download Git from https://git-scm.com/download/win and try again.
    pause
    exit /b 1
)

if not exist ".git" (
    echo [INFO] No local git repo found here. Initializing...
    git init
    git branch -M main
    set /p REPO_URL="Paste your GitHub repo URL (e.g. https://github.com/user/IOFlint.git): "
    if "!REPO_URL!"=="" (
        echo [ERROR] No repository URL provided.
        pause
        exit /b 1
    )
    git remote add origin "!REPO_URL!"
)

echo [1/3] Staging all updated files...
git add -A

git diff --cached --quiet
if errorlevel 1 (
    echo [2/3] Committing changes...
    git commit -m "Update IOFlint (%DATE% %TIME%)"
) else (
    echo [2/3] No new file changes to commit.
)

echo [3/3] Pushing to origin/main...
git push -u origin main
if errorlevel 1 (
    echo.
    echo [ERROR] Push failed. If remote has newer commits, run: git pull --rebase origin main
    pause
    exit /b 1
)

where gh >nul 2>nul
if not errorlevel 1 (
    if exist "Release\IOFlint.exe" (
        echo.
        echo [OPTIONAL] Updating Release\IOFlint.exe on GitHub Release v1.0.0...
        gh release upload v1.0.0 "Release\IOFlint.exe" --clobber >nul 2>nul
        if not errorlevel 1 (
            echo [OK] Release v1.0.0 binary updated!
        )
    )
)

echo.
echo [DONE] IOFlint is now up to date on GitHub (main)!
pause
