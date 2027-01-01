using System;
using System.IO;
using Avalonia;
using Avalonia.iOS;
using Foundation;
using UIKit;

namespace Hibiki;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<UI.Appli>
{
    static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        builder.WithInterFont().AfterApplicationSetup(_ =>
        {
            var dir = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "..", "Library", "Application Support", "Hibiki"));
            Directory.CreateDirectory(dir);
            using var url = NSUrl.FromFilename(dir);
            if (!url.SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true), out var error))
                Console.Error.WriteLine($"Exclusion de la sauvegarde impossible : {error}");
            Device.It = new Appareil();
            Hub.Start(dir);
        });
}

