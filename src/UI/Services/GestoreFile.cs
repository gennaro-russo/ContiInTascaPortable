using ContiInTasca.Archivio;

namespace ContiInTasca.App.Services;

/// <summary>Backup, scambio con l'altro telefono, ripristino e importazione dal server.</summary>
public sealed class GestoreFile(CustodeArchivio custode, IPiattaforma piattaforma)
{
    private const string KUltimo = "ultimo_backup";

    public DateTime? UltimoBackup => long.TryParse(piattaforma.Leggi(KUltimo), out var t) ? new DateTime(t, DateTimeKind.Utc).ToLocalTime() : null;

    /// <summary>Crea il file cifrato con la password e apre la condivisione. Contiene tutto l'archivio.</summary>
    public async Task<bool> EsportaAsync(string password)
    {
        var bytes = await custode.EseguiAsync(a => Task.FromResult(Cifratura.CifraFile(a.Fotografa(), password)));
        // Prova di lettura: un backup che non si riapre è peggio di nessun backup.
        await Task.Run(() => Cifratura.ApriFile(bytes, password));
        return await piattaforma.CondividiAsync($"ContiInTasca-{DateTime.Now:yyyy-MM-dd-HHmm}.cit", bytes, "Salva o invia il file di ContiInTasca");
    }

    /// <summary>Android non dice se il file è stato salvato davvero: lo conferma chi usa l'app.</summary>
    public void SegnaBackup() => piattaforma.Scrivi(KUltimo, DateTime.UtcNow.Ticks.ToString());

    public async Task<EsitoUnione> UnisciAsync(byte[] file, string password)
    {
        var foto = await Task.Run(() => Cifratura.ApriFile(file, password));
        return await UnisciAsync(foto);
    }

    public Task<EsitoUnione> UnisciAsync(FotoArchivio foto) => custode.EseguiAsync(async a =>
        {
            // Si lavora su una copia: se qualcosa va storto l'archivio resta com'era.
            Copia(a.Fotografa(), ArchivioDati.Da).Unisci(Copia(foto, f => f));
            return await Task.FromResult(a.Unisci(foto));
        });

    private static R Copia<R>(FotoArchivio f, Func<FotoArchivio, R> crea)
    {
        var k = new byte[32];
        return crea(Cifratura.ApriLocale(Cifratura.CifraLocale(f, k), k));
    }

    /// <summary>
    /// Riporta i dati a quelli del file. Se è una copia di questo stesso archivio ritorna true: le differenze valgono
    /// come modifiche nuove e arrivano anche agli altri dispositivi. Altrimenti sostituisce tutto l'archivio.
    /// </summary>
    public async Task<bool> RipristinaAsync(byte[] file, string password)
    {
        var foto = await Task.Run(() => Cifratura.ApriFile(file, password));
        if (custode.Stato == StatoArchivio.Pronto && await custode.EseguiAsync(a =>
            {
                if (a.ArchivioID != foto.ArchivioID) return Task.FromResult(false);
                a.TornaA(foto); return Task.FromResult(true);
            })) return true;
        await custode.SostituisciAsync(() =>
        {
            var a = ArchivioDati.Da(foto);
            a.Partecipa();   // numero nuovo: gli ID non si scontrano con quelli del telefono di provenienza
            return a;
        });
        return false;
    }

    public async Task<(int Conti, int Movimenti, int Categorie)> ImportaServerAsync(byte[] json)
    {
        var dati = await Task.Run(() => DatiServer.Leggi(json));
        await custode.SostituisciAsync(dati.Converti);
        return await custode.EseguiAsync(a => Task.FromResult((a.Conti.Vive().Count(), a.Movimenti.Vive().Count(), a.Categorie.Vive().Count())));
    }

    public Task NuovoAsync() => custode.SostituisciAsync(ArchivioDati.Nuovo);
}
