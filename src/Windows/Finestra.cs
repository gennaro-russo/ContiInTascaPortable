using System.Diagnostics;
using ContiInTasca.App.Components;
using ContiInTasca.App.Services;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;

namespace ContiInTasca.Windows;

internal sealed class Finestra : Form
{
    private readonly Sincronizzatore _sincro;
    private readonly Serratura _serratura;
    private bool _chiudi;

    public static Finestra? Attuale { get; private set; }

    public Finestra(IServiceProvider servizi)
    {
        Attuale = this;
        _sincro = servizi.GetRequiredService<Sincronizzatore>();
        _serratura = servizi.GetRequiredService<Serratura>();
        Text = "ContiInTasca";
        using (var i = typeof(Finestra).Assembly.GetManifestResourceStream("icona.ico")) if (i is not null) Icon = new Icon(i);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(480, 600);
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        ClientSize = new Size(Math.Min(LogicalToDeviceUnits(1280), area.Width - 40), Math.Min(LogicalToDeviceUnits(860), area.Height - 60));
        BackColor = Color.FromArgb(0xDD, 0xD4, 0xFF);

        var w = new BlazorWebView { Dock = DockStyle.Fill, HostPage = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"), Services = servizi };
        w.BlazorWebViewInitializing += (_, e) =>
        {
            e.UserDataFolder = Path.Combine(Program.Cartella, "WebView");
#if AUTOPROVA
            e.EnvironmentOptions = new() { AdditionalBrowserArguments = "--remote-debugging-port=9333 --remote-allow-origins=*" };
#endif
        };
        w.BlazorWebViewInitialized += (_, e) =>
        {
            var s = e.WebView.CoreWebView2.Settings;
            s.AreDevToolsEnabled = false; s.IsStatusBarEnabled = false; s.AreBrowserAcceleratorKeysEnabled = false;
            s.IsPasswordAutosaveEnabled = false; s.IsGeneralAutofillEnabled = false;   // le password dei file non si salvano nel browser
            e.WebView.CoreWebView2.ProcessFailed += (_, _) => CrashLogger.Scrivi("WebView2", null);
        };
        // L'app non apre siti: ogni collegamento esterno finisce nel browser.
        w.UrlLoading += (_, e) => { if (e.Url.Host is not ("0.0.0.1" or "0.0.0.0")) e.UrlLoadingStrategy = UrlLoadingStrategy.OpenExternally; };
        w.RootComponents.Add(new RootComponent("#app", typeof(Routes), null));
        Controls.Add(w);

        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) _serratura.InSecondoPiano(); else _serratura.InPrimoPiano(); };
        Activated += (_, _) => _sincro.AlRitorno();
        FormClosing += InChiusura;
#if AUTOPROVA
        if (Environment.GetEnvironmentVariable("CIT_PROVA_ZIP") is { Length: > 0 } zip)
        {
            Environment.SetEnvironmentVariable("CIT_PROVA_ZIP", "");
            Shown += async (_, _) => { await Task.Delay(6000); await Aggiornatore.InstallaAsync(zip); };
        }
#endif
    }

    /// <summary>Prima di chiudere si inviano le ultime modifiche, senza far aspettare più di qualche secondo.</summary>
    private async void InChiusura(object? s, FormClosingEventArgs e)
    {
        if (_chiudi || !_sincro.DaInviare || e.CloseReason == CloseReason.WindowsShutDown) return;
        e.Cancel = true; _chiudi = true;
        Text = "ContiInTasca — sincronizzo…"; Enabled = false;
        try { await Task.WhenAny(_sincro.PrimaDiUscireAsync(), Task.Delay(8000)); }
        catch (Exception ex) { CrashLogger.Scrivi("Chiusura", ex); }
        Close();
    }
}
