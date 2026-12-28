using System.Globalization;
using ContiInTasca.App.Services;
using ContiInTasca.Archivio;
using Microsoft.Maui.LifecycleEvents;

namespace ContiInTasca.Android;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        CrashLogger.Init(FileSystem.AppDataDirectory);
        var it = CultureInfo.GetCultureInfo("it-IT");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = it;

        var b = MauiApp.CreateBuilder();
        b.UseMauiApp<App>();
        b.Services.AddMauiBlazorWebView();
        b.Services.AddSingleton<IPiattaforma, Piattaforma>();
        b.Services.AddSingleton(new BuildInstallata(int.Parse(AppInfo.Current.BuildString, CultureInfo.InvariantCulture)));
        b.Services.AddSingleton<IProtettoreChiave, ProtettoreKeystore>();
        b.Services.AddSingleton(s => new CustodeArchivio(Path.Combine(FileSystem.AppDataDirectory, "archivio"), s.GetRequiredService<IProtettoreChiave>()));
        b.Services.AddContiInTasca();
        b.ConfigureLifecycleEvents(l => l.AddAndroid(a => a
            .OnStop(c => { Servizio<Serratura>()?.InSecondoPiano(); if (Servizio<Sincronizzatore>() is { DaInviare: true } s) { InvioInUscita.Programma(c); s.PrimaDiUscireAsync(); } })
            .OnResume(_ => { Servizio<Serratura>()?.InPrimoPiano(); Servizio<Sincronizzatore>()?.AlRitorno(); })));
        var app = b.Build();
        app.Services.GetRequiredService<IPiattaforma>().PulisciTemporanei();
        return app;
    }

    private static T? Servizio<T>() where T : class => IPlatformApplication.Current?.Services.GetService<T>();
}

public sealed class App : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? s)
    {
#if AUTOPROVA
        _ = Task.Run(Autoprova.EseguiAsync);
        return new(new ContentPage());
#else
        return new(new MainPage()) { Title = "ContiInTasca" };
#endif
    }
}
