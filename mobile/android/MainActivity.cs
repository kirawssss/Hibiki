using System;
using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia.Android;

namespace Hibiki;

[Application]
public class AndroidApp(IntPtr handle, JniHandleOwnership ownership)
    : AvaloniaAndroidApplication<UI.Appli>(handle, ownership)
{
    public override void OnCreate()
    {
        base.OnCreate();
        Device.It = new Appareil(this);
        Device.Visible = false;
        Hub.Start(FilesDir!.AbsolutePath);
    }
}

[Activity(Name = "app.hibiki.lecteur.MainActivity", Exported = false)]
public class MainActivity : AvaloniaMainActivity
{
    internal static MainActivity? Ecran { get; private set; }

    protected override void OnStart()
    {
        base.OnStart();
        Ecran = this;
        Device.Visible = true;
        if (Hub.Player.WantPlay) LectureService.Demarrer(this);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (Hub.Player.WantPlay) AutoriserNotifications();
    }

    internal void AutoriserNotifications()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || IsFinishing || IsDestroyed) return;
        const string droit = Android.Manifest.Permission.PostNotifications;
        var prefs = GetPreferences(Android.Content.FileCreationMode.Private)!;
        if (CheckSelfPermission(droit) == Permission.Granted || prefs.GetBoolean(droit, false)) return;
        prefs.Edit()!.PutBoolean(droit, true)!.Apply();
        RequestPermissions([droit], 1);
    }

    protected override void OnStop()
    {
        if (Ecran == this)
        {
            Ecran = null;
            Device.Visible = false;
        }
        base.OnStop();
    }
}
