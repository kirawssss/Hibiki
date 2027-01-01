using System;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Hibiki.Core;

namespace Hibiki.Audio;

/// <summary>Sortie son de Windows. Sur téléphone, mobile/Hibiki/Moteur.cs prend sa place.</summary>
public sealed partial class Engine : IWaveProvider
{
    WasapiOut? _dev; MMDeviceEnumerator? _enum; Watcher? _watch;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);

    partial void WatchDevices() { _enum = new MMDeviceEnumerator(); _watch = new Watcher(this); _enum.RegisterEndpointNotificationCallback(_watch); }
    partial void UnwatchDevices() { if (_enum != null) try { _enum.UnregisterEndpointNotificationCallback(_watch); } catch { } }

    public int Read(byte[] buffer, int offset, int count)
    {
        var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count));
        Mix(f);
        return count;
    }

    readonly object _devLock = new();

    void OpenDevice()
    {
        if (_silent) return;
        lock (_devLock)
        {
            if (_dev != null || _disposed) return;
            try
            {
                var dev = _enum!.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var w = new WasapiOut(dev, AudioClientShareMode.Shared, true, 80);
                w.PlaybackStopped += (_, e) =>
                {
                    if (e.Exception == null || _disposed) return;
                    Log.Write("Sortie son", e.Exception);
                    Reopen();
                };
                w.Init(this); w.Play();
                _dev = w;
            }
            catch (Exception e)
            {
                Log.Write("Ouverture du son", e);
                _playing = false;
                DeviceError?.Invoke("Aucune sortie audio disponible");
            }
        }
    }

    void CloseDevice()
    {
        lock (_devLock) { var w = _dev; _dev = null; try { w?.Dispose(); } catch (Exception e) { Log.Write("Fermeture du son", e); } }
    }

    int _reopen;
    void Reopen()
    {
        int v = Interlocked.Increment(ref _reopen);
        Task.Delay(250).ContinueWith(_ => { if (v != _reopen) return; CloseDevice(); if (_playing) OpenDevice(); });
    }

    sealed class Watcher : IMMNotificationClient
    {
        readonly Engine _e; public Watcher(Engine e) => _e = e;
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id) { if (flow == DataFlow.Render && role == Role.Multimedia) _e.Reopen(); }
        public void OnDeviceAdded(string id) { }
        public void OnDeviceRemoved(string id) { }
        public void OnDeviceStateChanged(string id, DeviceState s) { }
        public void OnPropertyValueChanged(string id, PropertyKey k) { }
    }
}
