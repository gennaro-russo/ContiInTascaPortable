
using ContiInTasca.Model.Entities;
using ContiInTasca.Shared.Movimenti;
using ContiInTasca.Shared.Tags;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Tags;

/// <summary>
/// Contesto dell'utente che opera sui tag.
/// UtenteId = utente corrente (sempre valorizzato); Scope = filtro conti (null per admin);
/// PuoGestireGlobali = possiede il permesso "tag.globali.gestione".
/// </summary>
public sealed record ContestoTag(int UtenteId, int? Scope, bool PuoGestireGlobali);

public interface ITagService
{
    /// <summary>Tag visibili con statistiche dei movimenti collegati.</summary>
    Task<IReadOnlyList<TagDto>> ListaAsync(ContestoTag ctx, CancellationToken ct = default);
    /// <summary>Tag visibili in forma compatta (selettori).</summary>
    Task<IReadOnlyList<TagBreveDto>> VisibiliAsync(ContestoTag ctx, CancellationToken ct = default);
    Task<int> SalvaAsync(SalvaTagRequest req, ContestoTag ctx, CancellationToken ct = default);
    Task EliminaAsync(int tagId, ContestoTag ctx, CancellationToken ct = default);
    /// <summary>Sostituisce i tag (visibili) di un singolo movimento con quelli indicati.</summary>
    Task ImpostaTagMovimentoAsync(int movimentoId, IReadOnlyList<int> tagIds, ContestoTag ctx, CancellationToken ct = default);
    /// <summary>Aggiunge/rimuove tag a un gruppo di movimenti.</summary>
    Task<EsitoTagMultiploDto> AssociaMultiplaAsync(AssociaTagMultiplaRequest req, ContestoTag ctx, CancellationToken ct = default);
    /// <summary>Movimenti di un periodo (anche su più conti) per l'anteprima del tagging in blocco.</summary>
    Task<IReadOnlyList<MovimentoDto>> MovimentiPeriodoAsync(MovimentiPeriodoRequest req, ContestoTag ctx, CancellationToken ct = default);
}

public sealed class TagService : ITagService
{
    private const int MaxMovimentiPeriodo = 5000;
    private readonly ContiInTascaDbContext _db;
    public TagService(ContiInTascaDbContext db) => _db = db;

    private static bool Modificabile(CntTag t, ContestoTag ctx) =>
        t.Visibilita == TagQueries.Globale ? ctx.PuoGestireGlobali : t.UtenteID == ctx.UtenteId;

    public async Task<IReadOnlyList<TagDto>> ListaAsync(ContestoTag ctx, CancellationToken ct = default)
    {
        var tags = await _db.CntTag.AsNoTracking()
            .Where(t => t.Visibilita == TagQueries.Globale || t.UtenteID == ctx.UtenteId)
            .ToListAsync(ct);
        if (tags.Count == 0) return Array.Empty<TagDto>();

        // Statistiche sui soli movimenti visibili allo scope dell'utente.
        var tagIds = tags.Select(t => t.TagID).ToList();
        var q = from mt in _db.CntMovimentiTag.AsNoTracking()
                join m in _db.CntMovimenti.AsNoTracking() on mt.MovimentoID equals m.MovimentoID
                where tagIds.Contains(mt.TagID)
                select new { mt.TagID, m.ContoID, m.Importo, m.DataMovimento };
        var scope = Common.ScopeQueries.ContiVisibili(_db, ctx.Scope);
        if (scope != null) q = q.Where(x => scope.Contains(x.ContoID));

        var stat = await q.GroupBy(x => x.TagID)
            .Select(g => new
            {
                TagID = g.Key,
                N = g.Count(),
                Entrate = g.Sum(x => x.Importo > 0 ? x.Importo : 0m),
                Uscite = g.Sum(x => x.Importo < 0 ? x.Importo : 0m),
                Primo = g.Min(x => (DateTime?)x.DataMovimento),
                Ultimo = g.Max(x => (DateTime?)x.DataMovimento)
            })
            .ToDictionaryAsync(x => x.TagID, ct);

        return tags
            .OrderBy(t => t.Tag, StringComparer.CurrentCultureIgnoreCase)
            .Select(t =>
            {
                stat.TryGetValue(t.TagID, out var s);
                return new TagDto(
                    t.TagID, t.Tag, t.Colore, (VisibilitaTag)t.Visibilita, t.UtenteID,
                    null,
                    Modificabile(t, ctx),
                    s?.N ?? 0, s?.Entrate ?? 0m, Math.Abs(s?.Uscite ?? 0m), s?.Primo, s?.Ultimo);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<TagBreveDto>> VisibiliAsync(ContestoTag ctx, CancellationToken ct = default)
    {
        var l = await _db.CntTag.AsNoTracking()
            .Where(t => t.Visibilita == TagQueries.Globale || t.UtenteID == ctx.UtenteId)
            .Select(t => new { t.TagID, t.Tag, t.Colore, t.Visibilita })
            .ToListAsync(ct);
        return l.OrderBy(t => t.Tag, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new TagBreveDto(t.TagID, t.Tag, t.Colore, (VisibilitaTag)t.Visibilita))
            .ToList();
    }

    public async Task<int> SalvaAsync(SalvaTagRequest req, ContestoTag ctx, CancellationToken ct = default)
    {
        var nome = (req.Tag ?? "").Trim();
        if (nome.Length == 0) throw new InvalidOperationException("Il nome del tag è obbligatorio.");
        if (nome.Length > 50) throw new InvalidOperationException("Il nome del tag può avere al massimo 50 caratteri.");
        var vis = (byte)req.Visibilita;
        if (vis != TagQueries.Personale && vis != TagQueries.Globale)
            throw new InvalidOperationException("Visibilità non valida.");
        if (vis == TagQueries.Globale && !ctx.PuoGestireGlobali)
            throw new InvalidOperationException("Solo l'amministratore può creare o modificare tag globali.");
        var colore = NormalizzaColore(req.Colore);

        CntTag t;
        if (req.TagID is { } id && id > 0)
        {
            t = await _db.CntTag.FirstOrDefaultAsync(x => x.TagID == id, ct)
                ?? throw new InvalidOperationException("Tag non trovato.");
            if (!Modificabile(t, ctx)) throw new InvalidOperationException("Non puoi modificare questo tag.");
        }
        else
        {
            t = new CntTag { UtenteID = ctx.UtenteId };
            _db.CntTag.Add(t);
        }

        // Univocità (stessa regola degli indici filtrati): personale per proprietario, globale assoluto.
        var proprietario = t.TagID == 0 ? ctx.UtenteId : t.UtenteID;
        bool duplicato = vis == TagQueries.Globale
            ? await _db.CntTag.AnyAsync(x => x.TagID != t.TagID && x.Visibilita == TagQueries.Globale && EF.Uguali(x.Tag, nome), ct)
            : await _db.CntTag.AnyAsync(x => x.TagID != t.TagID && x.Visibilita == TagQueries.Personale
                                              && x.UtenteID == proprietario && EF.Uguali(x.Tag, nome), ct);
        if (duplicato) throw new InvalidOperationException($"Esiste già un tag \"{nome}\".");

        t.Tag = nome;
        t.Colore = colore;
        t.Visibilita = vis;
        await _db.SaveChangesAsync(ct);
        return t.TagID;
    }

    private static string? NormalizzaColore(string? c)
    {
        if (string.IsNullOrWhiteSpace(c)) return null;
        c = c.Trim();
        if (!c.StartsWith('#')) c = "#" + c;
        // Accetta #RGB, #RRGGBB e #RRGGBBAA (MudColorPicker): si conservano i primi 6 hex.
        var hex = c[1..];
        if (hex.Length == 3) hex = string.Concat(hex.Select(ch => $"{ch}{ch}"));
        if (hex.Length >= 6) hex = hex[..6];
        return hex.Length == 6 && hex.All(Uri.IsHexDigit) ? "#" + hex.ToUpperInvariant() : null;
    }

    public async Task EliminaAsync(int tagId, ContestoTag ctx, CancellationToken ct = default)
    {
        var t = await _db.CntTag.FirstOrDefaultAsync(x => x.TagID == tagId, ct);
        if (t is null) return;
        if (!Modificabile(t, ctx)) throw new InvalidOperationException("Non puoi eliminare questo tag.");
        // Le associazioni (movimenti e regole) sono rimosse dal DB via ON DELETE CASCADE.
        _db.CntTag.Remove(t);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Filtra gli ID movimento a quelli esistenti e visibili allo scope.</summary>
    private async Task<List<int>> MovimentiVisibiliAsync(IEnumerable<int> ids, int? scope, CancellationToken ct)
    {
        var res = new List<int>();
        var contiScope = Common.ScopeQueries.ContiVisibili(_db, scope);
        foreach (var blocco in ids.Distinct().Chunk(1000))
        {
            var q = _db.CntMovimenti.AsNoTracking().Where(m => blocco.Contains(m.MovimentoID));
            if (contiScope != null) q = q.Where(m => contiScope.Contains(m.ContoID));
            res.AddRange(await q.Select(m => m.MovimentoID).ToListAsync(ct));
        }
        return res;
    }

    /// <summary>Filtra gli ID tag a quelli visibili all'utente.</summary>
    private async Task<List<int>> TagVisibiliAsync(IEnumerable<int> ids, ContestoTag ctx, CancellationToken ct)
    {
        var l = ids.Distinct().ToList();
        if (l.Count == 0) return l;
        return await _db.CntTag.AsNoTracking()
            .Where(t => l.Contains(t.TagID) && (t.Visibilita == TagQueries.Globale || t.UtenteID == ctx.UtenteId))
            .Select(t => t.TagID).ToListAsync(ct);
    }

    public async Task ImpostaTagMovimentoAsync(int movimentoId, IReadOnlyList<int> tagIds, ContestoTag ctx, CancellationToken ct = default)
    {
        if ((await MovimentiVisibiliAsync(new[] { movimentoId }, ctx.Scope, ct)).Count == 0)
            throw new InvalidOperationException("Movimento non trovato o non visibile.");
        var richiesti = (await TagVisibiliAsync(tagIds ?? Array.Empty<int>(), ctx, ct)).ToHashSet();
        var visibili = TagQueries.IdVisibili(_db, ctx.UtenteId);

        // Si toccano SOLO i tag visibili all'utente: quelli personali di altri restano intatti.
        var attuali = await _db.CntMovimentiTag
            .Where(x => x.MovimentoID == movimentoId && visibili.Contains(x.TagID))
            .ToListAsync(ct);
        _db.CntMovimentiTag.RemoveRange(attuali.Where(a => !richiesti.Contains(a.TagID)));
        var presenti = attuali.Select(a => a.TagID).ToHashSet();
        foreach (var tid in richiesti.Where(t => !presenti.Contains(t)))
            _db.CntMovimentiTag.Add(new CntMovimentiTag { MovimentoID = movimentoId, TagID = tid });
        await _db.SaveChangesAsync(ct);
    }

    public async Task<EsitoTagMultiploDto> AssociaMultiplaAsync(AssociaTagMultiplaRequest req, ContestoTag ctx, CancellationToken ct = default)
    {
        var tags = await TagVisibiliAsync(req.TagIDs ?? Array.Empty<int>(), ctx, ct);
        if (tags.Count == 0) throw new InvalidOperationException("Seleziona almeno un tag.");
        var movs = await MovimentiVisibiliAsync(req.MovimentiIDs ?? Array.Empty<int>(), ctx.Scope, ct);
        if (movs.Count == 0) return new EsitoTagMultiploDto(0, 0);

        int aggiunti = 0, rimossi = 0;
        foreach (var blocco in movs.Chunk(1000))
        {
            var esistenti = await _db.CntMovimentiTag
                .Where(x => blocco.Contains(x.MovimentoID) && tags.Contains(x.TagID))
                .ToListAsync(ct);
            if (req.Rimuovi)
            {
                _db.CntMovimentiTag.RemoveRange(esistenti);
                rimossi += esistenti.Count;
            }
            else
            {
                var set = esistenti.Select(e => (e.MovimentoID, e.TagID)).ToHashSet();
                foreach (var mid in blocco)
                    foreach (var tid in tags)
                        if (set.Add((mid, tid)))
                        {
                            _db.CntMovimentiTag.Add(new CntMovimentiTag { MovimentoID = mid, TagID = tid });
                            aggiunti++;
                        }
            }
            await _db.SaveChangesAsync(ct);
        }
        return new EsitoTagMultiploDto(aggiunti, rimossi);
    }

    public async Task<IReadOnlyList<MovimentoDto>> MovimentiPeriodoAsync(MovimentiPeriodoRequest req, ContestoTag ctx, CancellationToken ct = default)
    {
        var da = req.DataDa.Date;
        var a = req.DataA.Date.AddDays(1); // estremo finale incluso
        if (a <= da) throw new InvalidOperationException("Intervallo di date non valido.");

        var q = from m in _db.CntMovimenti.AsNoTracking()
                join tm in _db.CntMovimentiTipologie on m.TipoMovimentoID equals tm.TipoMovimentoID
                join c in _db.CntConti on m.ContoID equals c.ContoID
                join cat in _db.CntCategorie on m.CategoriaID equals cat.CategoriaID into catj
                from cat in catj.DefaultIfEmpty()
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                select new { m, tm, c, cat, b };

        q = req.UsaDataContabile
            ? q.Where(x => x.m.DataContabile >= da && x.m.DataContabile < a)
            : q.Where(x => x.m.DataMovimento >= da && x.m.DataMovimento < a);
        var scope = Common.ScopeQueries.ContiVisibili(_db, ctx.Scope);
        if (scope != null) q = q.Where(x => scope.Contains(x.m.ContoID));
        if (req.ContiID is { Count: > 0 } conti) q = q.Where(x => conti.Contains(x.m.ContoID));
        if (req.Direzione == 1) q = q.Where(x => x.m.Importo > 0);
        if (req.Direzione == 2) q = q.Where(x => x.m.Importo < 0);
        if (req.EscludiGiroconti) q = q.Where(x => x.m.GirocontoID == null);

        var lista = await q.OrderBy(x => x.m.DataMovimento).ThenBy(x => x.m.MovimentoID)
            .Take(MaxMovimentiPeriodo)
            .Select(x => new MovimentoDto(
                x.m.MovimentoID, x.m.Movimento, x.m.DataMovimento, x.m.DataContabile, x.m.Importo,
                x.m.TipoMovimentoID, x.tm.TipoMovimento, x.m.GirocontoID,
                x.m.CategoriaID, x.cat != null ? x.cat.Categoria : null,
                x.m.ContoID, x.c.Conto,
                x.c.BancaID, x.b != null ? x.b.Banca : null,
                x.m.MovimentoBancarioID, x.m.Note, x.m.Descrizione, null))
            .ToListAsync(ct);

        var tagMap = await TagQueries.PerMovimentiAsync(_db, lista.Select(m => m.MovimentoID).ToList(), ctx.UtenteId, ct);
        return lista.Select(m => tagMap.TryGetValue(m.MovimentoID, out var t) ? m with { Tags = t } : m).ToList();
    }
}
