#!/bin/bash
# Сборка для Linux на Alenka-PC. SDK лежит в KDG_Dev, в систему не установлен.
cd "$(dirname "$0")"; export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NUGET_PACKAGES='C:\Users\Alenka\KDG_Dev\nuget'
# Словари - те же файлы, что у версии для Windows
python -X utf8 -I lang/make.py
/c/Users/Alenka/KDG_Dev/dotnet/dotnet.exe publish -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o 'C:\Users\Alenka\KDG_Dev\out' 2>&1 | grep -E "error|Ошиб|warning IL|-> .*out" | sed 's/ \[C:.*//' | sort -u | cut -c1-260
