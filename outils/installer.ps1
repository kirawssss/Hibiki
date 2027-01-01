# Compile Hibiki et met a jour la copie installee. Le dossier donnees n'est jamais touche.
$cible = Join-Path $env:USERPROFILE 'Hibiki'
$source = Split-Path $PSScriptRoot
$ouvert = Get-Process Hibiki -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$cible\Hibiki.exe" }
# Fermer le mini-lecteur rouvre la fenetre principale : on redemande jusqu'a la vraie fermeture.
foreach ($p in $ouvert) { foreach ($essai in 1..4) { $p.Refresh(); if ($p.HasExited) { break }; [void]$p.CloseMainWindow(); [void]$p.WaitForExit(4000) } }
if ($ouvert | Where-Object { -not $_.HasExited }) { 'Hibiki est encore ouvert : ferme-le puis relance.'; exit 1 }
dotnet publish "$source\Hibiki.csproj" -c Release -o $cible -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none -v q -nologo
if ($LASTEXITCODE -ne 0) { exit 1 }
$apps = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Applications'
$dossier = if (Test-Path $apps) { $apps } else { [Environment]::GetFolderPath('Desktop') }
$l = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $dossier 'Hibiki.lnk'))
$l.TargetPath = "$cible\Hibiki.exe"; $l.WorkingDirectory = $cible; $l.Save()
"Installe dans $cible, raccourci dans $dossier"
Get-ChildItem $cible -File | Select-Object Name, Length
