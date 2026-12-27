
using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Common;
using ContiInTasca.Shared.Movimenti;
using ContiInTasca.Service.Tags;
using ContiInTasca.Shared.Saldi;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Movimenti;

public interface IMovimentiService
{
    /// <summary>Lista paginata; <paramref name="utenteCorrenteId"/> determina i tag visibili (personali + globali).</summary>
    Task<IReadOnlyList<MovimentoDto>> ListaAsync(RicercaMovimentiRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct = default);
    Task<int> InserisciSpesaAsync(InserimentoSpesaRequest req, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Inserisce un Giroconto: due movimenti collegati dallo stesso GirocontoID (req. §5.2.2).</summary>
    Task<Guid> InserisciGirocontoAsync(InserimentoGirocontoRequest req, int? scopeUtenteId, CancellationToken ct = default);
    Task EliminaAsync(int movimentoId, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Aggiorna categoria (null = azzera) e descrizione (null/vuota = rimuove) di un singolo movimento.</summary>
    Task AggiornaCategoriaAsync(int movimentoId, int? categoriaId, string? descrizione, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Esporta in Excel i movimenti che rispettano i filtri (senza paginazione, cap di sicurezza).</summary>
    Task<byte[]> EsportaXlsxAsync(RicercaMovimentiRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct = default);
    /// <summary>Movimenti SENZA categoria la cui causale/note contiene la parola chiave (per proposta di associazione).</summary>
    Task<IReadOnlyList<MovimentoDto>> NonCategorizzatiPerKeywordAsync(string keyword, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Categorie suggerite per il movimento: alias in anagrafica contenuti nella sua causale/note.</summary>
    Task<IReadOnlyList<CategoriaSuggeritaDto>> CategorieSuggeriteAsync(int movimentoId, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Movimenti SENZA categoria la cui causale/note contiene uno degli alias della categoria o il suo nome (propagazione, match normalizzato).</summary>
    Task<IReadOnlyList<MovimentoDto>> NonCategorizzatiPerCategoriaAsync(int categoriaId, int? escludiMovimentoId, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Assegna una categoria a più movimenti in un colpo solo.</summary>
    Task<int> AssegnaCategoriaMultiplaAsync(int categoriaId, IReadOnlyList<int> movimentiIds, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Proposte di categoria dall'analisi delle causali dei movimenti non categorizzati.</summary>
    Task<IReadOnlyList<CategoriaPropostaDto>> ProposteCategorieAsync(int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Movimenti per lista di ID (anteprima proposta), con Note complete.</summary>
    Task<IReadOnlyList<MovimentoDto>> PerIdsAsync(IReadOnlyList<int> ids, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Riquadro saldi per tutti i conti visibili all'utente (req. §5.1.6).</summary>
    Task<IReadOnlyList<SaldoContoDto>> SaldiAsync(int? scopeUtenteId, CancellationToken ct = default);
}

public sealed class MovimentiService : IMovimentiService
{
    public const byte TipoSpesa = 1;
    public const byte TipoGiroconto = 2;

    private readonly ContiInTascaDbContext _db;
    public MovimentiService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<MovimentoDto>> ListaAsync(RicercaMovimentiRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct = default)
    {
        var q = await QueryFiltrataAsync(filtro, scopeUtenteId, utenteCorrenteId, ct);

        int pagina = Math.Max(1, filtro.Pagina);
        int righe = Math.Clamp(filtro.RigheXPagina, 1, 500);

        var lista = await q.Skip((pagina - 1) * righe).Take(righe).ToListAsync(ct);
        return await ConTagAsync(lista, utenteCorrenteId, ct);
    }

    /// <summary>Arricchisce i movimenti con i tag visibili all'utente corrente.</summary>
    private async Task<List<MovimentoDto>> ConTagAsync(List<MovimentoDto> lista, int? utenteCorrenteId, CancellationToken ct)
    {
        var tagMap = await TagQueries.PerMovimentiAsync(_db, lista.Select(m => m.MovimentoID).ToList(), utenteCorrenteId, ct);
        if (tagMap.Count == 0) return lista;
        return lista.Select(m => tagMap.TryGetValue(m.MovimentoID, out var t) ? m with { Tags = t } : m).ToList();
    }

    /// <summary>Query filtrata e ordinata (senza paginazione), riusata da lista ed export Excel.</summary>
    private async Task<IEnumerable<MovimentoDto>> QueryFiltrataAsync(RicercaMovimentiRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct)
    {
        var q = from m in _db.CntMovimenti.AsNoTracking()
                join tm in _db.CntMovimentiTipologie on m.TipoMovimentoID equals tm.TipoMovimentoID
                join c in _db.CntConti on m.ContoID equals c.ContoID
                join cat in _db.CntCategorie on m.CategoriaID equals cat.CategoriaID into catj
                from cat in catj.DefaultIfEmpty()
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                select new { m, tm, c, cat, b };

        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            q = q.Where(x => contiUtente.Contains(x.c.ContoID));

        if (!string.IsNullOrWhiteSpace(filtro.RicercaVeloce))
        {
            var t = filtro.RicercaVeloce.Trim();
            q = q.Where(x => EF.Functions.Like(x.m.Movimento, $"%{t}%")
                          || (x.cat != null && EF.Functions.Like(x.cat.Categoria, $"%{t}%"))
                          || EF.Functions.Like(x.c.Conto, $"%{t}%")
                          || (x.m.Note != null && EF.Functions.Like(x.m.Note, $"%{t}%"))
                          || (x.m.Descrizione != null && EF.Functions.Like(x.m.Descrizione, $"%{t}%")));
        }
        if (!string.IsNullOrWhiteSpace(filtro.Movimento))
            q = q.Where(x => EF.Functions.Like(x.m.Movimento, $"%{filtro.Movimento.Trim()}%"));
        if (filtro.SenzaCategoria == true)
        {
            q = q.Where(x => x.m.CategoriaID == null);
        }
        else if (filtro.CategorieID is { Count: > 0 } catSel)
        {
            // Selezionando una macro-categoria si includono tutte le sotto-categorie discendenti.
            var catEspanse = await EspandiDiscendentiAsync(catSel, ct);
            q = q.Where(x => x.m.CategoriaID != null && catEspanse.Contains(x.m.CategoriaID.Value));
        }
        if (filtro.ContiID is { Count: > 0 }) q = q.Where(x => filtro.ContiID.Contains(x.m.ContoID));
        if (filtro.BancheID is { Count: > 0 }) q = q.Where(x => x.c.BancaID != null && filtro.BancheID.Contains(x.c.BancaID.Value));
        if (filtro.ImportoDa is not null) q = q.Where(x => x.m.Importo >= filtro.ImportoDa);
        if (filtro.ImportoA is not null) q = q.Where(x => x.m.Importo <= filtro.ImportoA);
        if (filtro.DataMovimentoDa is not null) q = q.Where(x => x.m.DataMovimento >= filtro.DataMovimentoDa);
        if (filtro.DataMovimentoA is not null) q = q.Where(x => x.m.DataMovimento <= filtro.DataMovimentoA);
        if (filtro.DataContabileDa is not null) q = q.Where(x => x.m.DataContabile >= filtro.DataContabileDa);
        if (filtro.DataContabileA is not null) q = q.Where(x => x.m.DataContabile <= filtro.DataContabileA);
        if (!string.IsNullOrWhiteSpace(filtro.Note))
            q = q.Where(x => x.m.Note != null && EF.Functions.Like(x.m.Note, $"%{filtro.Note.Trim()}%"));
        if (!string.IsNullOrWhiteSpace(filtro.Descrizione))
            q = q.Where(x => x.m.Descrizione != null && EF.Functions.Like(x.m.Descrizione, $"%{filtro.Descrizione.Trim()}%"));

        // TAG: solo quelli visibili all'utente (globali + personali); OR = almeno uno, AND = tutti.
        var tagVisibili = TagQueries.IdVisibili(_db, utenteCorrenteId).ToHashSet();
        if (filtro.SenzaTag == true)
        {
            var conTag = _db.CntMovimentiTag.AsNoTracking().Where(mt => tagVisibili.Contains(mt.TagID)).Select(mt => mt.MovimentoID).ToHashSet();
            q = q.Where(x => !conTag.Contains(x.m.MovimentoID));
        }
        else if (filtro.TagIDs is { Count: > 0 } tagSel)
        {
            var tagIds = tagVisibili.Where(id => tagSel.Contains(id)).ToHashSet();
            var perMov = _db.CntMovimentiTag.AsNoTracking().Where(mt => tagIds.Contains(mt.TagID))
                .GroupBy(mt => mt.MovimentoID).ToDictionary(g => g.Key, g => g.Count());
            int minimo = filtro.TagTutti ? Math.Max(1, tagIds.Count) : 1;
            q = q.Where(x => perMov.GetValueOrDefault(x.m.MovimentoID) >= minimo);
        }

        return q.OrderByDescending(x => x.m.DataMovimento).ThenByDescending(x => x.m.MovimentoID)
            .Select(x => new MovimentoDto(
                x.m.MovimentoID, x.m.Movimento, x.m.DataMovimento, x.m.DataContabile, x.m.Importo,
                x.m.TipoMovimentoID, x.tm.TipoMovimento, x.m.GirocontoID,
                x.m.CategoriaID, x.cat != null ? x.cat.Categoria : null,
                x.m.ContoID, x.c.Conto,
                x.c.BancaID, x.b != null ? x.b.Banca : null,
                x.m.MovimentoBancarioID, x.m.Note, x.m.Descrizione));
    }

    public async Task<byte[]> EsportaXlsxAsync(RicercaMovimentiRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct = default)
    {
        // Stessi filtri della lista, SENZA paginazione; cap di sicurezza per file/memoria.
        const int MaxRighe = 50_000;
        var q = await QueryFiltrataAsync(filtro, scopeUtenteId, utenteCorrenteId, ct);
        var movs = await ConTagAsync(await q.Take(MaxRighe).ToListAsync(ct), utenteCorrenteId, ct);

        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("Movimenti");

        string[] header = { "Data movimento", "Data contabile", "Causale", "Descrizione", "Categoria",
                            "Conto", "Banca", "Importo", "Tipo", "Note", "Tag" };
        for (int i = 0; i < header.Length; i++) ws.Cell(1, i + 1).Value = header[i];
        ws.Range(1, 1, 1, header.Length).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);

        int r = 2;
        foreach (var m in movs)
        {
            ws.Cell(r, 1).Value = m.DataMovimento; ws.Cell(r, 1).Style.DateFormat.Format = "dd/mm/yyyy";
            ws.Cell(r, 2).Value = m.DataContabile; ws.Cell(r, 2).Style.DateFormat.Format = "dd/mm/yyyy";
            ws.Cell(r, 3).Value = m.Movimento;
            ws.Cell(r, 4).Value = m.Descrizione ?? string.Empty;
            ws.Cell(r, 5).Value = m.Categoria ?? string.Empty;
            ws.Cell(r, 6).Value = m.Conto;
            ws.Cell(r, 7).Value = m.Banca ?? string.Empty;
            ws.Cell(r, 8).Value = m.Importo; ws.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
            if (m.Importo < 0) ws.Cell(r, 8).Style.Font.FontColor = ClosedXML.Excel.XLColor.Red;
            ws.Cell(r, 9).Value = m.TipoMovimento;
            ws.Cell(r, 10).Value = m.Note ?? string.Empty;
            ws.Cell(r, 11).Value = m.Tags is { Count: > 0 } tg ? string.Join(", ", tg.Select(t => t.Tag)) : string.Empty;
            r++;
        }

        // Riga totale (somma importi esportati).
        ws.Cell(r, 7).Value = "Totale";
        ws.Cell(r, 7).Style.Font.Bold = true;
        ws.Cell(r, 8).Value = movs.Sum(m => m.Importo);
        ws.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
        ws.Cell(r, 8).Style.Font.Bold = true;

        // AdjustToContents su 50k righe è lento: larghezze fisse ragionevoli.
        ws.Column(1).Width = 12; ws.Column(2).Width = 12; ws.Column(3).Width = 50;
        ws.Column(4).Width = 35; ws.Column(5).Width = 25; ws.Column(6).Width = 22;
        ws.Column(7).Width = 18; ws.Column(8).Width = 14; ws.Column(9).Width = 12;
        ws.Column(10).Width = 60; ws.Column(11).Width = 30;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<int> InserisciSpesaAsync(InserimentoSpesaRequest req, int? scopeUtenteId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Movimento)) throw new InvalidOperationException("Causale movimento obbligatoria.");
        if (req.Importo == 0) throw new InvalidOperationException("L'importo non può essere zero.");
        await VerificaContoAttivoAsync(req.ContoID, scopeUtenteId, ct);
        await VerificaCategoriaAttivaAsync(req.CategoriaID, ct);

        var m = new CntMovimenti
        {
            Movimento = req.Movimento.Trim(),
            DataMovimento = req.DataMovimento,
            DataContabile = req.DataContabile ?? req.DataMovimento,
            Importo = req.Importo,
            TipoMovimentoID = TipoSpesa,
            CategoriaID = req.CategoriaID,
            ContoID = req.ContoID,
            Note = req.Note,
            Origine = 1
        };
        _db.CntMovimenti.Add(m);
        await _db.SaveChangesAsync(ct);
        return m.MovimentoID;
    }

    public async Task<Guid> InserisciGirocontoAsync(InserimentoGirocontoRequest req, int? scopeUtenteId, CancellationToken ct = default)
    {
        if (req.ContoOrigineID == req.ContoDestinazioneID)
            throw new InvalidOperationException("I conti origine e destinazione devono essere diversi (req. §5.2.2).");
        if (req.Importo <= 0) throw new InvalidOperationException("L'importo del giroconto deve essere positivo.");
        if (string.IsNullOrWhiteSpace(req.Movimento)) throw new InvalidOperationException("Causale movimento obbligatoria.");

        await VerificaContoAttivoAsync(req.ContoOrigineID, scopeUtenteId, ct);
        await VerificaContoAttivoAsync(req.ContoDestinazioneID, scopeUtenteId, ct);
        await VerificaCategoriaAttivaAsync(req.CategoriaID, ct);

        var gid = Guid.NewGuid();
        var dataContabile = req.DataContabile ?? req.DataMovimento;
        _db.CntMovimenti.Add(new CntMovimenti
        {
            Movimento = req.Movimento.Trim(), DataMovimento = req.DataMovimento, DataContabile = dataContabile,
            Importo = -Math.Abs(req.Importo), TipoMovimentoID = TipoGiroconto, GirocontoID = gid,
            CategoriaID = req.CategoriaID, ContoID = req.ContoOrigineID, Note = req.Note, Origine = 1
        });
        _db.CntMovimenti.Add(new CntMovimenti
        {
            Movimento = req.Movimento.Trim(), DataMovimento = req.DataMovimento, DataContabile = dataContabile,
            Importo = Math.Abs(req.Importo), TipoMovimentoID = TipoGiroconto, GirocontoID = gid,
            CategoriaID = req.CategoriaID, ContoID = req.ContoDestinazioneID, Note = req.Note, Origine = 1
        });
        await _db.SaveChangesAsync(ct);
        return gid;
    }

    public async Task EliminaAsync(int movimentoId, int? scopeUtenteId, CancellationToken ct = default)
    {
        var m = await _db.CntMovimenti.FirstOrDefaultAsync(x => x.MovimentoID == movimentoId, ct)
            ?? throw new InvalidOperationException("Movimento non trovato.");
        if (!await ScopeQueries.ContoVisibileAsync(_db, m.ContoID, scopeUtenteId, ct))
            throw new InvalidOperationException("Movimento non visibile all'utente corrente.");
        // Per i giroconti, eliminiamo ENTRAMBE le righe collegate.
        if (m.GirocontoID is { } gid)
        {
            var coppia = await _db.CntMovimenti.Where(x => x.GirocontoID == gid).ToListAsync(ct);
            _db.CntMovimenti.RemoveRange(coppia);
        }
        else
        {
            _db.CntMovimenti.Remove(m);
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task AggiornaCategoriaAsync(int movimentoId, int? categoriaId, string? descrizione, int? scopeUtenteId, CancellationToken ct = default)
    {
        var m = await _db.CntMovimenti.FirstOrDefaultAsync(x => x.MovimentoID == movimentoId, ct)
            ?? throw new InvalidOperationException("Movimento non trovato.");
        if (!await ScopeQueries.ContoVisibileAsync(_db, m.ContoID, scopeUtenteId, ct))
            throw new InvalidOperationException("Movimento non visibile all'utente corrente.");
        // Una categoria disattivata non si può scegliere, ma chi l'aveva già la tiene.
        if (categoriaId is { } cid && cid != m.CategoriaID)
            await VerificaCategoriaAttivaAsync(cid, ct);

        m.Ritoccato = true;
        m.CategoriaID = categoriaId;
        m.Descrizione = string.IsNullOrWhiteSpace(descrizione) ? null : descrizione.Trim();
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<MovimentoDto>> NonCategorizzatiPerKeywordAsync(string keyword, int? scopeUtenteId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return Array.Empty<MovimentoDto>();
        var kw = keyword.Trim();

        var q = from m in _db.CntMovimenti.AsNoTracking()
                join tm in _db.CntMovimentiTipologie on m.TipoMovimentoID equals tm.TipoMovimentoID
                join c in _db.CntConti on m.ContoID equals c.ContoID
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                where m.CategoriaID == null
                      && (EF.Functions.Like(m.Movimento, $"%{kw}%") || (m.Note != null && EF.Functions.Like(m.Note, $"%{kw}%")))
                select new { m, tm, c, b };

        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            q = q.Where(x => contiUtente.Contains(x.c.ContoID));

        return await q.OrderByDescending(x => x.m.DataMovimento).ThenByDescending(x => x.m.MovimentoID)
            .Take(500)
            .Select(x => new MovimentoDto(
                x.m.MovimentoID, x.m.Movimento, x.m.DataMovimento, x.m.DataContabile, x.m.Importo,
                x.m.TipoMovimentoID, x.tm.TipoMovimento, x.m.GirocontoID,
                null, null,
                x.m.ContoID, x.c.Conto,
                x.c.BancaID, x.b != null ? x.b.Banca : null,
                x.m.MovimentoBancarioID, x.m.Note, x.m.Descrizione))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CategoriaSuggeritaDto>> CategorieSuggeriteAsync(int movimentoId, int? scopeUtenteId, CancellationToken ct = default)
    {
        var m = await _db.CntMovimenti.AsNoTracking()
            .Where(x => x.MovimentoID == movimentoId)
            .Select(x => new { x.ContoID, x.Movimento, x.Note })
            .FirstOrDefaultAsync(ct);
        if (m is null) return Array.Empty<CategoriaSuggeritaDto>();

        if (!await ScopeQueries.ContoVisibileAsync(_db, m.ContoID, scopeUtenteId, ct))
            return Array.Empty<CategoriaSuggeritaDto>();

        var testo = $"{m.Movimento} {m.Note}";
        var testoSquash = Squash(testo);

        // Chiavi di match = alias in anagrafica + NOMI delle categorie attive: così
        // "MC DONALD'S" (nome categoria) aggancia "presso McDonalds" nelle note anche
        // senza alias esplicito. Il confronto è normalizzato (solo lettere/cifre).
        var alias = await (from a in _db.CntCategorieAlias.AsNoTracking()
                           join c in _db.CntCategorie.AsNoTracking() on a.CategoriaID equals c.CategoriaID
                           where c.DataFine == null
                           select new { a.CategoriaID, c.Categoria, Chiave = a.Alias })
                          .ToListAsync(ct);
        var nomi = await _db.CntCategorie.AsNoTracking()
            .Where(c => c.DataFine == null)
            .Select(c => new { c.CategoriaID, c.Categoria, Chiave = c.Categoria })
            .ToListAsync(ct);

        return alias.Concat(nomi)
            .Select(x => new { x.CategoriaID, x.Categoria, x.Chiave, ChiaveSquash = Squash(x.Chiave) })
            .Where(x => x.ChiaveSquash.Length >= 2 && ContieneChiave(testo, testoSquash, x.Chiave, x.ChiaveSquash))
            .OrderByDescending(x => x.ChiaveSquash.Length)  // chiave più lunga = più specifica
            .GroupBy(x => x.CategoriaID)                    // una voce per categoria
            .Select(g => g.First())
            .Take(10)
            .Select(x => new CategoriaSuggeritaDto(x.CategoriaID, x.Categoria, x.Chiave))
            .ToList();
    }

    public async Task<IReadOnlyList<MovimentoDto>> NonCategorizzatiPerCategoriaAsync(int categoriaId, int? escludiMovimentoId, int? scopeUtenteId, CancellationToken ct = default)
    {
        // Chiavi = alias della categoria + il suo NOME (match normalizzato, come i suggerimenti).
        var chiavi = await _db.CntCategorieAlias.AsNoTracking()
            .Where(a => a.CategoriaID == categoriaId)
            .Select(a => a.Alias)
            .ToListAsync(ct);
        var nome = await _db.CntCategorie.AsNoTracking()
            .Where(c => c.CategoriaID == categoriaId)
            .Select(c => c.Categoria)
            .FirstOrDefaultAsync(ct);
        if (nome is not null) chiavi.Add(nome);

        var chiaviSq = chiavi
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => (Chiave: k.Trim(), Sq: Squash(k)))
            .Where(k => k.Sq.Length >= 2)
            .ToList();
        if (chiaviSq.Count == 0) return Array.Empty<MovimentoDto>();

        // I non categorizzati sono un insieme contenuto: filtro multi-alias in memoria
        // (LIKE con OR multipli non è componibile in LINQ in modo pulito).
        var q = from m in _db.CntMovimenti.AsNoTracking()
                join tm in _db.CntMovimentiTipologie on m.TipoMovimentoID equals tm.TipoMovimentoID
                join c in _db.CntConti on m.ContoID equals c.ContoID
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                where m.CategoriaID == null
                select new { m, tm, c, b };

        if (escludiMovimentoId is { } escl)
            q = q.Where(x => x.m.MovimentoID != escl);

        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            q = q.Where(x => contiUtente.Contains(x.c.ContoID));

        // 1) Filtro in memoria su una proiezione leggera (solo ID + testi), 2) DTO completi solo per i match.
        var testi = await q.OrderByDescending(x => x.m.DataMovimento).ThenByDescending(x => x.m.MovimentoID)
            .Select(x => new { x.m.MovimentoID, x.m.Movimento, x.m.Note })
            .ToListAsync(ct);
        var ids = testi
            .Where(x =>
            {
                var testo = $"{x.Movimento} {x.Note}";
                var sq = Squash(testo);
                return chiaviSq.Any(k => ContieneChiave(testo, sq, k.Chiave, k.Sq));
            })
            .Take(500)
            .Select(x => x.MovimentoID)
            .ToList();
        if (ids.Count == 0) return Array.Empty<MovimentoDto>();

        return await q.Where(x => ids.Contains(x.m.MovimentoID))
            .OrderByDescending(x => x.m.DataMovimento).ThenByDescending(x => x.m.MovimentoID)
            .Select(x => new MovimentoDto(
                x.m.MovimentoID, x.m.Movimento, x.m.DataMovimento, x.m.DataContabile, x.m.Importo,
                x.m.TipoMovimentoID, x.tm.TipoMovimento, x.m.GirocontoID,
                null, null,
                x.m.ContoID, x.c.Conto,
                x.c.BancaID, x.b != null ? x.b.Banca : null,
                x.m.MovimentoBancarioID, x.m.Note, x.m.Descrizione))
            .ToListAsync(ct);
    }

    /// <summary>Solo lettere/cifre, in maiuscolo: rende il confronto insensibile a spazi,
    /// apostrofi e punteggiatura nelle causali bancarie.</summary>
    private static string Squash(string? s) => TestoBancario.Squash(s);

    /// <summary>
    /// Match di una chiave (alias o nome categoria) nel testo. Chiavi normalizzate lunghe
    /// (≥ 5) usano il "contiene" sul testo normalizzato (così "MC DONALD'S" trova
    /// "McDonalds"); chiavi corte richiedono la parola INTERA nel testo originale per
    /// evitare falsi positivi (es. "ENI" dentro "TELEFONIA").
    /// </summary>
    private static bool ContieneChiave(string testo, string testoSquash, string chiave, string chiaveSquash) =>
        chiaveSquash.Length >= 5
            ? testoSquash.Contains(chiaveSquash, StringComparison.Ordinal)
            : TestoBancario.ContieneParolaIntera(testo, chiave);

    public async Task<int> AssegnaCategoriaMultiplaAsync(int categoriaId, IReadOnlyList<int> movimentiIds, int? scopeUtenteId, CancellationToken ct = default)
    {
        if (movimentiIds is null || movimentiIds.Count == 0) return 0;
        await VerificaCategoriaAttivaAsync(categoriaId, ct);

        var movimenti = await _db.CntMovimenti
            .Where(m => movimentiIds.Contains(m.MovimentoID) && m.CategoriaID == null)
            .ToListAsync(ct);

        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } scopeQ)
        {
            var contiUtente = (await scopeQ.ToListAsync(ct)).ToHashSet();
            movimenti = movimenti.Where(m => contiUtente.Contains(m.ContoID)).ToList();
        }

        foreach (var m in movimenti) { m.CategoriaID = categoriaId; m.Ritoccato = true; }
        await _db.SaveChangesAsync(ct);
        return movimenti.Count;
    }

    // Beneficiario/creditore esplicitato nelle note (bonifici, SDD): "A FAVORE DI X", "BENEF: X",
    // "ORDINANTE: X" (accrediti), "CREDITORE: X". Il nome termina a fine stringa o al successivo
    // campo boilerplate (PER, TRN, CRO, IBAN, NOTE, CAUSALE, ...).
    private static readonly System.Text.RegularExpressions.Regex _rxBeneficiario = new(
        @"(?:A\s+FAVORE\s+DI|BENEFICIARIO|BENEF\.?:?|ORDINANTE:?|CREDITORE:?)\s+(.+?)(?=\s+(?:PER|TRN|CRO|IBAN|BIC|NOTE|CAUSALE|RIF|RIFERIMENTO|MANDATO|COD|DATA|IMPORTO)\b|\s*$)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string? Beneficiario(string causale, string? note)
    {
        // Note prima: nelle causali bancarie generiche il dato utile sta lì.
        foreach (var s in new[] { note, causale })
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var mt = _rxBeneficiario.Match(s);
            if (!mt.Success) continue;

            // Pulizia: spazi multipli, taglio a max 4 parole (i nomi lunghi degradano il raggruppamento).
            var v = System.Text.RegularExpressions.Regex.Replace(mt.Groups[1].Value, @"\s{2,}", " ").Trim();
            var parole = v.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4).ToArray();
            v = string.Join(' ', parole);
            if (v.Length >= 3 && !v.All(char.IsDigit)) return v.ToUpperInvariant();
        }
        return null;
    }

    private static bool TokenSignificativo(string t) => TestoBancario.Significativo(t, ammettiCifre: true);

    /// <summary>
    /// Keyword a BIGRAMMA: primo token significativo + il token immediatamente successivo se
    /// anch'esso significativo (es. "ENEL ENERGIA", "AMAZON PRIME"). Analizza le NOTE per prime:
    /// la causale ("Bonifico in Uscita", "Pagamento POS", ...) è quasi sempre boilerplate.
    /// </summary>
    private static string EstraiKeyword(string causale, string? note)
    {
        foreach (var s in new[] { note, causale })
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var tokens = TestoBancario.Tokenizza(s);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!TokenSignificativo(tokens[i])) continue;
                // Bigramma se il token adiacente è anch'esso significativo.
                if (i + 1 < tokens.Length && TokenSignificativo(tokens[i + 1]))
                    return $"{tokens[i]} {tokens[i + 1]}";
                return tokens[i];
            }
        }
        return "";
    }

    // Merchant dopo "presso": termina a " - " se presente, altrimenti a fine stringa
    // (es. ISP: "... Importo in Euro=25.85 presso McDonalds 38000747").
    private static readonly System.Text.RegularExpressions.Regex _rxPresso =
        new(@"presso\s+(.+?)(?=\s+-\s|\s*$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string? MerchantPresso(string causale, string? note)
    {
        foreach (var s in new[] { note, causale })
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var mt = _rxPresso.Match(s);
            if (!mt.Success) continue;

            var v = System.Text.RegularExpressions.Regex.Replace(mt.Groups[1].Value, @"\s{2,}", " ").Trim();
            // Scarta i codici numerici in coda (numero esercizio, es. "McDonalds 38000747").
            var parole = v.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            while (parole.Count > 0 && parole[^1].All(char.IsDigit)) parole.RemoveAt(parole.Count - 1);
            v = string.Join(' ', parole.Take(4));
            if (v.Length >= 3 && !v.All(char.IsDigit)) return v.ToUpperInvariant();
        }
        return null;
    }

    public async Task<IReadOnlyList<CategoriaPropostaDto>> ProposteCategorieAsync(int? scopeUtenteId, CancellationToken ct = default)
    {
        var baseq = from m in _db.CntMovimenti.AsNoTracking()
                    join c in _db.CntConti on m.ContoID equals c.ContoID
                    where m.CategoriaID == null
                    select new { m.MovimentoID, m.Movimento, m.Note, m.Importo, m.GirocontoID, Conto = c.Conto, m.ContoID };
        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            baseq = baseq.Where(x => contiUtente.Contains(x.ContoID));
        var movs = await baseq.ToListAsync(ct);

        // Nomi già coperti da categorie/alias: non riproporli. Confronto NORMALIZZATO
        // (solo lettere/cifre) così "MCDONALDS" risulta coperto da "MC DONALD'S".
        var nomiCategorie = await _db.CntCategorie.AsNoTracking().Select(c => c.Categoria).ToListAsync(ct);
        var alias = await _db.CntCategorieAlias.AsNoTracking().Select(a => a.Alias).ToListAsync(ct);
        var giaCoperte = new HashSet<string>(nomiCategorie.Concat(alias).Select(Squash), StringComparer.Ordinal);

        // (chiave gruppo, nome visualizzato) per ciascun movimento.
        // Nota: le categorizzazioni "speciali" (bonifici/giroconti fra conti propri,
        // es. UNI/ISP→G&M, ISP→UNI) sono gestite dalle Regole di categorizzazione,
        // non più qui. Questa pagina propone solo merchant/keyword ricorrenti.
        (string Key, string Nome)? Classifica(string causale, string? note, decimal importo, Guid? giroconto, string conto)
        {
            // 1) Merchant "presso X - ".
            var merc = MerchantPresso(causale, note);
            if (merc is not null) return (merc, merc);

            // 2) Beneficiario/creditore esplicito nelle note (bonifici, SDD).
            var ben = Beneficiario(causale, note);
            if (ben is not null) return (ben, ben);

            // 3) Generico: bigramma significativo, note prima della causale.
            var kw = EstraiKeyword(causale, note);
            return kw.Length >= 3 ? (kw, kw) : null;
        }

        var gruppi = new Dictionary<string, (string nome, int n, decimal tot, string esempio, List<int> ids)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in movs)
        {
            var cl = Classifica(m.Movimento, m.Note, m.Importo, m.GirocontoID, m.Conto);
            if (cl is null) continue;
            // Già coperta: nome intero oppure primo token del bigramma (es. "AMAZON PRIME" con categoria "AMAZON").
            if (giaCoperte.Contains(Squash(cl.Value.Nome))) continue;
            var primoToken = cl.Value.Nome.Split(' ', 2)[0];
            if (giaCoperte.Contains(Squash(primoToken))) continue;

            if (!gruppi.TryGetValue(cl.Value.Key, out var g))
                g = (cl.Value.Nome, 0, 0m, m.Note is { Length: > 0 } ? m.Note : m.Movimento, new List<int>());
            g.n++;
            g.tot += Math.Abs(m.Importo);
            g.ids.Add(m.MovimentoID);
            gruppi[cl.Value.Key] = g;
        }

        return gruppi.Values
            .Where(g => g.n >= 2)   // solo ricorrenti
            .OrderByDescending(g => g.n)
            .ThenByDescending(g => g.tot)
            .Take(200)
            .Select(g => new CategoriaPropostaDto(g.nome, g.n, g.tot, g.esempio, g.ids))
            .ToList();
    }

    public async Task<IReadOnlyList<MovimentoDto>> PerIdsAsync(IReadOnlyList<int> ids, int? scopeUtenteId, CancellationToken ct = default)
    {
        if (ids is null || ids.Count == 0) return Array.Empty<MovimentoDto>();

        var q = from m in _db.CntMovimenti.AsNoTracking()
                join tm in _db.CntMovimentiTipologie on m.TipoMovimentoID equals tm.TipoMovimentoID
                join c in _db.CntConti on m.ContoID equals c.ContoID
                join cat in _db.CntCategorie on m.CategoriaID equals cat.CategoriaID into catj
                from cat in catj.DefaultIfEmpty()
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                where ids.Contains(m.MovimentoID)
                select new { m, tm, c, cat, b };

        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            q = q.Where(x => contiUtente.Contains(x.c.ContoID));

        return await q.OrderByDescending(x => x.m.DataMovimento).ThenByDescending(x => x.m.MovimentoID)
            .Select(x => new MovimentoDto(
                x.m.MovimentoID, x.m.Movimento, x.m.DataMovimento, x.m.DataContabile, x.m.Importo,
                x.m.TipoMovimentoID, x.tm.TipoMovimento, x.m.GirocontoID,
                x.m.CategoriaID, x.cat != null ? x.cat.Categoria : null,
                x.m.ContoID, x.c.Conto,
                x.c.BancaID, x.b != null ? x.b.Banca : null,
                x.m.MovimentoBancarioID, x.m.Note, x.m.Descrizione))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SaldoContoDto>> SaldiAsync(int? scopeUtenteId, CancellationToken ct = default)
    {
        var q = from c in _db.CntConti.AsNoTracking()
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                where c.DataFine == null || c.DataFine > DateTime.Now
                select new { c, b };
        if (ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            q = q.Where(x => contiUtente.Contains(x.c.ContoID));
        var conti = await q.Select(x => new { x.c.ContoID, x.c.Conto, x.c.Valuta,
            Banca = x.b != null ? x.b.Banca : null,
            x.c.SaldoBancarioContabile, x.c.SaldoBancarioDisponibile, x.c.DataUltimoAggiornamentoSaldo }).ToListAsync(ct);

        if (conti.Count == 0) return Array.Empty<SaldoContoDto>();
        var ids = conti.Select(c => c.ContoID).ToList();
        var saldi = await _db.CntMovimenti.AsNoTracking()
            .Where(m => ids.Contains(m.ContoID))
            .GroupBy(m => m.ContoID)
            .Select(g => new { ContoID = g.Key, Saldo = g.Sum(m => m.Importo) })
            .ToDictionaryAsync(s => s.ContoID, s => s.Saldo, ct);

        // Ultimo saldo storicizzato per conto (data più recente; a parità di data, ID più alto).
        var storiciRaw = await _db.CntContiSaldiStorico.AsNoTracking()
            .Where(s => ids.Contains(s.ContoID))
            .Select(s => new { s.ContoID, s.DataSaldo, s.SaldoContabile, s.Origine, s.ContoSaldoStoricoID })
            .ToListAsync(ct);
        var ultimoStorico = storiciRaw
            .GroupBy(s => s.ContoID)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.DataSaldo).ThenByDescending(x => x.ContoSaldoStoricoID).First());

        return conti.Select(c =>
        {
            var corrente = saldi.TryGetValue(c.ContoID, out var s) ? s : 0m;
            var diff = c.SaldoBancarioContabile.HasValue ? corrente - c.SaldoBancarioContabile : (decimal?)null;

            decimal? ultimoSaldo = null, diffStorico = null;
            DateTime? dataStorico = null;
            OrigineSaldo? origineStorico = null;
            if (ultimoStorico.TryGetValue(c.ContoID, out var us))
            {
                ultimoSaldo = us.SaldoContabile;
                dataStorico = us.DataSaldo;
                origineStorico = (OrigineSaldo)us.Origine;
                diffStorico = corrente - us.SaldoContabile;
            }

            return new SaldoContoDto(c.ContoID, c.Conto, c.Banca, c.Valuta,
                corrente, c.SaldoBancarioContabile, c.SaldoBancarioDisponibile, c.DataUltimoAggiornamentoSaldo, diff,
                ultimoSaldo, dataStorico, origineStorico, diffStorico);
        }).ToList();
    }

    // ---- helper ----

    private async Task VerificaContoAttivoAsync(int contoId, int? scopeUtenteId, CancellationToken ct)
    {
        var c = await _db.CntConti.FirstOrDefaultAsync(x => x.ContoID == contoId, ct)
            ?? throw new InvalidOperationException("Conto non trovato.");
        if (c.DataFine != null && c.DataFine <= DateTime.Now)
            throw new InvalidOperationException("Conto chiuso: non utilizzabile.");
        if (!await ScopeQueries.ContoVisibileAsync(_db, contoId, scopeUtenteId, ct))
            throw new InvalidOperationException("Conto non visibile all'utente corrente.");
    }

    /// <summary>ID categoria selezionati PIÙ tutti i discendenti (qualsiasi livello).</summary>
    private async Task<HashSet<int>> EspandiDiscendentiAsync(IReadOnlyList<int> radici, CancellationToken ct)
    {
        var rel = await _db.CntCategorie.AsNoTracking()
            .Select(c => new { c.CategoriaID, c.CategoriaPadreID })
            .ToListAsync(ct);
        var figliPerPadre = rel
            .Where(x => x.CategoriaPadreID != null)
            .GroupBy(x => x.CategoriaPadreID!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.CategoriaID).ToList());

        var risultato = new HashSet<int>();
        var stack = new Stack<int>(radici);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!risultato.Add(id)) continue;
            if (figliPerPadre.TryGetValue(id, out var figli))
                foreach (var f in figli) stack.Push(f);
        }
        return risultato;
    }

    private async Task VerificaCategoriaAttivaAsync(int categoriaId, CancellationToken ct)
    {
        var c = await _db.CntCategorie.FirstOrDefaultAsync(x => x.CategoriaID == categoriaId, ct)
            ?? throw new InvalidOperationException("Categoria non trovata.");
        if (c.DataFine != null && c.DataFine <= DateTime.Now)
            throw new InvalidOperationException("Categoria disattivata: non utilizzabile.");
    }
}
