using System;
using System.Threading;
using AudioToolbox;
using AVFoundation;
using Hibiki.Audio;

namespace Hibiki;

sealed class Sortie : OutputAudioQueue, IDisposable
{
    const int Bloc = 480 * 2; // 10 ms, deux canaux
    readonly float[] _tampons = new float[3 * Bloc];
    readonly Thread _fil;
    volatile int _lecture, _ecriture;
    volatile bool _fermee;

    public Sortie(Engine moteur) : base(new AudioStreamBasicDescription
    {
        SampleRate = 48000, Format = AudioFormatType.LinearPCM,
        FormatFlags = AudioFormatFlags.LinearPCMIsFloat | AudioFormatFlags.LinearPCMIsPacked,
        ChannelsPerFrame = 2, FramesPerPacket = 1, BitsPerChannel = 32,
        BytesPerFrame = 8, BytesPerPacket = 8
    })
    {
        _fil = new Thread(() => Remplir(moteur)) { IsBackground = true, Name = "Mixage", Priority = ThreadPriority.AboveNormal };
        try
        {
            for (int i = 0; i < 3; i++)
            {
                Verifier(AllocateBuffer(Bloc * sizeof(float), out IntPtr tampon));
                Verifier(Envoyer(tampon));
            }
            _fil.Start();
            Verifier(Start());
        }
        catch { Dispose(); throw; }
    }

    static void Verifier(AudioQueueStatus etat)
    {
        if (etat != 0) throw new InvalidOperationException($"Erreur de sortie audio : {etat}");
    }

    // Mix prend un verrou et peut déclencher des événements. Un seul producteur
    // publie chaque bloc terminé, sans jamais écraser celui que lit la file.
    void Remplir(Engine moteur)
    {
        while (!_fermee)
        {
            int suivant = (_ecriture + Bloc) % _tampons.Length;
            if (suivant == _lecture) { Thread.Sleep(3); continue; }
            moteur.Mix(_tampons.AsSpan(_ecriture, Bloc));
            _ecriture = suivant;
        }
    }

    // Éviter l'allocation des arguments de l'événement BufferCompleted.
    protected override void OnBufferCompleted(IntPtr tampon)
    {
        if (!_fermee) Envoyer(tampon);
    }

    unsafe AudioQueueStatus Envoyer(IntPtr tampon)
    {
        var sortie = new Span<float>((void*)((AudioQueueBuffer*)tampon)->AudioData, Bloc);
        int debut = _lecture;
        if (debut == _ecriture) sortie.Clear();
        else
        {
            _tampons.AsSpan(debut, Bloc).CopyTo(sortie);
            _lecture = (debut + Bloc) % _tampons.Length;
        }
        return EnqueueBuffer(tampon, Bloc * sizeof(float), null!);
    }

    // AudioQueue.Dispose() contourne Dispose(bool). Réimplémenter IDisposable
    // pour arrêter le producteur même lorsque le moteur ferme via l'interface.
    public new void Dispose()
    {
        if (_fermee) return;
        _fermee = true;
        Stop(true);
        if (_fil.IsAlive) _fil.Join();
        base.Dispose();
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
    }
}
