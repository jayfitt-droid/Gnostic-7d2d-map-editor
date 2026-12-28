using System.Globalization;
using System.IO;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using Velopack;

namespace MapEditor.App;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Velopack's install, update and uninstall hooks run first; when the installer starts the app for one of
        // them, Run() does the work and exits.
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => ProjectFileAssociation.Register())
            .OnAfterUpdateFastCallback(_ => ProjectFileAssociation.Register())
            .OnBeforeUninstallFastCallback(_ => ProjectFileAssociation.Unregister())
            .Run();

        var settings = AppSettings.Load(Path.Combine(CacheFolders.SettingsFolder, "settings.json"), App.LogError, App.LogNote);
        var language = LanguageOptions.Resolve(settings.Language, CultureInfo.CurrentUICulture, LanguageOptions.Available);
        LocalizedText.Shared.SetLanguage(language);

        var app = new App { Settings = settings };
        app.InitializeComponent();
        app.Run();
    }
}
