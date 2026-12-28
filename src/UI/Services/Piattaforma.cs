namespace ContiInTasca.App.Services;

/// <summary>File scelto per la sincronizzazione: su Windows un percorso, su Android un permesso duraturo sul documento.</summary>
public sealed record FileSincro(string Id, string Nome);

/// <summary>Quello che cambia fra Android, Windows e l'anteprima.</summary>
public interface IPiattaforma
{
    string Versione { get; }
    /// <summary>True su Windows: menu sempre visibile, testi e blocco diversi.</summary>
    bool Computer { get; }
    /// <summary>«telefono» o «PC», per i testi.</summary>
    string Nome => Computer ? "PC" : "telefono";

    /// <summary>
    /// Windows: fa scegliere la cartella, il nome del file è fisso. Android: un file esistente o dove crearne uno,
    /// perché le app cloud lì non lasciano scegliere una cartella. Null se si annulla.
    /// </summary>
    Task<FileSincro?> ScegliSincroAsync(bool nuovo, string nomeProposto);
    /// <summary>Contenuto del file; vuoto se è appena stato creato.</summary>
    Task<byte[]> LeggiSincroAsync(string id);
    Task ScriviSincroAsync(string id, byte[] dati);
    /// <summary>Dove tenere le copie automatiche: accanto al file su Windows, nella memoria dell'app su Android.</summary>
    string CartellaCopie(string id);

    string? Leggi(string chiave);
    void Scrivi(string chiave, string valore);

    /// <summary>Android: foglio di condivisione con un file temporaneo. Windows: «Salva con nome». False se si annulla.</summary>
    Task<bool> CondividiAsync(string nome, byte[] dati, string titolo);
    /// <summary>Cancella i file temporanei condivisi in precedenza.</summary>
    void PulisciTemporanei();

    /// <summary>True se il dispositivo ha impronta, volto o PIN configurati.</summary>
    bool BloccoDisponibile { get; }
    Task<bool> AutenticaAsync(string motivo);

    bool PuoAggiornare { get; }
    Task InstallaAsync(string apk);
    string CartellaAggiornamenti { get; }
}

/// <summary>File arrivato da un'altra app con «Condividi» (WhatsApp, Drive, app della banca).</summary>
public sealed class PostaInArrivo
{
    public (string Nome, byte[] Dati)? File { get; private set; }
    public event Action? Arrivato;
    public void Metti(string nome, byte[] dati) { File = (nome, dati); Arrivato?.Invoke(); }
    public (string Nome, byte[] Dati)? Ritira() { var f = File; File = null; return f; }
}

/// <summary>Blocco dell'app: finché è chiusa non si mostra (né si legge) nulla dell'archivio.</summary>
public sealed class Serratura(IPiattaforma p)
{
    private const string KAttivo = "blocco_attivo", KSecondi = "blocco_secondi";
    private DateTime? _uscita;

    public bool Aperta { get; private set; }
    public event Action? Cambiata;

    /// <summary>Attivo di serie. Disattivarlo è una scelta esplicita.</summary>
    public bool Attivo { get => p.Leggi(KAttivo) != "0"; private set => p.Scrivi(KAttivo, value ? "1" : "0"); }
    public int Secondi { get => int.TryParse(p.Leggi(KSecondi), out var s) ? s : 60; set => p.Scrivi(KSecondi, value.ToString()); }

    public async Task<bool> ApriAsync()
    {
        if (!Attivo || !p.BloccoDisponibile) { Aperta = true; Cambiata?.Invoke(); return true; }
        if (!await p.AutenticaAsync("Apri ContiInTasca")) return false;
        Aperta = true; _uscita = null;
        Cambiata?.Invoke();
        return true;
    }

    /// <summary>Per cambiare questa scelta serve comunque lo sblocco del telefono.</summary>
    public async Task<bool> ImpostaAsync(bool attivo)
    {
        if (p.BloccoDisponibile && !await p.AutenticaAsync(attivo ? "Attiva il blocco" : "Togli il blocco")) return false;
        Attivo = attivo;
        return true;
    }

    // Si usa l'orologio di sistema solo se va avanti: se l'ora torna indietro, si blocca.
    public void InSecondoPiano() => _uscita ??= DateTime.UtcNow;
    public void InPrimoPiano()
    {
        if (_uscita is not { } u) return;
        _uscita = null;
        var fuori = (DateTime.UtcNow - u).TotalSeconds;
        if (Attivo && Aperta && p.BloccoDisponibile && (fuori < 0 || fuori >= Secondi)) { Aperta = false; Cambiata?.Invoke(); }
    }
}
