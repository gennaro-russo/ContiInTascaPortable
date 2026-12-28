using System.Text;
using ContiInTasca.Archivio;

namespace ContiInTasca.App.Services;

/// <summary>
/// Tiene allineati i dispositivi della stessa persona con un file cifrato in una cartella cloud, scelta dal selettore
/// del sistema (nessun accesso a Google o Microsoft dentro l'app). Ogni giro: legge, unisce, riscrive se serve.
/// Ogni dispositivo ha sempre tutti i propri dati: se due scrivono insieme e uno sovrascrive l'altro, il giro
/// successivo rimette quello che manca.
/// </summary>
public sealed class Sincronizzatore : IDisposable
{
    public const string NomeFile = "ContiInTasca-sincronizzato.cit";
    private const string KId = "sincro_id", KNome = "sincro_nome", KPwd = "sincro_pwd", KUltima = "sincro_ultima";
    private readonly CustodeArchivio _custode; private readonly IPiattaforma _p; private readonly IProtettoreChiave _prot; private readonly GestoreFile _gestore;
    private readonly SemaphoreSlim _turno = new(1, 1);
    private readonly TimeSpan _attesa;
    private CancellationTokenSource? _rinvio;
    private bool _daInviare;

    public Sincronizzatore(CustodeArchivio custode, IPiattaforma p, IProtettoreChiave prot, GestoreFile gestore) : this(custode, p, prot, gestore, TimeSpan.FromSeconds(8)) { }
    public Sincronizzatore(CustodeArchivio custode, IPiattaforma p, IProtettoreChiave prot, GestoreFile gestore, TimeSpan attesa)
    {
        (_custode, _p, _prot, _gestore, _attesa) = (custode, p, prot, gestore, attesa);
        _custode.Cambiato += DatiCambiati;
    }

    public event Action? Cambiato;
    public bool InCorso { get; private set; }
    public string? Errore { get; private set; }
    /// <summary>Il file c'è ma non si apre: password cambiata altrove o contenuto rovinato.</summary>
    public bool Illeggibile { get; private set; }
    public FileSincro? Collegato => _p.Leggi(KId) is { Length: > 0 } id ? new(id, _p.Leggi(KNome) ?? "file") : null;
    public DateTime? Ultima => long.TryParse(_p.Leggi(KUltima), out var t) ? new DateTime(t, DateTimeKind.Utc).ToLocalTime() : null;

    /// <summary>
    /// Crea il file o si collega a uno che esiste. Su un dispositivo ancora vuoto prende l'archivio dal file.
    /// False se si annulla la scelta.
    /// </summary>
    /// <param name="altroArchivio">Il file contiene un altro archivio: true per usarlo al posto dei dati di questo dispositivo.</param>
    public async Task<bool> CollegaAsync(bool nuovo, string password, Func<Task<bool>>? altroArchivio = null)
    {
        if (nuovo && Cifratura.ControllaPassword(password) is { } e) throw new InvalidOperationException(e);
        if (await _p.ScegliSincroAsync(nuovo, NomeFile) is not { } f) return false;
        await _turno.WaitAsync();
        try
        {
            var dati = await _p.LeggiSincroAsync(f.Id);
            if (dati.Length == 0)
            {
                if (!nuovo) throw new InvalidOperationException(_p.Computer ? $"In questa cartella non c'è ancora «{NomeFile}». Crealo prima sull'altro dispositivo, o aspetta che OneDrive finisca di scaricarlo." : "Il file è vuoto. Aspetta che l'altro dispositivo finisca di caricarlo, poi riprova.");
            }
            else
            {
                if (!Cifratura.IsFileProtetto(dati)) throw new InvalidOperationException("Questo non è un file di ContiInTasca (.cit).");
                var foto = await Task.Run(() => Cifratura.ApriFile(dati, password));
                if (_custode.Stato != StatoArchivio.Pronto) await _gestore.RipristinaAsync(dati, password);
                else if (foto.ArchivioID != await _custode.EseguiAsync(a => Task.FromResult(a.ArchivioID)))
                {
                    if (altroArchivio is null) throw new InvalidOperationException("Il file appartiene a un altro archivio.");
                    if (!await altroArchivio()) return false;
                    await _gestore.RipristinaAsync(dati, password);
                }
            }
            _p.Scrivi(KPwd, Convert.ToBase64String(_prot.Proteggi(Encoding.UTF8.GetBytes(password))));
            _p.Scrivi(KNome, f.Nome); _p.Scrivi(KUltima, ""); _p.Scrivi(KId, f.Id);
        }
        finally { _turno.Release(); }
        await SincronizzaAsync();
        if (Errore is { } x) throw new InvalidOperationException(x);
        return true;
    }

    public void Scollega()
    {
        _rinvio?.Cancel(); _daInviare = false;
        _p.Scrivi(KId, ""); _p.Scrivi(KPwd, ""); _p.Scrivi(KNome, ""); _p.Scrivi(KUltima, "");
        Errore = null; Illeggibile = false; Cambiato?.Invoke();
    }

    public Task AvviaAsync() => SincronizzaAsync();

    /// <summary>Quando si torna all'app: l'altro dispositivo può aver scritto nel frattempo.</summary>
    public void AlRitorno()
    {
        if (Collegato is not null && _custode.Stato == StatoArchivio.Pronto && (Ultima is not { } u || Math.Abs((DateTime.Now - u).TotalSeconds) > 45)) _ = SincronizzaAsync();
    }

    /// <summary>Uscendo si inviano subito le modifiche in attesa.</summary>
    public Task PrimaDiUscireAsync() => DaInviare ? SincronizzaAsync() : Task.CompletedTask;
    /// <summary>Anche un giro in corso conta: chiudendo a metà, le modifiche partirebbero solo alla prossima apertura.</summary>
    public bool DaInviare => (_daInviare || InCorso) && Collegato is not null;

    /// <summary>Invio in secondo piano (Android): l'app può essere stata chiusa, quindi si riapre l'archivio. True se è andato.</summary>
    public async Task<bool> InSecondoPianoAsync()
    {
        if (Collegato is null) return true;
        await _custode.CaricaAsync();
        await SincronizzaAsync();
        return Errore is null;
    }

    private void DatiCambiati()
    {
        if (Collegato is null) return;
        _daInviare = true;
        _rinvio?.Cancel();
        var c = _rinvio = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(_attesa, c.Token); } catch (OperationCanceledException) { return; }
            await SincronizzaAsync();
        });
    }

    public async Task SincronizzaAsync(bool riscrivi = false)
    {
        if (Collegato is null || _custode.Stato != StatoArchivio.Pronto) return;
        await _turno.WaitAsync();
        try
        {
            if (Collegato is not { } f) return;
            InCorso = true; Cambiato?.Invoke();
            _daInviare = false;
            var pwd = Encoding.UTF8.GetString(_prot.Apri(Convert.FromBase64String(_p.Leggi(KPwd)!)));
            var dati = riscrivi ? [] : await _p.LeggiSincroAsync(f.Id);
            string? nelFile = null;
            if (dati.Length > 0)
            {
                FotoArchivio foto;
                try { foto = await Task.Run(() => Cifratura.ApriFile(dati, pwd)); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Illeggibile = true;
                    throw new InvalidOperationException("Il file non si apre: è rovinato, o la password è stata cambiata su un altro dispositivo.");
                }
                nelFile = await Task.Run(foto.Impronta);   // prima dell'unione, che riusa gli stessi oggetti
                if (nelFile != await ImprontaAsync()) await _gestore.UnisciAsync(foto);
            }
            var (mia, bytes) = await _custode.EseguiAsync(a =>
            {
                var foto = a.Fotografa(); var i = foto.Impronta();
                return Task.FromResult((i, i == nelFile ? null : Cifratura.CifraFile(foto, pwd)));
            });
            if (bytes is not null) await _p.ScriviSincroAsync(f.Id, bytes);
            await Task.Run(() => CopiaDelGiorno(f.Id, bytes ?? dati));
            _p.Scrivi(KUltima, DateTime.UtcNow.Ticks.ToString());
            Errore = null; Illeggibile = false;
        }
        catch (Exception ex)
        {
            _daInviare = true;
            if (ex is InvalidOperationException) Errore = ex.Message;
            else { CrashLogger.Scrivi("Sincronizza", ex); Errore = "Sincronizzazione non riuscita."; }
        }
        finally { InCorso = false; _turno.Release(); Cambiato?.Invoke(); }
    }

    // ── Copie automatiche: una al giorno, per tornare indietro dopo un errore che la sincronizzazione ha già propagato. ──
    private const string Prefisso = "ContiInTasca-copia-";
    private const int Giorni = 14, Mesi = 12;

    public sealed record CopiaAutomatica(DateTime Giorno, string Percorso);

    public IReadOnlyList<CopiaAutomatica> Copie()
    {
        if (Collegato is not { } f) return [];
        try { return Elenco(_p.CartellaCopie(f.Id)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static List<CopiaAutomatica> Elenco(string cartella) => !Directory.Exists(cartella) ? [] :
        Directory.EnumerateFiles(cartella, Prefisso + "*.cit")
            .Select(p => (p, ok: DateTime.TryParseExact(Path.GetFileNameWithoutExtension(p)[Prefisso.Length..], "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var g), g))
            .Where(x => x.ok).Select(x => new CopiaAutomatica(x.g, x.p)).OrderByDescending(c => c.Giorno).ToList();

    private void CopiaDelGiorno(string id, byte[] dati)
    {
        try
        {
            var cartella = Directory.CreateDirectory(_p.CartellaCopie(id)).FullName;
            var file = Path.Combine(cartella, $"{Prefisso}{DateTime.Now:yyyy-MM-dd}.cit");
            if (File.Exists(file)) return;
            File.WriteAllBytes(file + ".tmp", dati); File.Move(file + ".tmp", file, true);
            // Restano le ultime due settimane e la prima copia di ogni mese dell'ultimo anno. Si toccano solo i file creati da qui.
            var tutte = Elenco(cartella);
            var tieni = tutte.Take(Giorni).Concat(tutte.GroupBy(c => (c.Giorno.Year, c.Giorno.Month)).Select(g => g.Last()).Take(Mesi)).ToHashSet();
            foreach (var c in tutte.Where(c => !tieni.Contains(c))) File.Delete(c.Percorso);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashLogger.Scrivi("Copia automatica", ex); }
    }

    public async Task RipristinaCopiaAsync(CopiaAutomatica c)
    {
        byte[] dati;
        try { dati = await File.ReadAllBytesAsync(c.Percorso); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new InvalidOperationException("Non riesco a leggere la copia. Riprova fra poco.", ex); }
        // Prima si riceve tutto dagli altri: una modifica ancora sconosciuta qui sopravviverebbe al ritorno indietro.
        await SincronizzaAsync();
        if (Errore is { } e) throw new InvalidOperationException("Prima di tornare indietro devo sincronizzare. " + e);
        await _gestore.RipristinaAsync(dati, Encoding.UTF8.GetString(_prot.Apri(Convert.FromBase64String(_p.Leggi(KPwd)!))));
        await SincronizzaAsync();
    }

    private Task<string> ImprontaAsync() => _custode.EseguiAsync(a => Task.FromResult(a.Fotografa().Impronta()));

    public void Dispose() { _custode.Cambiato -= DatiCambiati; _rinvio?.Cancel(); }
}
