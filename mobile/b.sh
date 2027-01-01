#!/usr/bin/env bash
# Compile un projet mobile avec le .NET 10 installé à part : b.sh Hibiki/Hibiki.Commun.csproj [options]
export DOTNET_ROOT="$USERPROFILE\\.dotnet-mobile" DOTNET_CLI_TELEMETRY_OPTOUT=1 JAVA_HOME='C:\Program Files\Android\Android Studio\jbr' ANDROID_HOME="$LOCALAPPDATA\\Android\\Sdk"
cd "$(dirname "$0")"; $HOME/.dotnet-mobile/dotnet.exe build "$@" -v q -nologo -clp:NoSummary 2>&1 | grep -E 'error|rreur\(s\)' | sed 's/\[C:.*//;s/.*source.Hibiki.//' | sort -u
