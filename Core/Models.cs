using System;
using System.Collections.Generic;
using System.Linq;

namespace Hibiki.Core;

public sealed class Track
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string? ArtistId { get; set; }
    public string? Album { get; set; }
    public string? AlbumId { get; set; }
    public string? Thumb { get; set; }
    public int Seconds { get; set; }
    /// <summary>Proposé par l'algorithme, et non choisi par l'utilisateur.</summary>
    public bool Auto { get; set; }
    public bool Fresh { get; set; }
    public Track Copy() => (Track)MemberwiseClone();
    /// <summary>Le même titre, comme choisi par l'utilisateur.</summary>
    public Track Mine() { if (!Auto && !Fresh) return this; var t = Copy(); t.Auto = t.Fresh = false; return t; }

    public static string Time(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}

public enum CardKind { Album, Artist, Playlist, Song, Local }

public sealed class Card
{
    public CardKind Kind { get; set; }
    public string Id { get; set; } = "";
    public string? Params { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string? Thumb { get; set; }
    public Track? Track { get; set; }
    /// <summary>Playlist de l'utilisateur représentée par cette carte.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Playlist? Own { get; set; }
}

/// <summary>Album ou playlist du catalogue gardé hors ligne, avec sa liste de titres.</summary>
public sealed class OfflinePage
{
    public Card Card { get; set; } = new();
    public string Subtitle { get; set; } = "";
    public List<Track> Tracks { get; set; } = new();
}

public sealed class Shelf
{
    public string Title { get; set; } = "";
    public List<Card> Cards { get; set; } = new();
}

/// <summary>Une page : un en-tête puis des éléments de types variés (titres de section, rangées, morceaux).</summary>
public sealed class PageData
{
    /// <summary>La fin de la liste n'a pas pu être chargée.</summary>
    public bool Partial { get; set; }
    public CardKind Kind { get; set; }
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string? Thumb { get; set; }
    public List<Track> Tracks { get; set; } = new();
    public List<Shelf> Shelves { get; set; } = new();
}

public sealed class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>Image choisie par l'utilisateur (nom de fichier dans « couvertures »).</summary>
    public string? Cover { get; set; }
    /// <summary>Titres d'un import qui restent à chercher.</summary>
    public List<Wanted> Pending { get; set; } = new();
    public List<string> Missing { get; set; } = new();
    public List<Track> Tracks { get; set; } = new();
}

public sealed record Wanted(string Title, string Artist, double Seconds);

public sealed class Settings
{
    public double Crossfade { get; set; } = 6;
    public bool Normalize { get; set; } = true;
    public bool Autoplay { get; set; } = true;
    /// <summary>Mode DJ : la suite est choisie pour s'enchaîner avec le titre en cours.</summary>
    public bool Dj { get; set; }
    /// <summary>Où passer d'un titre à l'autre : 0 vers la fin, 1 partout, 2 courts extraits.</summary>
    public int DjWhere { get; set; } = 1;
    /// <summary>Gestes permis (voir Hibiki.Audio.Moves).</summary>
    public int DjMoves { get; set; } = 63;
    public bool Motion { get; set; } = true;
    public double CacheGb { get; set; } = 2;
    public double Volume { get; set; } = 0.7;
    public bool Shuffle { get; set; }
    public int Repeat { get; set; }
    /// <summary>0 = surtout des titres connus, 1 = surtout des découvertes.</summary>
    public double Discovery { get; set; } = .5;
    public bool OfflineMode { get; set; }
    /// <summary>Réseau de points en fond, comme dans Hikari.</summary>
    public bool Graph { get; set; } = true;
    public bool CoverColors { get; set; } = true;
    /// <summary>Téléphone : ne télécharger la musique hors ligne qu'en Wi-Fi.</summary>
    public bool WifiOnly { get; set; } = true;
    public double[] Eq { get; set; } = new double[10];
    /// <summary>Effets du lecteur (voir Hibiki.Audio.Fx) : 1 = 100 % de basses, 1 = vitesse normale, 0 à 1 de réverbération.</summary>
    public double BassBoost { get; set; }
    public double Speed { get; set; } = 1;
    public double Reverb { get; set; }
    /// <summary>Caractère des basses (voir Hibiki.Audio.Fx.Styles).</summary>
    public int BassStyle { get; set; } = 5;
    /// <summary>Couleur de l'icône sur Windows.</summary>
    public string AppIcon { get; set; } = "violet";
    public List<FxPreset> FxPresets { get; set; } = new();
}

/// <summary>Réglage d'effets enregistré par l'utilisateur.</summary>
public sealed class FxPreset
{
    public string Name { get; set; } = "";
    public double Bass { get; set; }
    public double Speed { get; set; } = 1;
    public double Reverb { get; set; }
    public int Style { get; set; }
    public double[]? Eq { get; set; }
}
