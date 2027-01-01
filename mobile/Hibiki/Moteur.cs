using System;
using Hibiki.Core;

namespace Hibiki.Audio;

/// <summary>Sortie son du téléphone (Engine.Windows.cs joue ce rôle sur PC).</summary>
public sealed partial class Engine
{
    readonly object _devLock = new(); IDisposable? _dev;

    void OpenDevice()
    {
        if (_silent) return;
        lock (_devLock)
        {
            if (_dev != null || _disposed) return;
            try { _dev = Device.It.OpenSound(this); }
            catch (Exception e) { Log.Write("Ouverture du son", e); _playing = false; DeviceError?.Invoke("Le son n'a pas pu démarrer"); }
        }
    }

    void CloseDevice() { lock (_devLock) { var d = _dev; _dev = null; try { d?.Dispose(); } catch (Exception e) { Log.Write("Fermeture du son", e); } } }

    /// <summary>La sortie a été coupée par le système : on la rouvre si la musique doit jouer.</summary>
    public void Reopen() { CloseDevice(); if (_playing) OpenDevice(); }
}
