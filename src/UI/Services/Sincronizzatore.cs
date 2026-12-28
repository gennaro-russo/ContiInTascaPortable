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
    public async Task<bool> CollegaAsync(bool nuovo, string password)
    {
        if (nuovo && Cifratura.ControllaPassword(password) is { } e) throw new InvalidOperationException(e);
        if (await _p.ScegliSincroAsync(nuovo, "ContiInTasca-sincronizzato.cit") is not { } f) return false;
        await _turno.WaitAsync();
        try
        {
            var dati = await _p.LeggiSincroAsync(f.Id);
            if (dati.Length == 0)
            {
                if (!nuovo) throw new InvalidOperationException("Il file è vuoto. Aspetta che l'altro dispositivo finisca di caricarlo, poi riprova.");
            }
            else
            {
                if (!Cifratura.IsFileProtetto(dati)) throw new InvalidOperationException("Questo non è un file di ContiInTasca (.cit).");
                var foto = await Task.Run(() => Cifratura.ApriFile(dati, password));
                if (_custode.Stato != StatoArchivio.Pronto) await _gestore.RipristinaAsync(dati, password);
                else if (foto.ArchivioID != await _custode.EseguiAsync(a => Task.FromResult(a.ArchivioID)))
                    throw new InvalidOperationException($"Il file appartiene a un altro archivio. Se vuoi usare i dati del file al posto di quelli di questo {_p.Nome}, scegli «Ripristina un backup», poi ricollegalo.");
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
    public Task PrimaDiUscireAsync() => _daInviare ? SincronizzaAsync() : Task.CompletedTask;
    public bool DaInviare => _daInviare && Collegato is not null;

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

    private Task<string> ImprontaAsync() => _custode.EseguiAsync(a => Task.FromResult(a.Fotografa().Impronta()));

    public void Dispose() { _custode.Cambiato -= DatiCambiati; _rinvio?.Cancel(); }
}
