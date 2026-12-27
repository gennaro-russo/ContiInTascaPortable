using System.Text.RegularExpressions;

using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Common;
using ContiInTasca.Service.Tags;
using ContiInTasca.Shared.Regole;
using ContiInTasca.Shared.Tags;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Regole;

public interface IRegoleCategorizzazioneService
{
    Task<IReadOnlyList<RegolaCategorizzazioneDto>> ListaAsync(CancellationToken ct = default);
    Task<int> SalvaAsync(SalvaRegolaRequest req, int? utenteCorrenteId, CancellationToken ct = default);
    Task EliminaAsync(int regolaId, CancellationToken ct = default);
    /// <summary>
    /// Applica le regole attive: la categoria va ai movimenti SENZA categoria (prima regola per priorità);
    /// i tag di una regola vanno a TUTTI i movimenti che la soddisfano. Un tag PERSONALE viene assegnato
    /// solo ai movimenti dei conti del suo proprietario. Ritorna quanti movimenti aggiornati.
    /// </summary>
    Task<int> ApplicaAsync(int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>
    /// Come <see cref="ApplicaAsync"/>, ma limitata al periodo dei movimenti indicati (es. appena importati):
    /// elabora i movimenti dello scope entro ±7 giorni da quelle date, così vengono collegate anche le
    /// "gambe" già presenti di bonifici/giroconti, senza rielaborare tutto lo storico.
    /// </summary>
    Task<int> ApplicaAiMovimentiAsync(int? scopeUtenteId, IReadOnlyCollection<int> movimentiIds, CancellationToken ct = default);
    /// <summary>Anteprima: movimenti che la regola aggiornerebbe (categoria e/o tag mancanti).</summary>
    Task<IReadOnlyList<MovimentoRegolaDto>> AnteprimaAsync(int regolaId, int? scopeUtenteId, CancellationToken ct = default);
}

public sealed class RegoleCategorizzazioneService : IRegoleCategorizzazioneService
{
    private readonly ContiInTascaDbContext _db;
    public RegoleCategorizzazioneService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<RegolaCategorizzazioneDto>> ListaAsync(CancellationToken ct = default)
    {
        var q = from r in _db.CntRegoleCategorizzazione.AsNoTracking()
                join cat in _db.CntCategorie on r.CategoriaID equals cat.CategoriaID into catj
                from cat in catj.DefaultIfEmpty()
                join cp in _db.CntConti on r.ContoPartenzaID equals cp.ContoID into cpj
                from cp in cpj.DefaultIfEmpty()
                join ca in _db.CntConti on r.ContoArrivoID equals ca.ContoID into caj
                from ca in caj.DefaultIfEmpty()
                orderby r.Priorita, r.RegolaID
                select new RegolaCategorizzazioneDto(
                    r.RegolaID, r.Descrizione,
                    r.ContoPartenzaID, cp != null ? cp.Conto : null,
                    r.ContoArrivoID, ca != null ? ca.Conto : null,
                    r.IbanArrivo, (DirezioneRegola)r.Direzione,
                    r.NoteLike, r.CategoriaID, cat != null ? cat.Categoria : null,
                    r.Priorita, r.Attivo, null);
        var regole = await q.ToListAsync(ct);

        var tagRegole = await (from rt in _db.CntRegoleCategorizzazioneTag.AsNoTracking()
                               join t in _db.CntTag.AsNoTracking() on rt.TagID equals t.TagID
                               select new { rt.RegolaID, t.TagID, t.Tag, t.Colore, t.Visibilita })
                              .ToListAsync(ct);
        var perRegola = tagRegole.GroupBy(x => x.RegolaID)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<TagBreveDto>)g
                .OrderBy(x => x.Tag)
                .Select(x => new TagBreveDto(x.TagID, x.Tag, x.Colore, (VisibilitaTag)x.Visibilita)).ToList());
        return regole.Select(r => perRegola.TryGetValue(r.RegolaID, out var t) ? r with { Tags = t } : r).ToList();
    }

    public async Task<int> SalvaAsync(SalvaRegolaRequest req, int? utenteCorrenteId, CancellationToken ct = default)
    {
        var tagIds = (req.TagIDs ?? Array.Empty<int>()).Distinct().ToList();
        if (tagIds.Count > 0)
            tagIds = await TagQueries.IdVisibili(_db, utenteCorrenteId).Where(id => tagIds.Contains(id)).ToListAsync(ct);
        int? categoriaId = req.CategoriaID is > 0 ? req.CategoriaID : null;
        if (categoriaId is null && tagIds.Count == 0)
            throw new InvalidOperationException("Indica una categoria e/o almeno un tag da assegnare.");
        if (categoriaId is { } cid && !await _db.CntCategorie.AnyAsync(c => c.CategoriaID == cid, ct))
            throw new InvalidOperationException("Categoria non trovata.");

        CntRegoleCategorizzazione r;
        if (req.RegolaID is { } id && id > 0)
        {
            r = await _db.CntRegoleCategorizzazione.FirstOrDefaultAsync(x => x.RegolaID == id, ct)
                ?? throw new InvalidOperationException("Regola non trovata.");
        }
        else
        {
            r = new CntRegoleCategorizzazione();
            _db.CntRegoleCategorizzazione.Add(r);
        }

        r.Descrizione = string.IsNullOrWhiteSpace(req.Descrizione) ? null : req.Descrizione.Trim();
        r.ContoPartenzaID = req.ContoPartenzaID;
        r.ContoArrivoID = req.ContoArrivoID;
        r.IbanArrivo = string.IsNullOrWhiteSpace(req.IbanArrivo) ? null : req.IbanArrivo.Trim();
        r.Direzione = (byte)req.Direzione;
        r.NoteLike = string.IsNullOrWhiteSpace(req.NoteLike) ? null : req.NoteLike.Trim();
        r.CategoriaID = categoriaId;
        r.Priorita = req.Priorita;
        r.Attivo = req.Attivo;
        await _db.SaveChangesAsync(ct);

        // Allinea i tag della regola.
        var attuali = await _db.CntRegoleCategorizzazioneTag.Where(x => x.RegolaID == r.RegolaID).ToListAsync(ct);
        _db.CntRegoleCategorizzazioneTag.RemoveRange(attuali.Where(a => !tagIds.Contains(a.TagID)));
        foreach (var tid in tagIds.Where(t => attuali.All(a => a.TagID != t)))
            _db.CntRegoleCategorizzazioneTag.Add(new CntRegoleCategorizzazioneTag { RegolaID = r.RegolaID, TagID = tid });
        await _db.SaveChangesAsync(ct);
        return r.RegolaID;
    }

    public async Task EliminaAsync(int regolaId, CancellationToken ct = default)
    {
        var r = await _db.CntRegoleCategorizzazione.FirstOrDefaultAsync(x => x.RegolaID == regolaId, ct);
        if (r is null) return;
        _db.CntRegoleCategorizzazione.Remove(r);
        await _db.SaveChangesAsync(ct);
    }

    private static string SoloAlnum(string? s) => TestoBancario.Squash(s);

    // === Estrazione Numero Transazione (TRN) dalle Note ===
    // UNI: codice subito dopo "TRN: " (es. "TRN: 1091252734060390").
    private static readonly Regex _rxTrnUni = new(@"TRN:?\s*([A-Za-z0-9]{6,})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // ISP: codice lungo che termina con 2 lettere (country code), es. "0306924167641203483214199999IT".
    private static readonly Regex _rxTrnIsp = new(@"\b(\d{14,}[A-Za-z]{2})\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Fallback generico: lunghe sequenze numeriche (la stessa TRN compare "nuda" sul conto entrante).
    private static readonly Regex _rxNumLungo = new(@"\d{12,}", RegexOptions.Compiled);
    // Tolleranza giorni tra la data del movimento uscente e quello entrante (la TRN è già univoca).
    private const int GiorniTolleranzaTrn = 7;

    private static HashSet<string> EstraiTrn(string? note)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(note)) return set;
        foreach (Match mt in _rxTrnUni.Matches(note)) set.Add(mt.Groups[1].Value.ToUpperInvariant());
        foreach (Match mt in _rxTrnIsp.Matches(note)) set.Add(mt.Groups[1].Value.ToUpperInvariant());
        foreach (Match mt in _rxNumLungo.Matches(note)) set.Add(mt.Value);
        return set;
    }

    // === Estrazione "nota/causale" significativa (per collegare le due gambe via Data+Importo+Note) ===
    // UNI: testo tra "PER: " e "TRN: ".
    // ISP: testo dopo "A Favore Di <Nome Cognome>" fino a fine, dove <Nome Cognome> è una delle
    //      persone in anagrafica (bonifici fra conti di famiglia) — vedi CostruisciRxNotaIsp.
    private static readonly Regex _rxNotaUni = new(@"PER:\s*(.+?)\s*TRN:",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _rxSpazi = new(@"\s+", RegexOptions.Compiled);

    private static string EstraiNotaSoggetto(string? note, Regex? rxNotaIsp)
    {
        if (string.IsNullOrWhiteSpace(note)) return "";
        string? grezzo = null;
        var u = _rxNotaUni.Match(note);
        if (u.Success) grezzo = u.Groups[1].Value;
        else if (rxNotaIsp?.Match(note) is { Success: true } i) grezzo = i.Groups[1].Value;
        if (string.IsNullOrWhiteSpace(grezzo)) return "";

        var sb = new System.Text.StringBuilder(grezzo.Length);
        foreach (var ch in grezzo.ToUpperInvariant()) sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        return _rxSpazi.Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>
    /// Regex ISP "A Favore Di &lt;persona&gt; &lt;nota&gt;" con i nominativi (Nome Cognome e Cognome Nome)
    /// delle persone in anagrafica; null se non ce ne sono.
    /// </summary>
    private async Task<Regex?> CostruisciRxNotaIspAsync(CancellationToken ct)
    {
        var persone = await _db.AnaPersone.AsNoTracking().Select(p => new { p.Nome, p.Cognome }).ToListAsync(ct);
        static string Parte(string s) => string.Join(@"\s+",
            s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Regex.Escape));
        var nominativi = persone
            .Where(p => !string.IsNullOrWhiteSpace(p.Nome) && !string.IsNullOrWhiteSpace(p.Cognome))
            .SelectMany(p => new[] { $@"{Parte(p.Nome)}\s+{Parte(p.Cognome)}", $@"{Parte(p.Cognome)}\s+{Parte(p.Nome)}" })
            .Distinct()
            .OrderByDescending(n => n.Length)   // nominativi più lunghi prima (es. doppio nome)
            .ToList();
        return nominativi.Count == 0
            ? null
            : new Regex($@"A\s+FAVORE\s+DI\s+(?:{string.Join('|', nominativi)})\s+(.+)$", RegexOptions.IgnoreCase);
    }

    /// <summary>Dati precalcolati condivisi tra applicazione e anteprima delle regole.</summary>
    private sealed class CtxRegole
    {
        public Dictionary<int, string> IbanByConto = new();
        public Dictionary<Guid, HashSet<int>> ContiPerGiro = new();
        // TRN normalizzata → movimenti che la contengono (conto, importo, data contabile).
        public Dictionary<string, List<(int ContoID, decimal Importo, DateTime Data)>> MovPerTrn = new();
        // Nota/causale normalizzata → movimenti (per collegare via Data+Importo+Note).
        public Dictionary<string, List<(int ContoID, decimal Importo, DateTime Data)>> MovPerNota = new();
        public Regex? RxNotaIsp;
        // Tag PERSONALI → proprietario.
        public Dictionary<int, int> ProprietarioTagPersonale = new();
    }

    /// <summary>Periodo dei movimenti da elaborare (null = tutto lo storico).</summary>
    private sealed record Periodo(DateTime Da, DateTime A);

    private async Task<CtxRegole> CostruisciCtxAsync(int? scopeUtenteId, Periodo? periodo, CancellationToken ct)
    {
        // Le controparti (altra "gamba") stanno entro GiorniTolleranzaTrn dai movimenti elaborati.
        var da = periodo?.Da.AddDays(-GiorniTolleranzaTrn);
        var a = periodo?.A.AddDays(GiorniTolleranzaTrn);

        var giroQ = _db.CntMovimenti.AsNoTracking().Where(m => m.GirocontoID != null);
        if (da is not null) giroQ = giroQ.Where(m => m.DataContabile >= da && m.DataContabile <= a);

        var ctx = new CtxRegole
        {
            IbanByConto = (await _db.CntConti.AsNoTracking().Select(c => new { c.ContoID, c.IBAN }).ToListAsync(ct))
                .ToDictionary(x => x.ContoID, x => SoloAlnum(x.IBAN)),
            ContiPerGiro = (await giroQ.Select(m => new { m.GirocontoID, m.ContoID }).ToListAsync(ct))
                .GroupBy(x => x.GirocontoID!.Value)
                .ToDictionary(g => g.Key, g => g.Select(x => x.ContoID).ToHashSet()),
            RxNotaIsp = await CostruisciRxNotaIspAsync(ct),
            ProprietarioTagPersonale = await _db.CntTag.AsNoTracking()
                .Where(t => t.Visibilita == TagQueries.Personale)
                .ToDictionaryAsync(t => t.TagID, t => t.UtenteID, ct)
        };

        // Indice TRN/nota sui movimenti dello scope (anche già categorizzati): serve a collegare
        // l'uscita da un conto all'entrata sull'altro tramite Numero Transazione o nota.
        var scope = ScopeQueries.ContiVisibili(_db, scopeUtenteId);
        var allMovQ = _db.CntMovimenti.AsNoTracking();
        if (scope != null) allMovQ = allMovQ.Where(m => scope.Contains(m.ContoID));
        if (da is not null) allMovQ = allMovQ.Where(m => m.DataContabile >= da && m.DataContabile <= a);
        foreach (var x in await allMovQ.Select(m => new { m.ContoID, m.Importo, m.DataContabile, m.Note }).ToListAsync(ct))
        {
            foreach (var t in EstraiTrn(x.Note))
            {
                if (!ctx.MovPerTrn.TryGetValue(t, out var l))
                    ctx.MovPerTrn[t] = l = new List<(int, decimal, DateTime)>();
                l.Add((x.ContoID, x.Importo, x.DataContabile));
            }
            var sogg = EstraiNotaSoggetto(x.Note, ctx.RxNotaIsp);
            if (sogg.Length >= 3)
            {
                if (!ctx.MovPerNota.TryGetValue(sogg, out var ln))
                    ctx.MovPerNota[sogg] = ln = new List<(int, decimal, DateTime)>();
                ln.Add((x.ContoID, x.Importo, x.DataContabile));
            }
        }
        return ctx;
    }

    /// <summary>
    /// Un tag GLOBALE si assegna a qualunque movimento; un tag PERSONALE solo ai movimenti dei conti
    /// visibili al suo proprietario (altrimenti finirebbe sui movimenti di altri utenti).
    /// </summary>
    private static bool TagApplicabile(int tagId, int contoId, CtxRegole ctx) =>
        !ctx.ProprietarioTagPersonale.TryGetValue(tagId, out var proprietario)
        || proprietario == ArchivioDati.Utente;

    /// <summary>Esiste un movimento sul conto di arrivo collegato a <paramref name="m"/> tramite
    /// la nota/causale normalizzata (UNI tra PER: e TRN:, ISP dopo "A Favore Di &lt;persona&gt;"),
    /// con importo opposto/uguale e data ravvicinata.</summary>
    private static bool NotaCollega(CntMovimenti m, int contoArrivoId, CtxRegole ctx)
    {
        var sogg = EstraiNotaSoggetto(m.Note, ctx.RxNotaIsp);
        if (sogg.Length < 3) return false;
        if (!ctx.MovPerNota.TryGetValue(sogg, out var lst)) return false;
        int segno = Math.Sign(m.Importo);
        foreach (var x in lst)
        {
            if (x.ContoID != contoArrivoId) continue;
            if (Math.Sign(x.Importo) != -segno) continue;
            if (Math.Abs(Math.Abs(x.Importo) - Math.Abs(m.Importo)) > 0.005m) continue;
            if (Math.Abs((x.Data.Date - m.DataContabile.Date).Days) > GiorniTolleranzaTrn) continue;
            return true;
        }
        return false;
    }

    /// <summary>Esiste un movimento sul conto di arrivo collegato a <paramref name="m"/> via TRN
    /// con importo opposto/uguale e data ravvicinata.</summary>
    private static bool TrnCollega(CntMovimenti m, int contoArrivoId, CtxRegole ctx)
    {
        var trns = EstraiTrn(m.Note);
        if (trns.Count == 0) return false;
        int segno = Math.Sign(m.Importo);
        foreach (var t in trns)
        {
            if (!ctx.MovPerTrn.TryGetValue(t, out var lst)) continue;
            foreach (var x in lst)
            {
                if (x.ContoID != contoArrivoId) continue;
                if (Math.Sign(x.Importo) != -segno) continue;                       // segni opposti
                if (Math.Abs(Math.Abs(x.Importo) - Math.Abs(m.Importo)) > 0.005m) continue; // stesso importo
                if (Math.Abs((x.Data.Date - m.DataContabile.Date).Days) > GiorniTolleranzaTrn) continue; // data vicina
                return true;
            }
        }
        return false;
    }

    /// <summary>Predicato di match di una singola regola su un movimento (senza priorità).</summary>
    private static bool MatchRegola(CntRegoleCategorizzazione r, CntMovimenti m, CtxRegole ctx)
    {
        if (r.Direzione == 1 && m.Importo <= 0) return false;
        if (r.Direzione == 2 && m.Importo >= 0) return false;
        if (r.ContoPartenzaID is { } cpId && m.ContoID != cpId) return false;

        var targetIban = !string.IsNullOrWhiteSpace(r.IbanArrivo)
            ? SoloAlnum(r.IbanArrivo)
            : (r.ContoArrivoID is { } caId && ctx.IbanByConto.TryGetValue(caId, out var ib) ? ib : "");

        if (targetIban.Length != 0 || r.ContoArrivoID is not null)
        {
            var noteAlnum = SoloAlnum(m.Note);
            bool ibanMatch = targetIban.Length >= 8 && noteAlnum.Contains(targetIban);
            bool giroMatch = r.ContoArrivoID is { } caId2 && m.GirocontoID is { } gid
                             && ctx.ContiPerGiro.TryGetValue(gid, out var ci) && ci.Contains(caId2);
            bool trnMatch = r.ContoArrivoID is { } caId3 && TrnCollega(m, caId3, ctx);
            bool notaMatch = r.ContoArrivoID is { } caId4 && NotaCollega(m, caId4, ctx);
            if (!(ibanMatch || giroMatch || trnMatch || notaMatch)) return false;
        }

        if (!string.IsNullOrWhiteSpace(r.NoteLike)
            && (m.Note is null || m.Note.IndexOf(r.NoteLike.Trim(), StringComparison.OrdinalIgnoreCase) < 0))
            return false;

        return true;
    }

    /// <summary>Movimenti dello scope (eventualmente nel periodo): tutti se <paramref name="soloSenzaCategoria"/> è false.</summary>
    private async Task<List<CntMovimenti>> MovimentiAsync(int? scopeUtenteId, Periodo? periodo, bool soloSenzaCategoria, bool tracked, CancellationToken ct)
    {
        IEnumerable<CntMovimenti> movQ = tracked ? _db.CntMovimenti : _db.CntMovimenti.AsNoTracking();
        if (soloSenzaCategoria) movQ = movQ.Where(m => m.CategoriaID == null);
        if (periodo is not null) movQ = movQ.Where(m => m.DataContabile >= periodo.Da && m.DataContabile <= periodo.A);
        var scope = ScopeQueries.ContiVisibili(_db, scopeUtenteId);
        if (scope != null) movQ = movQ.Where(m => scope.Contains(m.ContoID));
        return await movQ.ToListAsync(ct);
    }

    /// <summary>Tag per regola (solo regole che ne hanno).</summary>
    private async Task<Dictionary<int, List<int>>> TagPerRegolaAsync(CancellationToken ct) =>
        (await _db.CntRegoleCategorizzazioneTag.AsNoTracking().ToListAsync(ct))
            .GroupBy(x => x.RegolaID)
            .ToDictionary(g => g.Key, g => g.Select(x => x.TagID).ToList());

    /// <summary>Tag già presenti sui movimenti indicati (coppie movimento/tag).</summary>
    private async Task<HashSet<(int, int)>> TagEsistentiAsync(IEnumerable<int> movimentiIds, IEnumerable<int> tagIds, CancellationToken ct)
    {
        var res = new HashSet<(int, int)>();
        var tl = tagIds.Distinct().ToList();
        if (tl.Count == 0) return res;
        foreach (var blocco in movimentiIds.Distinct().Chunk(1000))
        {
            var righe = await _db.CntMovimentiTag.AsNoTracking()
                .Where(x => blocco.Contains(x.MovimentoID) && tl.Contains(x.TagID))
                .Select(x => new { x.MovimentoID, x.TagID }).ToListAsync(ct);
            foreach (var r in righe) res.Add((r.MovimentoID, r.TagID));
        }
        return res;
    }

    public Task<int> ApplicaAsync(int? scopeUtenteId, CancellationToken ct = default)
        => ApplicaCoreAsync(scopeUtenteId, periodo: null, ct);

    public async Task<int> ApplicaAiMovimentiAsync(int? scopeUtenteId, IReadOnlyCollection<int> movimentiIds, CancellationToken ct = default)
    {
        if (movimentiIds.Count == 0) return 0;
        DateTime? min = null, max = null;
        foreach (var blocco in movimentiIds.Distinct().Chunk(1000))
        {
            var q = _db.CntMovimenti.AsNoTracking().Where(m => blocco.Contains(m.MovimentoID));
            var bMin = await q.MinAsync(m => (DateTime?)m.DataContabile, ct);
            var bMax = await q.MaxAsync(m => (DateTime?)m.DataContabile, ct);
            if (bMin is null || bMax is null) continue;
            if (min is null || bMin < min) min = bMin;
            if (max is null || bMax > max) max = bMax;
        }
        if (min is null || max is null) return 0;
        var periodo = new Periodo(min.Value.Date.AddDays(-GiorniTolleranzaTrn), max.Value.Date.AddDays(GiorniTolleranzaTrn + 1).AddTicks(-1));
        return await ApplicaCoreAsync(scopeUtenteId, periodo, ct);
    }

    private async Task<int> ApplicaCoreAsync(int? scopeUtenteId, Periodo? periodo, CancellationToken ct)
    {
        var regole = await _db.CntRegoleCategorizzazione.AsNoTracking()
            .Where(r => r.Attivo)
            .OrderBy(r => r.Priorita).ThenBy(r => r.RegolaID)
            .ToListAsync(ct);
        if (regole.Count == 0) return 0;

        var tagPerRegola = await TagPerRegolaAsync(ct);
        bool ciSonoTag = regole.Any(r => tagPerRegola.ContainsKey(r.RegolaID));

        var ctx = await CostruisciCtxAsync(scopeUtenteId, periodo, ct);
        // Se qualche regola assegna tag servono TUTTI i movimenti, altrimenti bastano i non categorizzati.
        var movimenti = await MovimentiAsync(scopeUtenteId, periodo, soloSenzaCategoria: !ciSonoTag, tracked: true, ct);
        if (movimenti.Count == 0) return 0;

        var esistenti = ciSonoTag
            ? await TagEsistentiAsync(movimenti.Select(m => m.MovimentoID), tagPerRegola.Values.SelectMany(v => v), ct)
            : new HashSet<(int, int)>();

        var aggiornati = new HashSet<int>();
        foreach (var m in movimenti)
        {
            bool daCategorizzare = m.CategoriaID == null;
            foreach (var r in regole)
            {
                bool haTag = tagPerRegola.TryGetValue(r.RegolaID, out var tagsRegola);
                bool serveCategoria = daCategorizzare && r.CategoriaID != null;
                if (!serveCategoria && !haTag) continue;
                if (!MatchRegola(r, m, ctx)) continue;

                if (serveCategoria)
                {
                    m.CategoriaID = r.CategoriaID;   // prima regola (per priorità) con categoria che combacia
                    daCategorizzare = false;
                    aggiornati.Add(m.MovimentoID);
                }
                if (haTag)
                    foreach (var tid in tagsRegola!)
                        if (TagApplicabile(tid, m.ContoID, ctx) && esistenti.Add((m.MovimentoID, tid)))
                        {
                            _db.CntMovimentiTag.Add(new CntMovimentiTag { MovimentoID = m.MovimentoID, TagID = tid });
                            aggiornati.Add(m.MovimentoID);
                        }
            }
        }

        await _db.SaveChangesAsync(ct);
        return aggiornati.Count;
    }

    public async Task<IReadOnlyList<MovimentoRegolaDto>> AnteprimaAsync(int regolaId, int? scopeUtenteId, CancellationToken ct = default)
    {
        var r = await _db.CntRegoleCategorizzazione.AsNoTracking().FirstOrDefaultAsync(x => x.RegolaID == regolaId, ct);
        if (r is null) return Array.Empty<MovimentoRegolaDto>();
        var tagsRegola = (await TagPerRegolaAsync(ct)).GetValueOrDefault(regolaId) ?? new List<int>();

        var ctx = await CostruisciCtxAsync(scopeUtenteId, periodo: null, ct);
        var movimenti = await MovimentiAsync(scopeUtenteId, periodo: null, soloSenzaCategoria: tagsRegola.Count == 0, tracked: false, ct);

        var match = movimenti.Where(m => MatchRegola(r, m, ctx)).ToList();
        if (match.Count == 0) return Array.Empty<MovimentoRegolaDto>();

        if (tagsRegola.Count > 0)
        {
            // Solo i movimenti che la regola cambierebbe davvero: categoria mancante o almeno un tag
            // (applicabile a quel movimento) mancante.
            var esistenti = await TagEsistentiAsync(match.Select(m => m.MovimentoID), tagsRegola, ct);
            match = match.Where(m => (m.CategoriaID == null && r.CategoriaID != null)
                                     || tagsRegola.Any(t => TagApplicabile(t, m.ContoID, ctx)
                                                            && !esistenti.Contains((m.MovimentoID, t)))).ToList();
        }

        var contiNomi = await _db.CntConti.AsNoTracking().ToDictionaryAsync(c => c.ContoID, c => c.Conto, ct);
        return match
            .OrderByDescending(m => m.DataContabile)
            .Select(m => new MovimentoRegolaDto(
                m.MovimentoID, m.DataMovimento, m.Movimento,
                contiNomi.TryGetValue(m.ContoID, out var cn) ? cn : "", m.Importo, m.Note))
            .ToList();
    }
}
