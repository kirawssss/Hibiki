"""Regénère le catalogue à partir des icônes RGB déjà aplaties."""
import json
from pathlib import Path
from shutil import copyfile
from struct import unpack

racine = Path(__file__).resolve().parent
catalogue = racine / "Assets.xcassets"


def contenu(dossier, **champs):
    dossier.mkdir(parents=True, exist_ok=True)
    champs["info"] = {"author": "xcode", "version": 1}
    (dossier / "Contents.json").write_text(json.dumps(champs, indent=2) + "\n", encoding="utf-8")


contenu(catalogue)
for cle in "violet nuit noir blanc rouge rose orange or vert bleu".split():
    source = racine.parent / "icones" / (cle + ".png")
    with source.open("rb") as fichier:
        entete = fichier.read(26)
    if entete[:8] != b"\x89PNG\r\n\x1a\n" or unpack(">IIBB", entete[16:]) != (1024, 1024, 8, 2):
        raise ValueError(f"{source} doit être une image PNG RGB de 1024 × 1024")
    dossier = catalogue / (cle + ".appiconset")
    contenu(dossier, images=[dict(filename=source.name, idiom="universal", platform="ios", size="1024x1024")])
    copyfile(source, dossier / source.name)
