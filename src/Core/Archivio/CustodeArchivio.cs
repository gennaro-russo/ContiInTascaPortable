using System.Security.Cryptography;

namespace ContiInTasca.Archivio;

/// <summary>Cifra la chiave dell'archivio con una chiave che non lascia mai il telefono (Android Keystore).</summary>
public interface IProtettoreChiave
{
    byte[] Proteggi(byte[] chiave);
    byte[] Apri(byte[] protetta);
}

public enum StatoArchivio { Assente, Pronto, Illeggibile }

/// <summary>Legge e scrive l'unico file dell'app. Le operazioni passano una alla volta.</summary>
public sealed class CustodeArchivio
{
    private readonly string _file, _fileChiave;
    private readonly IProtettoreChiave _protettore;
    private readonly SemaphoreSlim _turno = new(1, 1);
    private byte[]? _chiave;
    private ArchivioDati? _dati;

    public StatoArchivio Stato { get; private set; } = StatoArchivio.Assente;
    public string? Errore { get; private set; }
    /// <summary>Cambiano i dati (operazione, unione, ripristino).</summary>
    public event Action? Cambiato;

    public CustodeArchivio(string cartella, IProtettoreChiave protettore)
    {
        Directory.CreateDirectory(cartella);
        _file = Path.Combine(cartella, "archivio.dat");
        _fileChiave = Path.Combine(cartella, "archivio.key");
        _protettore = protettore;
    }

    public Task CaricaAsync() => Task.Run(async () =>
    {
        await _turno.WaitAsync();
        try
        {
            if (Stato == StatoArchivio.Pronto) return;
            bool c = File.Exists(_file) || File.Exists(_file + ".prec"), k = File.Exists(_fileChiave);
            if (!c && !k) { Stato = StatoArchivio.Assente; return; }
            try
            {
                if (!c && k) { Stato = StatoArchivio.Assente; return; }
                _chiave = _protettore.Apri(File.ReadAllBytes(_fileChiave));
                try { _dati = ArchivioDati.Da(Cifratura.ApriLocale(File.ReadAllBytes(_file), _chiave)); }
                catch (Exception) when (File.Exists(_file + ".prec"))
                {
                    // File principale rovinato (es. batteria scarica durante la scrittura): si usa la copia precedente.
                    _dati = ArchivioDati.Da(Cifratura.ApriLocale(File.ReadAllBytes(_file + ".prec"), _chiave));
                    Errore = "Il file principale era danneggiato: è stata recuperata la copia precedente. Controlla gli ultimi movimenti.";
                }
                Stato = StatoArchivio.Pronto;
            }
            catch (Exception ex)
            {
                // Mai ripartire da un archivio vuoto di nascosto: si avvisa e si propone il backup.
                Stato = StatoArchivio.Illeggibile;
                Errore = ex.GetBaseException().Message;
            }
        }
        finally { _turno.Release(); }
    });

    /// <summary>Sostituisce tutto l'archivio (nuovo, ripristino, importazione dal server).</summary>
    public Task SostituisciAsync(Func<ArchivioDati> crea) => Task.Run(async () =>
    {
        await _turno.WaitAsync();
        try
        {
            var nuovo = crea();
            // Il vecchio file resta da parte con la sua chiave finché il nuovo non è scritto.
            var suffisso = Stato == StatoArchivio.Illeggibile ? ".illeggibile" : ".sostituito";
            if (File.Exists(_file)) File.Copy(_file, _file + suffisso, true);
            if (File.Exists(_fileChiave)) File.Copy(_fileChiave, _fileChiave + suffisso, true);
            if (Stato != StatoArchivio.Pronto || _chiave is null)
            {
                var k = RandomNumberGenerator.GetBytes(32);
                ScriviFile(_fileChiave, _protettore.Proteggi(k));
                _chiave = k;
                if (File.Exists(_file + ".prec")) File.Delete(_file + ".prec");
                if (File.Exists(_file)) File.Delete(_file);
            }
            Scrivi(nuovo);
            _dati = nuovo; Stato = StatoArchivio.Pronto; Errore = null;
        }
        finally { _turno.Release(); }
        Cambiato?.Invoke();
    });

    /// <summary>
    /// Esegue un'operazione fuori dal thread dell'interfaccia. Se ha modificato i dati, scrive il file prima
    /// di restituire il risultato: quando l'app dice «salvato», è salvato.
    /// </summary>
    public Task<R> EseguiAsync<R>(Func<ArchivioDati, Task<R>> op) => Task.Run(async () =>
    {
        bool cambiato = false;
        await _turno.WaitAsync();
        try
        {
            if (_dati is null) throw new InvalidOperationException("Archivio non aperto.");
            try { return await op(_dati); }
            finally
            {
                if (_dati.DaSalvare) { ScriviOAnnulla(); cambiato = true; }
            }
        }
        finally
        {
            _turno.Release();
            if (cambiato) Cambiato?.Invoke();
        }
    });

    /// <summary>Se il file non si riesce a scrivere, la memoria torna com'è sul disco: riprovando non nascono doppioni.</summary>
    private void ScriviOAnnulla()
    {
        try { Scrivi(_dati!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dati = ArchivioDati.Da(Cifratura.ApriLocale(File.ReadAllBytes(_file), _chiave!));
            throw new InvalidOperationException("Non riesco a salvare: forse lo spazio sul telefono è finito. La modifica non è stata registrata.", ex);
        }
    }

    private void Scrivi(ArchivioDati d)
    {
        var bytes = Cifratura.CifraLocale(d.Fotografa(), _chiave!);
        if (File.Exists(_file)) File.Copy(_file, _file + ".prec", true);
        ScriviFile(_file, bytes);
        d.DaSalvare = false;
    }

    /// <summary>Scrittura sicura: file temporaneo, svuotamento su disco, sostituzione.</summary>
    private static void ScriviFile(string percorso, byte[] dati)
    {
        var tmp = percorso + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(dati);
            fs.Flush(true);
        }
        File.Move(tmp, percorso, true);
    }
}
