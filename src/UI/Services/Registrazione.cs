using ContiInTasca.Aggiornamento;
using ContiInTasca.App.Services.Api;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace ContiInTasca.App.Services;

public static class Registrazione
{
    public const string Manifesto = "https://raw.githubusercontent.com/gennaro-russo/ContiInTascaPortable/main/docs/update/latest.json";

    /// <summary>Servizi comuni ad app e anteprima. Chi chiama registra IPiattaforma, CustodeArchivio e BuildInstallata.</summary>
    public static IServiceCollection AddContiInTasca(this IServiceCollection s)
    {
        s.AddMudServices(c => { c.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.TopCenter; c.SnackbarConfiguration.VisibleStateDuration = 3500; });
        s.AddSingleton<Serratura>(); s.AddSingleton<PostaInArrivo>(); s.AddSingleton<GestoreFile>();
        s.AddSingleton<PrivacyModeService>(); s.AddSingleton<StatoRicercheService>();
        s.AddSingleton(_ => new ClientAggiornamento(new HttpClient { Timeout = TimeSpan.FromMinutes(5) }, Manifesto));
        s.AddSingleton<AggiornamentoApp>();
        s.AddSingleton<MovimentiApi>(); s.AddSingleton<ContiApi>(); s.AddSingleton<CategorieApi>(); s.AddSingleton<TagApi>();
        s.AddSingleton<RegoleApi>(); s.AddSingleton<SaldiApi>(); s.AddSingleton<AndamentoApi>(); s.AddSingleton<DashboardApi>();
        s.AddSingleton<ProiezioniApi>(); s.AddSingleton<BancheApi>(); s.AddSingleton<TipologieContiApi>();
        s.AddSingleton<ImportExcelApi>(); s.AddSingleton<PersoneApi>();
        return s;
    }
}
