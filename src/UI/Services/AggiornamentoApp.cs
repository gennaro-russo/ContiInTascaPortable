using ContiInTasca.Aggiornamento;

namespace ContiInTasca.App.Services;

public sealed class AggiornamentoApp(IPiattaforma p, ClientAggiornamento client, BuildInstallata build)
{
    private const string KAuto = "aggiorna_auto", KUltimo = "aggiorna_ultimo";
    public Manifesto? Disponibile { get; private set; }
    public bool Automatico { get => p.Leggi(KAuto) != "0"; set => p.Scrivi(KAuto, value ? "1" : "0"); }

    public async Task<string?> ControllaAsync()
    {
        try
        {
            Disponibile = await client.CercaAsync(build.Numero);
            return Disponibile is null ? "Hai già l'ultima versione." : null;
        }
        catch (AggiornamentoException e) { return e.Message; }
    }

    /// <summary>All'apertura, al massimo ogni 3 ore. Un errore qui non disturba.</summary>
    public async Task<bool> ControllaInSilenzioAsync()
    {
        if (!p.PuoAggiornare || !Automatico) return false;
        if (long.TryParse(p.Leggi(KUltimo), out var t) && Math.Abs((DateTime.UtcNow - new DateTime(t)).TotalHours) < 3) return false;
        p.Scrivi(KUltimo, DateTime.UtcNow.Ticks.ToString());
        await ControllaAsync();
        return Disponibile is not null;
    }

    public async Task<string?> InstallaAsync(Action<double> avanzamento)
    {
        if (Disponibile is null) return null;
        try { await p.InstallaAsync(await client.ScaricaAsync(Disponibile, p.CartellaAggiornamenti, avanzamento)); return null; }
        catch (AggiornamentoException e) { return e.Message; }
    }
}

public sealed record BuildInstallata(int Numero);
