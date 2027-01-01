"""Génération locale avec Pillow et NumPy."""
from pathlib import Path
import numpy as np
from PIL import Image

res = Path(__file__).resolve().parent / "res"
source = res.parent.parent / "icones"
alpha = Image.open(source / "symbole.png").getchannel("A")
a = np.asarray(alpha)
densites = dict(mdpi=48, hdpi=72, xhdpi=96, xxhdpi=144, xxxhdpi=192)


def couches(carre):
    # Interpoler entre les deux bords de chaque trait pour retrouver le fond.
    rgb = np.asarray(carre)
    fond = rgb.copy()
    x = np.arange(carre.width)
    for y, ligne in enumerate(a):
        if ligne.any():
            libre = ligne == 0
            for c in range(3):
                fond[y, :, c] = np.interp(x, x[libre], rgb[y, libre, c]).round()
    # Inverser le mélange aux bords, conserver aussi les dégradés or et nuit.
    poids = np.maximum(1, a[:, :, None]).astype(float) / 255
    couleur = fond + (rgb.astype(float) - fond) / poids
    symbole = Image.fromarray(couleur.round().clip(0, 255).astype("uint8"))
    symbole.putalpha(alpha)
    return Image.fromarray(fond), symbole


def couche(image, taille):
    # Le lanceur affiche les 72 dp centraux des 108 dp de la couche.
    marge = taille // 6
    centre = taille - 2 * marge
    pixels = np.asarray(image.resize((centre, centre), Image.Resampling.LANCZOS))
    return Image.fromarray(np.pad(pixels, ((marge, marge), (marge, marge), (0, 0)), mode="edge"))


adaptive = res / "mipmap-anydpi-v26"
adaptive.mkdir(parents=True, exist_ok=True)
mono = Image.new("RGBA", alpha.size, "white")
mono.putalpha(alpha)
for dpi, px in densites.items():
    dossier = res / ("mipmap-" + dpi)
    dossier.mkdir(exist_ok=True)
    couche(mono, px * 108 // 48).save(dossier / "mono.png")
    mono.resize((px // 2,) * 2, Image.Resampling.LANCZOS).save(dossier / "musique.png")

for cle in "violet nuit noir blanc rouge rose orange or vert bleu".split():
    carre = Image.open(source / (cle + ".png")).convert("RGB")
    fond, symbole = couches(carre)
    for dpi, px in densites.items():
        dossier = res / ("mipmap-" + dpi)
        carre.resize((px, px), Image.Resampling.LANCZOS).save(dossier / (cle + ".png"))
        couche(fond, px * 108 // 48).save(dossier / (cle + "_fond.png"))
        couche(symbole, px * 108 // 48).save(dossier / (cle + "_symbole.png"))
    (adaptive / (cle + ".xml")).write_text(f"""<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
    <background android:drawable="@mipmap/{cle}_fond" />
    <foreground android:drawable="@mipmap/{cle}_symbole" />
    <monochrome android:drawable="@mipmap/mono" />
</adaptive-icon>
""", encoding="utf-8")
