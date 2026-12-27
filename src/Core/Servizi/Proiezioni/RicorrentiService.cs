
using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Tags;
using ContiInTasca.Shared.Proiezioni;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Proiezioni;

public interface IRicorrentiService
{
    Task<IReadOnlyList<SpesaRicorrenteDto>> ListaAsync(int utenteId, int? scope, CancellationToken ct = default);
    Task<int> SalvaAsync(SalvaSpesaRicorrenteRequest req, int utenteId, int? scope, CancellationToken ct = default);
    Task<int> CambiaStatoAsync(CambiaStatoRicorrentiRequest req, int utenteId, CancellationToken ct = default);
    Task EliminaAsync(int id, int utenteId, CancellationToken ct = default);
    /// <summary>Analizza lo storico e crea/aggiorna le PROPOSTE di ricorrenti.</summary>
    Task<EsitoRilevamentoDto> RilevaAsync(int utenteId, int? scope, CancellationToken ct = default);
}

/// <summary>
/// Spese/entrate ricorrenti: rilevamento automatico dallo storico + conferma dell'utente.
/// Una ricorrente "copre" i movimenti dello stesso conto, con lo stesso segno, il cui testo
/// contiene la ParolaChiave (o, senza parola chiave, stessa categoria e importo ±15%).
/// </summary>
public sealed class RicorrentiService : IRicorrentiService
{
    /// <summary>Finestra di analisi dello storico per il rilevamento.</summary>
    public const int MesiAnalisi = 18;
    private const decimal TolleranzaImporto = 0.15m;

    private readonly ContiInTascaDbContext _db;
    public RicorrentiService(ContiInTascaDbContext db) => _db = db;

    // ---------------------------------------------------------------- utilità condivise

    /// <summary>Movimento in forma compatta per le analisi in memoria.</summary>
    public sealed record MovAnalisi(int MovimentoID, int ContoID, int? CategoriaID, DateTime Data, decimal Importo,
                                    bool Giroconto, string Testo, string Chiave);

    public static async Task<List<MovAnalisi>> CaricaMovimentiAsync(ContiInTascaDbContext db, int? scope,
        IReadOnlyCollection<int>? conti, DateTime da, CancellationToken ct)
    {
        var q = db.CntMovimenti.AsNoTracking().Where(m => m.DataMovimento >= da);
        var cs = Common.ScopeQueries.ContiVisibili(db, scope);
        if (cs != null) q = q.Where(m => cs.Contains(m.ContoID));
        if (conti is { Count: > 0 }) q = q.Where(m => conti.Contains(m.ContoID));
        var righe = await q.Select(m => new { m.MovimentoID, m.ContoID, m.CategoriaID, m.DataMovimento, m.Importo,
                                              m.GirocontoID, m.Movimento, m.Note, m.Descrizione })
                           .ToListAsync(ct);
        return righe.Select(m => new MovAnalisi(m.MovimentoID, m.ContoID, m.CategoriaID, m.DataMovimento.Date, m.Importo,
                m.GirocontoID != null,
                TestoMovimento.NormalizzaMovimento(m.Movimento, m.Note, m.Descrizione),
                TestoMovimento.Chiave(m.Movimento, m.Note, m.Descrizione)))
            .ToList();
    }

    /// <summary>True se il movimento è un'occorrenza della ricorrente.</summary>
    public static bool Copre(CntSpeseRicorrenti r, MovAnalisi m)
    {
        if (m.ContoID != r.ContoID || Math.Sign(m.Importo) != Math.Sign(r.ImportoPrevisto)) return false;
        if (!string.IsNullOrWhiteSpace(r.ParolaChiave)) return TestoMovimento.Contiene(m.Testo, r.ParolaChiave);
        if (r.CategoriaID is null || m.CategoriaID != r.CategoriaID) return false;
        var rif = Math.Abs(r.ImportoPrevisto);
        return rif > 0 && Math.Abs(Math.Abs(m.Importo) - rif) <= rif * TolleranzaImporto;
    }

    /// <summary>Prossima scadenza (>= oggi) secondo DataInizio/Frequenza/GiornoMese.</summary>
    public static DateTime? ProssimaScadenza(CntSpeseRicorrenti r, DateTime oggi)
    {
        var d = PrimaOccorrenzaDalMese(r, new DateTime(oggi.Year, oggi.Month, 1));
        for (int guard = 0; d is not null && guard < 40; guard++)
        {
            if (r.DataFine is { } fine && d > fine) return null;
            if (d >= oggi.Date) return d;
            d = Occorrenza(r, d.Value.AddMonths(r.Frequenza));
        }
        return null;
    }

    /// <summary>Data dell'occorrenza nel mese di <paramref name="mese"/> (giorno limitato alla fine mese).</summary>
    public static DateTime Occorrenza(CntSpeseRicorrenti r, DateTime mese)
    {
        int giorno = r.GiornoMese ?? r.DataInizio.Day;
        return new DateTime(mese.Year, mese.Month, Math.Min(giorno, DateTime.DaysInMonth(mese.Year, mese.Month)));
    }

    /// <summary>
    /// True se la ricorrente scade nel mese indicato: mese allineato con DataInizio e frequenza, e
    /// occorrenza (giorno) compresa fra DataInizio e DataFine — nei mesi di confine conta il giorno.
    /// </summary>
    public static bool ScadeNelMese(CntSpeseRicorrenti r, DateTime mese)
    {
        var inizio = new DateTime(r.DataInizio.Year, r.DataInizio.Month, 1);
        if (mese < inizio) return false;
        if (r.DataFine is { } fine && mese > new DateTime(fine.Year, fine.Month, 1)) return false;
        int diff = (mese.Year - inizio.Year) * 12 + mese.Month - inizio.Month;
        if (diff % Math.Max((byte)1, r.Frequenza) != 0) return false;
        var occ = Occorrenza(r, mese);
        return occ >= r.DataInizio.Date && (r.DataFine is not { } f || occ <= f.Date);
    }

    private static DateTime? PrimaOccorrenzaDalMese(CntSpeseRicorrenti r, DateTime mese)
    {
        for (int i = 0; i < 13; i++)
        {
            var m = mese.AddMonths(i);
            if (ScadeNelMese(r, m)) return Occorrenza(r, m);
        }
        return null;
    }

    // ---------------------------------------------------------------- CRUD

    public async Task<IReadOnlyList<SpesaRicorrenteDto>> ListaAsync(int utenteId, int? scope, CancellationToken ct = default)
    {
        var righe = await _db.CntSpeseRicorrenti.AsNoTracking().Where(r => r.UtenteID == utenteId).ToListAsync(ct);
        if (righe.Count == 0) return Array.Empty<SpesaRicorrenteDto>();

        var conti = await _db.CntConti.AsNoTracking().ToDictionaryAsync(c => c.ContoID, c => c.Conto, ct);
        var categorie = await _db.CntCategorie.AsNoTracking().ToDictionaryAsync(c => c.CategoriaID, c => c.Categoria, ct);
        var oggi = DateTime.Today;
        var movs = await CaricaMovimentiAsync(_db, scope, righe.Select(r => r.ContoID).Distinct().ToList(),
            oggi.AddMonths(-MesiAnalisi), ct);

        return righe
            .Select(r =>
            {
                var occ = movs.Where(m => Copre(r, m)).ToList();
                return new SpesaRicorrenteDto(
                    r.SpesaRicorrenteID, r.Descrizione, r.ContoID, conti.GetValueOrDefault(r.ContoID) ?? "?",
                    r.CategoriaID, r.CategoriaID is { } c ? categorie.GetValueOrDefault(c) : null,
                    r.ParolaChiave, r.ImportoPrevisto, r.Frequenza, r.GiornoMese, r.DataInizio, r.DataFine,
                    (StatoRicorrente)r.Stato, occ.Count, occ.Count > 0 ? occ.Max(m => m.Data) : null,
                    ProssimaScadenza(r, oggi), Math.Round(r.ImportoPrevisto / Math.Max((byte)1, r.Frequenza), 2));
            })
            .OrderBy(r => r.Stato).ThenBy(r => r.ImportoMensile)
            .ToList();
    }

    public async Task<int> SalvaAsync(SalvaSpesaRicorrenteRequest req, int utenteId, int? scope, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Descrizione)) throw new InvalidOperationException("Descrizione obbligatoria.");
        if (req.ImportoPrevisto == 0) throw new InvalidOperationException("L'importo non può essere zero.");
        if (req.Frequenza is not (1 or 2 or 3 or 6 or 12)) throw new InvalidOperationException("Frequenza non valida (1, 2, 3, 6 o 12 mesi).");
        if (req.GiornoMese is { } g && (g < 1 || g > 31)) throw new InvalidOperationException("Giorno del mese non valido.");
        if (req.DataFine is { } f && f < req.DataInizio) throw new InvalidOperationException("La data fine precede la data inizio.");
        VerificaStato(req.Stato);
        var cs = Common.ScopeQueries.ContiVisibili(_db, scope);
        var contoOk = cs is null
            ? await _db.CntConti.AnyAsync(c => c.ContoID == req.ContoID, ct)
            : await cs.AnyAsync(id => id == req.ContoID, ct);
        if (!contoOk) throw new InvalidOperationException("Conto non trovato o non visibile.");
        if (req.CategoriaID is { } cid && !await _db.CntCategorie.AnyAsync(c => c.CategoriaID == cid, ct))
            throw new InvalidOperationException("Categoria non trovata.");

        CntSpeseRicorrenti r;
        if (req.SpesaRicorrenteID is { } id && id > 0)
        {
            r = await _db.CntSpeseRicorrenti.FirstOrDefaultAsync(x => x.SpesaRicorrenteID == id && x.UtenteID == utenteId, ct)
                ?? throw new InvalidOperationException("Ricorrente non trovata.");
        }
        else
        {
            r = new CntSpeseRicorrenti { UtenteID = utenteId };
            _db.CntSpeseRicorrenti.Add(r);
        }
        r.Descrizione = req.Descrizione.Trim();
        r.ContoID = req.ContoID;
        r.CategoriaID = req.CategoriaID;
        var kw = TestoMovimento.Normalizza(req.ParolaChiave);
        r.ParolaChiave = kw.Length == 0 ? null : kw;
        r.ImportoPrevisto = req.ImportoPrevisto;
        r.Frequenza = req.Frequenza;
        r.GiornoMese = req.GiornoMese;
        r.DataInizio = req.DataInizio.Date;
        r.DataFine = req.DataFine?.Date;
        r.Stato = (byte)req.Stato;
        await _db.SaveChangesAsync(ct);
        return r.SpesaRicorrenteID;
    }

    /// <summary>Lo stato deve essere uno dei valori ammessi dal CHECK su CntSpeseRicorrenti.Stato.</summary>
    private static void VerificaStato(StatoRicorrente stato)
    {
        if (!Enum.IsDefined(stato)) throw new InvalidOperationException("Stato non valido.");
    }

    public async Task<int> CambiaStatoAsync(CambiaStatoRicorrentiRequest req, int utenteId, CancellationToken ct = default)
    {
        VerificaStato(req.Stato);
        var ids = req.IDs?.Distinct().ToList() ?? new();
        var righe = await _db.CntSpeseRicorrenti.Where(r => ids.Contains(r.SpesaRicorrenteID) && r.UtenteID == utenteId).ToListAsync(ct);
        foreach (var r in righe) r.Stato = (byte)req.Stato;
        await _db.SaveChangesAsync(ct);
        return righe.Count;
    }

    public async Task EliminaAsync(int id, int utenteId, CancellationToken ct = default)
    {
        var r = await _db.CntSpeseRicorrenti.FirstOrDefaultAsync(x => x.SpesaRicorrenteID == id && x.UtenteID == utenteId, ct);
        if (r is null) return;
        _db.CntSpeseRicorrenti.Remove(r);
        await _db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- rilevamento

    /// <summary>Frequenza (mesi) dall'intervallo mediano in giorni; null se non riconducibile.</summary>
    private static byte? FrequenzaDaGiorni(double giorni) => giorni switch
    {
        >= 25 and <= 36 => 1,
        >= 54 and <= 68 => 2,
        >= 83 and <= 100 => 3,
        >= 165 and <= 200 => 6,
        >= 340 and <= 390 => 12,
        _ => null
    };

    private static T Mediana<T>(IEnumerable<T> valori) where T : IComparable<T>
    {
        var l = valori.OrderBy(x => x).ToList();
        return l[l.Count / 2];
    }

    private sealed record Candidata(int ContoID, int? CategoriaID, string Chiave, decimal Importo, byte Frequenza,
                                    byte GiornoMese, DateTime Primo, DateTime Ultimo, int N, IReadOnlyList<MovAnalisi> Occorrenze);

    public async Task<EsitoRilevamentoDto> RilevaAsync(int utenteId, int? scope, CancellationToken ct = default)
    {
        var oggi = DateTime.Today;
        var movs = (await CaricaMovimentiAsync(_db, scope, null, oggi.AddMonths(-MesiAnalisi), ct))
            .Where(m => !m.Giroconto && m.Chiave.Length > 0)
            .ToList();

        var candidate = new List<Candidata>();
        foreach (var g in movs.GroupBy(m => (m.ContoID, Segno: Math.Sign(m.Importo), m.Chiave)))
        {
            // Cluster per importo simile (±15% o 2 €): separa p.es. due abbonamenti dallo stesso merchant.
            var restanti = g.OrderBy(m => Math.Abs(m.Importo)).ToList();
            while (restanti.Count >= 2)
            {
                var rif = Math.Abs(restanti[restanti.Count / 2].Importo);
                var toll = Math.Max(rif * TolleranzaImporto, 2m);
                var cluster = restanti.Where(m => Math.Abs(Math.Abs(m.Importo) - rif) <= toll).OrderBy(m => m.Data).ToList();
                restanti = restanti.Except(cluster).ToList();
                if (cluster.Count < 2) { if (cluster.Count == 0) break; continue; }

                // Una occorrenza per data (eventuali doppioni nello stesso giorno contano una volta).
                var date = cluster.Select(m => m.Data).Distinct().OrderBy(d => d).ToList();
                if (date.Count < 2) continue;
                var intervalli = date.Zip(date.Skip(1), (a, b) => (b - a).TotalDays).ToList();
                var med = Mediana(intervalli);
                if (FrequenzaDaGiorni(med) is not { } freq) continue;
                if (date.Count < (freq >= 6 ? 2 : 3)) continue;
                // Regolarità: almeno il 70% degli intervalli entro ±25% della mediana.
                var regolari = intervalli.Count(i => Math.Abs(i - med) <= med * 0.25);
                if (regolari < Math.Ceiling(intervalli.Count * 0.7)) continue;
                // Ancora attiva: ultima occorrenza entro 1,5 periodi da oggi.
                if ((oggi - date[^1]).TotalDays > med * 1.5 + 5) continue;

                var ultimi = cluster.OrderByDescending(m => m.Data).Take(3).Select(m => m.Importo).ToList();
                var categoria = cluster.Where(m => m.CategoriaID != null).GroupBy(m => m.CategoriaID)
                    .OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault();
                candidate.Add(new Candidata(g.Key.ContoID, categoria, g.Key.Chiave, Mediana(ultimi), freq,
                    (byte)Mediana(cluster.Select(m => m.Data.Day)), date[0], date[^1], date.Count, cluster));
            }
        }

        // Riconciliazione con quanto già salvato: le Confermate/Ignorate non si toccano; le Proposte si aggiornano;
        // le Proposte non più rilevate si eliminano.
        var esistenti = await _db.CntSpeseRicorrenti.Where(r => r.UtenteID == utenteId).ToListAsync(ct);
        var categorie = await _db.CntCategorie.AsNoTracking().ToDictionaryAsync(c => c.CategoriaID, c => c.Categoria, ct);
        int nuove = 0, aggiornate = 0;
        var toccate = new HashSet<int>();
        var nuoveEntita = new List<CntSpeseRicorrenti>();

        foreach (var c in candidate)
        {
            // 1) Stessa chiave e importo simile.
            var match = esistenti.FirstOrDefault(r => r.ContoID == c.ContoID
                && Math.Sign(r.ImportoPrevisto) == Math.Sign(c.Importo)
                && string.Equals(TestoMovimento.Normalizza(r.ParolaChiave), c.Chiave, StringComparison.Ordinal)
                && Math.Abs(Math.Abs(r.ImportoPrevisto) - Math.Abs(c.Importo)) <= Math.Max(Math.Abs(c.Importo) * TolleranzaImporto, 2m));
            // 2) Una ricorrente già salvata che "copre" la maggior parte delle occorrenze rilevate: stesso
            //    abbonamento con prezzo cambiato o parola chiave modificata dall'utente → non riproporla.
            match ??= esistenti
                .Where(r => !toccate.Contains(r.SpesaRicorrenteID) && !nuoveEntita.Contains(r))
                .Select(r => (r, Coperte: c.Occorrenze.Count(m => Copre(r, m))))
                .Where(x => x.Coperte * 2 > c.Occorrenze.Count)
                .OrderByDescending(x => x.Coperte)
                .Select(x => x.r)
                .FirstOrDefault();
            if (match is not null)
            {
                toccate.Add(match.SpesaRicorrenteID);
                if (match.Stato == (byte)StatoRicorrente.Proposta)
                {
                    match.ImportoPrevisto = c.Importo;
                    match.Frequenza = c.Frequenza;
                    match.GiornoMese = c.GiornoMese;
                    match.CategoriaID ??= c.CategoriaID;
                    aggiornate++;
                }
                continue;
            }
            var nomeCat = c.CategoriaID is { } cid ? categorie.GetValueOrDefault(cid) : null;
            var descr = System.Globalization.CultureInfo.GetCultureInfo("it-IT").TextInfo.ToTitleCase(c.Chiave.ToLowerInvariant());
            var e = new CntSpeseRicorrenti
            {
                UtenteID = utenteId,
                Descrizione = nomeCat is null ? descr : $"{descr} ({nomeCat})",
                ContoID = c.ContoID,
                CategoriaID = c.CategoriaID,
                ParolaChiave = c.Chiave,
                ImportoPrevisto = c.Importo,
                Frequenza = c.Frequenza,
                GiornoMese = c.GiornoMese,
                DataInizio = c.Primo,
                Stato = (byte)StatoRicorrente.Proposta
            };
            if (e.Descrizione.Length > 200) e.Descrizione = e.Descrizione[..200];
            nuoveEntita.Add(e);
            esistenti.Add(e); // evita doppioni nella stessa esecuzione
            nuove++;
        }
        _db.CntSpeseRicorrenti.AddRange(nuoveEntita);

        var obsolete = esistenti.Where(r => !nuoveEntita.Contains(r) && r.Stato == (byte)StatoRicorrente.Proposta
                                            && !toccate.Contains(r.SpesaRicorrenteID)).ToList();
        _db.CntSpeseRicorrenti.RemoveRange(obsolete);
        await _db.SaveChangesAsync(ct);
        return new EsitoRilevamentoDto(nuove, aggiornate, obsolete.Count);
    }
}
