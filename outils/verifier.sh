#!/bin/bash
# Compile puis parcourt l'appli hors écran, sans son, en deux parcours simultanés (DIR/base et DIR/plus). Images et resultat.txt dans chacun.
cd "$(dirname "$0")/.."
dotnet build Hibiki.csproj -c Release -v q -nologo 2>&1 | grep -E 'rror' | sed 's/\[C:.*//' | sort -u
run() { local d="$1"; shift; rm -rf "$d/donnees" "$d"/*.png "$d/resultat.txt"; mkdir -p "$d"; timeout 150 ./bin/Release/net8.0-windows10.0.19041.0/win-x64/Hibiki.exe --capture "$d" "$@"; }
run "$1/base" & run "$1/plus" extras & wait
for d in base plus; do echo "== $d"; cat "$1/$d/resultat.txt" "$1/$d/donnees/journal.txt" 2>/dev/null | cut -c1-400; done
