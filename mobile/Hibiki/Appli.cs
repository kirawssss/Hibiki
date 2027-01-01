using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Hibiki.UI;

public sealed class Appli : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark; Name = "Hibiki";
        var t = new FluentTheme(); t.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#A78BFA"), RegionColor = Color.Parse("#07040F") }; Styles.Add(t);
    }
    public override void OnFrameworkInitializationCompleted()
    {
        // L'écran peut être détruit puis recréé par le système : la musique, elle, vit dans Hub.
        if (ApplicationLifetime is IActivityApplicationLifetime a) a.MainViewFactory = () => new Shell();
        else if (ApplicationLifetime is ISingleViewApplicationLifetime s) s.MainView = new Shell();
        base.OnFrameworkInitializationCompleted();
    }
}
