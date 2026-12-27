
using ContiInTasca.Service.Tags;
using ContiInTasca.Shared.Andamento;
using ContiInTasca.Shared.Dashboard;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Andamento;

public interface IAndamentoService
{
    /// <summary><paramref name="utenteCorrenteId"/> determina i tag visibili (filtro e riepilogo per tag).</summary>
    Task<AndamentoAvanzatoDto> GetAsync(FiltroAndamentoRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct = default);
}

public sealed class AndamentoService : IAndamentoService
{
    private readonly ContiInTascaDbContext _db;
    public AndamentoService(ContiInTascaDbContext db) => _db = db;

    public async Task<AndamentoAvanzatoDto> GetAsync(FiltroAndamentoRequest filtro, int? scopeUtenteId, int? utenteCorrenteId, CancellationToken ct = default)
    {
        var dataDa = filtro.DataDa.Date;
        var dataA  = filtro.DataA.Date;

        // Conti visibili all'utente (scoped o tutti)
        var contiVisibili = ContiVisibili(scopeUtenteId);

        // Applica ulteriore filtro per conti selezionati
        var contiQuery = (filtro.ContiIds is { Count: > 0 } cids)
            ? contiVisibili.Where(id => cids.Contains(id))
            : contiVisibili;

        // Movimenti nel periodo, nei conti selezionati
        var movQuery = _db.CntMovimenti.AsNoTracking()
            .Where(m => contiQuery.Contains(m.ContoID)
                     && m.DataMovimento >= dataDa
                     && m.DataMovimento <= dataA);

        // Filtro categorie (solo se specificato). Se si seleziona una MACRO-categoria, include
        // automaticamente TUTTE le sotto-categorie discendenti (a qualsiasi livello).
        if (filtro.CategorieIds is { Count: > 0 } cats)
        {
            var categorieEspanse = await EspandiDiscendentiAsync(cats, ct);
            movQuery = movQuery.Where(m => m.CategoriaID != null && categorieEspanse.Contains(m.CategoriaID.Value));
        }

        // Filtro TAG (OR): movimenti con almeno uno dei tag selezionati (solo tag visibili).
        var tagVisibili = TagQueries.IdVisibili(_db, utenteCorrenteId);
        if (filtro.TagIds is { Count: > 0 } tagSel)
        {
            var tagIds = await tagVisibili.Where(id => tagSel.Contains(id)).ToListAsync(ct);
            var conTag = _db.CntMovimentiTag.AsNoTracking().Where(mt => tagIds.Contains(mt.TagID)).Select(mt => mt.MovimentoID).ToHashSet();
            movQuery = movQuery.Where(m => conTag.Contains(m.MovimentoID));
        }

        movQuery = movQuery.ToList();   // i filtri si valutano una volta sola

        // 1) Andamento giornaliero (dati grezzi: SOLO i giorni con movimenti).
        var puntiRaw = await movQuery
            .GroupBy(m => m.DataMovimento.Date)
            .Select(g => new
            {
                Giorno  = g.Key,
                Entrate = g.Where(x => x.Importo > 0).Sum(x => (decimal?)x.Importo) ?? 0m,
                Uscite  = g.Where(x => x.Importo < 0).Sum(x => (decimal?)x.Importo) ?? 0m
            })
            .ToListAsync(ct);

        // Totali calcolati direttamente dai dati grezzi: NON dipendono dall'espansione del grafico,
        // quindi restano corretti qualunque sia l'ampiezza del periodo.
        var totEntrate = puntiRaw.Sum(p => p.Entrate);
        var totUscite  = puntiRaw.Sum(p => Math.Abs(p.Uscite));

        // Bucket ADATTIVO per il grafico: un punto al giorno se il periodo è breve, altrimenti si
        // raggruppa (settimane/mesi/…) così da non generare MAI più di ~370 punti. Senza questo,
        // selezionando una data molto vecchia si producevano centinaia di migliaia di punti, con
        // payload enorme e crash del processo di rendering del grafico lato client.
        var giorniTot = Math.Max(1, (int)(dataA - dataDa).TotalDays + 1);
        int passo = Math.Max(1, (int)Math.Ceiling(giorniTot / 370.0));
        int nBucket = (giorniTot + passo - 1) / passo;

        var acc = new (decimal Entrate, decimal Uscite)[nBucket];
        foreach (var p in puntiRaw)
        {
            int idx = (int)(p.Giorno - dataDa).TotalDays / passo;
            if (idx < 0 || idx >= nBucket) continue; // sicurezza (giorni fuori range)
            acc[idx] = (acc[idx].Entrate + p.Entrate, acc[idx].Uscite + p.Uscite);
        }

        var punti = Enumerable.Range(0, nBucket)
            .Select(i => new PuntoAndamentoAvanzatoDto(
                dataDa.AddDays((double)i * passo), acc[i].Entrate, Math.Abs(acc[i].Uscite)))
            .ToList();

        // 2) Per conto
        var perContoRaw = await (
            from c in _db.CntConti.AsNoTracking()
            where contiQuery.Contains(c.ContoID)
            join m in movQuery on c.ContoID equals m.ContoID into mj
            from m in mj.DefaultIfEmpty()
            group new { c, m } by new { c.ContoID, c.Conto } into g
            select new
            {
                g.Key.ContoID,
                g.Key.Conto,
                Entrate = g.Where(x => x.m != null && x.m.Importo > 0).Sum(x => (decimal?)x.m!.Importo) ?? 0m,
                Uscite  = g.Where(x => x.m != null && x.m.Importo < 0).Sum(x => (decimal?)x.m!.Importo) ?? 0m
            }).ToListAsync(ct);

        var perConto = perContoRaw
            .Select(x => new RiepilogoContoDto(x.ContoID, x.Conto, x.Entrate, Math.Abs(x.Uscite)))
            .OrderBy(x => x.Conto)
            .ToList();

        // 3) Per categoria
        var categorie = await _db.CntCategorie.AsNoTracking()
            .Select(c => new { c.CategoriaID, c.Categoria })
            .ToDictionaryAsync(c => c.CategoriaID, c => c.Categoria, ct);

        var perCatRaw = await movQuery
            .Where(m => m.CategoriaID != null && m.Importo < 0)
            .GroupBy(m => m.CategoriaID!.Value)
            .Select(g => new
            {
                CategoriaID = g.Key,
                Importo     = g.Sum(x => (decimal?)x.Importo) ?? 0m
            })
            .ToListAsync(ct);

        var perCategoria = perCatRaw
            .Select(x => new RiepilogoCategoriaDto(
                x.CategoriaID,
                categorie.TryGetValue(x.CategoriaID, out var n) ? n : "(?)",
                Math.Abs(x.Importo)))
            .OrderByDescending(x => x.Importo)
            .ToList();

        // 4) Torte per categoria (radice e 2° livello) sul periodo/filtri correnti — come in dashboard.
        var catGerarchia = await _db.CntCategorie.AsNoTracking()
            .Select(c => new { c.CategoriaID, c.Categoria, c.CategoriaPadreID })
            .ToListAsync(ct);
        var catById = catGerarchia.ToDictionary(x => x.CategoriaID);

        var aggrMovCat = await movQuery
            .Where(m => m.CategoriaID != null && m.Importo < 0 && m.GirocontoID == null)   // solo spese, come dice il titolo
            .GroupBy(m => m.CategoriaID!.Value)
            .Select(g => new { CategoriaID = g.Key, Importo = g.Sum(x => (decimal?)Math.Abs(x.Importo)) ?? 0m })
            .ToListAsync(ct);

        // Percorso radice→categoria (lista di ID) per ogni categoria.
        List<int> Percorso(int id)
        {
            var lista = new List<int>();
            var c = id; var guard = 0;
            while (guard++ < 64 && catById.TryGetValue(c, out var cc))
            {
                lista.Add(c);
                if (cc.CategoriaPadreID is int p) c = p; else break;
            }
            lista.Reverse(); // root → categoria
            return lista;
        }

        // Le torte sono RELATIVE alla categoria selezionata (se ne è selezionata esattamente una):
        // - "padre": suddivisione per i figli DIRETTI della selezione (livello n-1);
        // - "2° livello": suddivisione per i nipoti della selezione (livello n-2).
        // Senza selezione: livelli assoluti (radici e 2° livello), come prima.
        int? selezione = filtro.CategorieIds is { Count: 1 } ? filtro.CategorieIds[0] : (int?)null;
        int baseDepth = selezione is { } sid && catById.ContainsKey(sid) ? Percorso(sid).Count - 1 : -1;
        int target1 = baseDepth + 1;
        int target2 = baseDepth + 2;

        var liv1 = new Dictionary<int, decimal>();
        var liv2 = new Dictionary<int, decimal>();
        foreach (var x in aggrMovCat)
        {
            var p = Percorso(x.CategoriaID);
            if (p.Count > target1) liv1[p[target1]] = liv1.GetValueOrDefault(p[target1]) + x.Importo;
            if (p.Count > target2) liv2[p[target2]] = liv2.GetValueOrDefault(p[target2]) + x.Importo;
        }

        var spesePadre = liv1
            .Select(kv => new FettaCategoriaDto(kv.Key, catById.TryGetValue(kv.Key, out var c) ? c.Categoria : "(?)", kv.Value))
            .OrderByDescending(f => f.Importo).ToList();
        var speseLiv2 = liv2
            .Select(kv => new FettaCategoriaDto(kv.Key, catById.TryGetValue(kv.Key, out var c) ? c.Categoria : "(?)", kv.Value))
            .OrderByDescending(f => f.Importo).ToList();

        // 5) Per tag (un movimento con più tag conta in ciascuno).
        var perTagRaw = await (
            from m in movQuery
            join mt in _db.CntMovimentiTag on m.MovimentoID equals mt.MovimentoID
            join t in _db.CntTag on mt.TagID equals t.TagID
            where tagVisibili.Contains(t.TagID)
            group m by new { t.TagID, t.Tag, t.Colore } into g
            select new
            {
                g.Key.TagID,
                g.Key.Tag,
                g.Key.Colore,
                N = g.Count(),
                Entrate = g.Sum(x => x.Importo > 0 ? x.Importo : 0m),
                Uscite = g.Sum(x => x.Importo < 0 ? x.Importo : 0m)
            }).ToListAsync(ct);
        var perTag = perTagRaw
            .Select(x => new RiepilogoTagDto(x.TagID, x.Tag, x.Colore, x.N, x.Entrate, Math.Abs(x.Uscite)))
            .OrderByDescending(x => x.Uscite).ThenBy(x => x.Tag)
            .ToList();

        return new AndamentoAvanzatoDto(punti, totEntrate, totUscite, perConto, perCategoria, spesePadre, speseLiv2, perTag);
    }

    /// <summary>Restituisce gli ID categoria selezionati PIÙ tutti i loro discendenti (a ogni livello).</summary>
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

    private IEnumerable<int> ContiVisibili(int? scopeUtenteId) =>
        Common.ScopeQueries.ContiVisibili(_db, scopeUtenteId) ?? _db.CntConti.AsNoTracking().Select(c => c.ContoID);
}
