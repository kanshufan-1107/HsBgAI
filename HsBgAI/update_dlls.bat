@echo off
chcp 65001 >nul 2>&1
setlocal EnableExtensions EnableDelayedExpansion

rem ============================================================================
rem  Sync Hearthstone reference DLLs from the installed game into LibHearthstone
rem
rem  Usage:
rem    update_dlls.bat [ManagedDir^|HearthstoneDir] [--check] [--no-pause] [--all]
rem
rem  Options:
rem    --check      Only report which DLLs differ; do not copy
rem    --no-pause   Do not pause before exit
rem    --all        Copy every DLL even when its contents are identical
rem    -h, --help   Show this help
rem
rem  Environment:
rem    HEARTHSTONE_MANAGED  full path to Hearthstone_Data\Managed
rem    HEARTHSTONE_DIR      Hearthstone install dir (or Hearthstone_Data)
rem
rem  Exit codes:
rem    0  all copied / nothing outdated
rem    1  error (game dir not found, copy failed, ...)
rem    2  --check found outdated DLLs
rem ============================================================================

set "SCRIPT_NAME=%~nx0"
set "SCRIPT_DIR=%~dp0"
set "LIB_DIR=%SCRIPT_DIR%LibHearthstone"
rem DLLs that must NOT be overwritten by the game's copies:
rem UniTask / UniTask.Linq are a newer version used by the plugin build,
rem QRCoderUnity is not shipped with the game.
set "SKIP_LIST=UniTask.dll UniTask.Linq.dll QRCoderUnity.dll"

set "ARG_DIR="
set "CHECK_ONLY=0"
set "NO_PAUSE=0"
set "FORCE_ALL=0"

:parse_args
rem Use delayed expansion for the argument value: paths such as
rem "C:\Program Files (x86)\..." contain parentheses that would otherwise
rem break parsing of the if/else blocks below.
set "CUR=%~1"
if not defined CUR goto args_done
if /i "!CUR!"=="--check" (
    set "CHECK_ONLY=1"
) else if /i "!CUR!"=="--no-pause" (
    set "NO_PAUSE=1"
) else if /i "!CUR!"=="--all" (
    set "FORCE_ALL=1"
) else if /i "!CUR!"=="-h" (
    goto usage
) else if /i "!CUR!"=="--help" (
    goto usage
) else if not defined ARG_DIR (
    set "ARG_DIR=!CUR!"
) else (
    echo [WARN] Ignored unknown argument: !CUR!
)
shift
goto parse_args

:usage
echo Usage: %SCRIPT_NAME% [ManagedDir^|HearthstoneDir] [--check] [--no-pause] [--all]
echo.
echo   ManagedDir       Path to Hearthstone_Data\Managed, or the Hearthstone install dir
echo   --check          Report which DLLs differ without copying anything
echo   --no-pause       Do not pause before exit
echo   --all            Copy every DLL even when contents are identical
echo.
echo Environment variables:
echo   HEARTHSTONE_MANAGED  full path to Hearthstone_Data\Managed
echo   HEARTHSTONE_DIR      Hearthstone install dir
if "%NO_PAUSE%"=="0" pause
exit /b 0

:args_done
if not exist "%LIB_DIR%" (
    echo [ERROR] LibHearthstone directory not found: %LIB_DIR%
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

rem --- Resolve game Managed directory: argument > env var > common install paths
set "HS_DIR="
if defined ARG_DIR call :resolve_managed "%ARG_DIR%"
if not defined HS_DIR if defined HEARTHSTONE_MANAGED call :resolve_managed "%HEARTHSTONE_MANAGED%"
if not defined HS_DIR if defined HEARTHSTONE_DIR call :resolve_managed "%HEARTHSTONE_DIR%"
if not defined HS_DIR call :resolve_managed "%ProgramFiles(x86)%\Hearthstone"
if not defined HS_DIR call :resolve_managed "%ProgramFiles%\Hearthstone"
if not defined HS_DIR call :resolve_managed "C:\Program Files (x86)\Hearthstone"
if not defined HS_DIR call :resolve_managed "C:\Program Files\Hearthstone"
if not defined HS_DIR call :resolve_managed "D:\Program Files\Hearthstone"
if not defined HS_DIR call :resolve_managed "D:\Program Files (x86)\Hearthstone"
if not defined HS_DIR call :resolve_managed "D:\Hearthstone"
if not defined HS_DIR call :resolve_managed "E:\Hearthstone"
if not defined HS_DIR call :resolve_managed "E:\Program Files\Hearthstone"
if not defined HS_DIR call :resolve_managed "F:\Hearthstone"

if not defined HS_DIR (
    echo [ERROR] Hearthstone Managed directory not found.
    echo         Pass it explicitly, for example:
    echo         %SCRIPT_NAME% "C:\Program Files (x86)\Hearthstone\Hearthstone_Data\Managed"
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

echo Source : %HS_DIR%
echo Target : %LIB_DIR%
for %%F in ("%HS_DIR%\Assembly-CSharp.dll") do echo Game   : %%~nxF  %%~zF bytes  %%~tF
if "%CHECK_ONLY%"=="1" echo Mode   : check only (no files will be copied)
if "%FORCE_ALL%"=="1" echo Mode   : force copy all
echo.

set COUNT_UPDATED=0
set COUNT_SAME=0
set COUNT_OUTDATED=0
set COUNT_SKIPPED=0
set COUNT_MISSING=0
set COUNT_FAILED=0

for %%F in ("%LIB_DIR%\*.dll") do (
    set "name=%%~nxF"
    set "do_skip=0"
    for %%X in (%SKIP_LIST%) do (
        if /i "!name!"=="%%X" set "do_skip=1"
    )
    if "!do_skip!"=="1" (
        set /a COUNT_SKIPPED+=1
    ) else if not exist "%HS_DIR%\!name!" (
        echo [MISS]    !name!
        set /a COUNT_MISSING+=1
    ) else (
        call :sync_one "!name!"
    )
)

echo.
echo Summary:
echo   Updated   : %COUNT_UPDATED%
echo   Unchanged : %COUNT_SAME%
echo   Outdated  : %COUNT_OUTDATED%
echo   Skipped   : %COUNT_SKIPPED%
echo   Missing   : %COUNT_MISSING%
echo   Failed    : %COUNT_FAILED%

if not "%COUNT_MISSING%"=="0" (
    echo.
    echo [WARN] %COUNT_MISSING% DLL^(s^) in LibHearthstone are not in the game's Managed folder.
    echo        They were left untouched. Remove them manually if they are no longer needed.
)

if not "%COUNT_FAILED%"=="0" (
    echo.
    echo [ERROR] %COUNT_FAILED% DLL^(s^) failed to copy. Close programs locking the files and retry.
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

if "%CHECK_ONLY%"=="1" if not "%COUNT_OUTDATED%"=="0" (
    echo.
    echo [INFO] %COUNT_OUTDATED% DLL^(s^) differ from the game. Run without --check to update them.
    if "%NO_PAUSE%"=="0" pause
    exit /b 2
)

if "%NO_PAUSE%"=="0" pause
exit /b 0

rem ============================================================================
rem  :resolve_managed <path>
rem  Accepts Managed dir, Hearthstone_Data dir, or Hearthstone install dir and
rem  sets HS_DIR when Assembly-CSharp.dll is found there.
rem ============================================================================
:resolve_managed
if "%~1"=="" exit /b 0
if exist "%~1\Assembly-CSharp.dll" (
    set "HS_DIR=%~1"
    exit /b 0
)
if exist "%~1\Managed\Assembly-CSharp.dll" (
    set "HS_DIR=%~1\Managed"
    exit /b 0
)
if exist "%~1\Hearthstone_Data\Managed\Assembly-CSharp.dll" (
    set "HS_DIR=%~1\Hearthstone_Data\Managed"
    exit /b 0
)
exit /b 0

rem ============================================================================
rem  :sync_one <filename>
rem  Compares and copies a single DLL; increments one of the counters.
rem ============================================================================
:sync_one
set "name=%~1"
set "src=%HS_DIR%\%~1"
set "dst=%LIB_DIR%\%~1"

rem Fast path: different size means definitely outdated; only equal-size files
rem are byte-compared with fc /b (much faster than hashing every big DLL).
set "same=0"
for %%A in ("%src%") do set "srcSize=%%~zA"
for %%B in ("%dst%") do set "dstSize=%%~zB"
if "!srcSize!"=="!dstSize!" (
    fc /b "%src%" "%dst%" >nul 2>&1
    if not errorlevel 1 set "same=1"
)
if "!same!"=="1" if "!FORCE_ALL!"=="0" (
    set /a COUNT_SAME+=1
    exit /b 0
)

if "!CHECK_ONLY!"=="1" (
    echo [DIFF]    %~1
    set /a COUNT_OUTDATED+=1
    exit /b 0
)

copy /y "%src%" "%dst%" >nul
if errorlevel 1 (
    echo [FAIL]    %~1  ^(copy failed, file may be locked^)
    set /a COUNT_FAILED+=1
    exit /b 0
)
echo [UPDATE]  %~1
set /a COUNT_UPDATED+=1
exit /b 0
