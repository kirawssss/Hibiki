#!/usr/bin/env bash
# Fabrique l'APK : apk.sh [options msbuild]
exec bash "$(dirname "$0")/b.sh" android/Hibiki.Android.csproj -c Release -p:LatestSupportedJavaVersion=25.0.99 "-p:AndroidSdkDirectory=$USERPROFILE\\.dotnet-mobile\\android-sdk" '-p:JavaSdkDirectory=C:\Program Files\Android\Android Studio\jbr' "$@"
