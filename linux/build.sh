#!/bin/bash
# Сборка для Linux. Нужны .NET SDK 10 и Python 3. Готовый файл: папка out (или $KDG_DEV/out, если задан KDG_DEV: там же SDK и пакеты).
set -o pipefail
cd "$(dirname "$0")"; export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
[ -z "$KDG_DEV" ] && [ -d "$HOME/KDG_Dev/dotnet" ] && KDG_DEV=$(cygpath -w "$HOME/KDG_Dev")
DOTNET=dotnet; OUT=out; PY=$(command -v python3 || command -v python)
if [ -n "$KDG_DEV" ]; then export KDG_DEV NUGET_PACKAGES="$KDG_DEV\\nuget"; DOTNET="$KDG_DEV\\dotnet\\dotnet.exe"; OUT="$KDG_DEV\\out"; PY=python; fi
# Словари и базы - те же файлы, что у версии для Windows
"$PY" -X utf8 -I lang/make.py || exit 1
"$DOTNET" publish -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$OUT" 2>&1 | grep -E "error|Ошиб|warning IL|-> .*out" | sed 's/ \[.*csproj\]//' | sort -u | cut -c1-260
