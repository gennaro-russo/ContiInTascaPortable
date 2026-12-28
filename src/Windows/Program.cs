using System.Diagnostics;
using System.Globalization;
using ContiInTasca.App.Services;
using ContiInTasca.Archivio;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;

namespace ContiInTasca.Windows;

internal static class Program
{
    /// <summary>
    /// I dati stanno nel profilo di Windows, non accanto all'exe: se la cartella del programma è in OneDrive,
    /// l'archivio in uso non deve essere copiato mentre l'app ci scrive.
    /// </summary>
    public static readonly string Cartella = Environment.GetEnvironmentVariable("CIT_CARTELLA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContiInTascaPortable");

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(Cartella);
        CrashLogger.Init(Cartella);
        Application.ThreadException += (_, e) => CrashLogger.Scrivi("Finestra", e.Exception);
        var it = CultureInfo.GetCultureInfo("it-IT");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = it;

        // Dopo un aggiornamento la versione vecchia può impiegare qualche secondo a chiudersi.
        using var unica = new Mutex(false, @"Local\ContiInTascaPortable");
        bool mia;
        try { mia = unica.WaitOne(args.Contains("--dopo-aggiornamento") ? 20_000 : 0); }
        catch (AbandonedMutexException) { mia = true; }
        if (!mia)
        {
            // Due finestre sullo stesso archivio si sovrascriverebbero a vicenda.
            MessageBox.Show("ContiInTasca è già aperta: cercala nella barra delle applicazioni.", "ContiInTasca", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Aggiornatore.Pulisci();
            if (!WebViewPresente())
            {
                MessageBox.Show("Manca un componente di Windows: «Microsoft Edge WebView2 Runtime».\nScaricalo gratis dal sito Microsoft e riapri l'app.", "ContiInTasca", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var s = new ServiceCollection();
            s.AddWindowsFormsBlazorWebView();
            s.AddSingleton<IPiattaforma, Piattaforma>();
            s.AddSingleton<IProtettoreChiave, ProtettoreWindows>();
            s.AddSingleton(new BuildInstallata(typeof(Program).Assembly.GetName().Version!.Revision));
            s.AddSingleton(p => new CustodeArchivio(Path.Combine(Cartella, "archivio"), p.GetRequiredService<IProtettoreChiave>()));
            s.AddContiInTasca(windows: true);
            using var servizi = s.BuildServiceProvider();
            Application.Run(new Finestra(servizi));
        }
        finally { unica.ReleaseMutex(); }
    }

    private static bool WebViewPresente()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch (WebView2RuntimeNotFoundException) { return false; }
    }
}
