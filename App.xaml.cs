using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Markup;

namespace Caderno;

public partial class App : Application
{
    /// <summary>Held while the app is open, so a second copy only brings this one forward.</summary>
    static Mutex? _instanceLock;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ConfigureCulture();

        // --profile <folder> keeps notes and settings somewhere else (tests); without it, the real ones
        var profile = Option(e.Args, "--profile") is { } p ? Path.GetFullPath(p) : null;
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Caderno");
        var localData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Caderno");
        var settingsFile = Path.Combine(profile ?? appData, "settings.json");

        _instanceLock = new Mutex(true, LockName(settingsFile), out bool first);
        if (!first)
        {
            NativeWindow.BringOtherInstanceToFront();
            Shutdown();
            return;
        }

        var settings = Settings.Load(settingsFile);
        var root = !string.IsNullOrWhiteSpace(settings.NotesRoot)
            ? settings.NotesRoot
            : Path.Combine(profile ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Caderno");

        NoteStore store;
        try
        {
            store = new NoteStore(root, Path.Combine(profile ?? localData, "rescue"));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Não deu para abrir a pasta das anotações:\n{root}\n\n{ex.Message}",
                "Caderno", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // an unexpected error must not take the open note with it
        DispatcherUnhandledException += (_, args) =>
        {
            try { (MainWindow as Caderno.MainWindow)?.Flush(); } catch (Exception) { }
            MessageBox.Show($"Algo deu errado, mas a anotação foi salva.\n\n{args.Exception.Message}",
                "Caderno", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var window = new MainWindow(store, settings, settingsFile);
        MainWindow = window;
        window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // shutting Windows down with the notebook open still saves it
        (MainWindow as Caderno.MainWindow)?.Flush();
        base.OnSessionEnding(e);
    }

    static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static string LockName(string settingsFile)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(settingsFile).ToLowerInvariant()));
        return @"Local\Caderno-" + Convert.ToHexString(hash)[..16];
    }

    static void ConfigureCulture()
    {
        var ptBr = new CultureInfo("pt-BR");
        CultureInfo.DefaultThreadCurrentCulture = ptBr;
        CultureInfo.DefaultThreadCurrentUICulture = ptBr;
        CultureInfo.CurrentCulture = ptBr;
        CultureInfo.CurrentUICulture = ptBr;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("pt-BR")));
    }
}
