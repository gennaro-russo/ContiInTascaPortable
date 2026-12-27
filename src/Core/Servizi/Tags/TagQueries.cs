
using ContiInTasca.Shared.Tags;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Tags;

/// <summary>
/// Query riusabili sui TAG (visibilità e caricamento per movimenti), condivise da
/// TagService, MovimentiService e AndamentoService senza dipendenze circolari.
/// </summary>
public static class TagQueries
{
    public const byte Personale = (byte)VisibilitaTag.Personale;
    public const byte Globale = (byte)VisibilitaTag.Globale;

    /// <summary>ID dei tag visibili all'utente: tutti i globali + i suoi personali.</summary>
    public static IEnumerable<int> IdVisibili(ContiInTascaDbContext db, int? utenteId)
    {
        var uid = utenteId ?? 0;
        return db.CntTag.Where(t => t.Visibilita == Globale || t.UtenteID == uid).Select(t => t.TagID);
    }

    /// <summary>Tag visibili all'utente per ciascuno dei movimenti indicati (ordinati per nome).</summary>
    public static async Task<Dictionary<int, List<TagBreveDto>>> PerMovimentiAsync(
        ContiInTascaDbContext db, IReadOnlyCollection<int> movimentiIds, int? utenteId, CancellationToken ct)
    {
        var res = new Dictionary<int, List<TagBreveDto>>();
        if (movimentiIds.Count == 0) return res;
        var uid = utenteId ?? 0;

        // A blocchi per non superare il limite di parametri SQL (2100).
        foreach (var blocco in movimentiIds.Distinct().Chunk(1000))
        {
            var righe = await (from mt in db.CntMovimentiTag.AsNoTracking()
                               join t in db.CntTag.AsNoTracking() on mt.TagID equals t.TagID
                               where blocco.Contains(mt.MovimentoID)
                                     && (t.Visibilita == Globale || t.UtenteID == uid)
                               select new { mt.MovimentoID, t.TagID, t.Tag, t.Colore, t.Visibilita })
                              .ToListAsync(ct);
            foreach (var r in righe)
            {
                if (!res.TryGetValue(r.MovimentoID, out var l)) res[r.MovimentoID] = l = new();
                l.Add(new TagBreveDto(r.TagID, r.Tag, r.Colore, (VisibilitaTag)r.Visibilita));
            }
        }
        foreach (var l in res.Values) l.Sort((a, b) => string.Compare(a.Tag, b.Tag, StringComparison.CurrentCultureIgnoreCase));
        return res;
    }
}
