
using ContiInTasca.Model.Entities;
using ContiInTasca.Shared.Categorie;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Categorie;

public interface ICategorieService
{
    Task<IReadOnlyList<CategoriaDto>> ListaAsync(RicercaCategorieRequest filtro, CancellationToken ct = default);
    Task<int> CreaAsync(CreaCategoriaRequest req, CancellationToken ct = default);
    Task ModificaAsync(ModificaCategoriaRequest req, CancellationToken ct = default);
    /// <summary>Eliminazione LOGICA (DataFine = ora).</summary>
    Task DisattivaAsync(int categoriaId, CancellationToken ct = default);

    Task<IReadOnlyList<CategoriaAliasDto>> AliasAsync(int categoriaId, CancellationToken ct = default);
    Task<int> AssociaAliasAsync(AssociaAliasRequest req, CancellationToken ct = default);
    Task RimuoviAliasAsync(int categoriaAliasId, CancellationToken ct = default);
}

public sealed class CategorieService : ICategorieService
{
    private readonly ContiInTascaDbContext _db;
    public CategorieService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<CategoriaDto>> ListaAsync(RicercaCategorieRequest filtro, CancellationToken ct = default)
    {
        var raw = await (from c in _db.CntCategorie.AsNoTracking()
                         join p in _db.CntCategorie on c.CategoriaPadreID equals p.CategoriaID into pj
                         from p in pj.DefaultIfEmpty()
                         select new { c, padre = p }).ToListAsync(ct);

        // Costruisco i percorsi gerarchici in memoria (struttura piccola: poche centinaia).
        var byId = raw.ToDictionary(x => x.c.CategoriaID, x => x.c);
        string PercorsoCat(CntCategorie cat)
        {
            var stack = new Stack<string>();
            var cur = cat;
            int sicurezza = 0;
            while (cur != null && sicurezza++ < 50)
            {
                stack.Push(cur.Categoria);
                if (cur.CategoriaPadreID is null) break;
                byId.TryGetValue(cur.CategoriaPadreID.Value, out cur!);
            }
            return string.Join(" > ", stack);
        }

        // Filtro testuale: se il termine combacia con una categoria PADRE, mostra anche tutti
        // i suoi discendenti (es. "Bar" → Bar, Gelaterie, PELLICANO).
        HashSet<int>? consentiti = null;
        if (!string.IsNullOrWhiteSpace(filtro.Ricerca))
        {
            var t = filtro.Ricerca.Trim();
            var figliPerPadre = raw.Where(x => x.c.CategoriaPadreID != null)
                .GroupBy(x => x.c.CategoriaPadreID!.Value)
                .ToDictionary(g => g.Key, g => g.Select(z => z.c.CategoriaID).ToList());
            consentiti = new HashSet<int>();
            var stack = new Stack<int>(raw
                .Where(x => x.c.Categoria.Contains(t, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.c.CategoriaID));
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!consentiti.Add(id)) continue;
                if (figliPerPadre.TryGetValue(id, out var f)) foreach (var c in f) stack.Push(c);
            }
        }

        var attiveOnly = !filtro.IncludiDisattivate;
        var query = raw.Where(x =>
            (!attiveOnly || x.c.DataFine == null || x.c.DataFine > DateTime.Now) &&
            (consentiti is null || consentiti.Contains(x.c.CategoriaID)));

        return query
            .Select(x => new CategoriaDto(x.c.CategoriaID, x.c.Categoria, x.c.CategoriaPadreID,
                x.padre != null ? x.padre.Categoria : null, PercorsoCat(x.c), x.c.DataInizio, x.c.DataFine))
            .OrderBy(d => d.PercorsoGerarchico)
            .ToList();
    }

    public async Task<int> CreaAsync(CreaCategoriaRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Categoria))
            throw new InvalidOperationException("Descrizione categoria obbligatoria.");

        if (req.CategoriaPadreID is not null &&
            !await _db.CntCategorie.AnyAsync(c => c.CategoriaID == req.CategoriaPadreID, ct))
            throw new InvalidOperationException("Categoria padre non trovata.");

        // Shortcut gerarchia: "A > B > C" crea (o riusa) A sotto il padre, poi B sotto A, poi C sotto B.
        // Restituisce l'ID dell'ULTIMA (la foglia). Con un solo livello = comportamento classico.
        var parti = req.Categoria.Split('>', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parti.Length == 0)
            throw new InvalidOperationException("Descrizione categoria obbligatoria.");

        // Singolo livello: errore se duplicato (req. §4.0.1).
        if (parti.Length == 1)
        {
            var nome = parti[0];
            bool duplicato = req.CategoriaPadreID is null
                ? await _db.CntCategorie.AnyAsync(c => c.CategoriaPadreID == null && EF.Uguali(c.Categoria, nome) && c.DataFine == null, ct)
                : await _db.CntCategorie.AnyAsync(c => c.CategoriaPadreID == req.CategoriaPadreID && EF.Uguali(c.Categoria, nome) && c.DataFine == null, ct);
            if (duplicato) throw new InvalidOperationException("Categoria già presente per lo stesso padre.");

            var nuova = new CntCategorie { Categoria = nome, CategoriaPadreID = req.CategoriaPadreID, DataInizio = req.DataInizio };
            _db.CntCategorie.Add(nuova);
            await _db.SaveChangesAsync(ct);
            return nuova.CategoriaID;
        }

        // Catena: find-or-create per ogni livello (idempotente).
        int? padre = req.CategoriaPadreID;
        int leaf = 0;
        foreach (var nome in parti)
        {
            var esistente = padre is null
                ? await _db.CntCategorie.FirstOrDefaultAsync(c => c.CategoriaPadreID == null && EF.Uguali(c.Categoria, nome) && c.DataFine == null, ct)
                : await _db.CntCategorie.FirstOrDefaultAsync(c => c.CategoriaPadreID == padre && EF.Uguali(c.Categoria, nome) && c.DataFine == null, ct);

            if (esistente is null)
            {
                esistente = new CntCategorie { Categoria = nome, CategoriaPadreID = padre, DataInizio = req.DataInizio };
                _db.CntCategorie.Add(esistente);
                await _db.SaveChangesAsync(ct);
            }
            padre = esistente.CategoriaID;
            leaf = esistente.CategoriaID;
        }
        return leaf;
    }

    public async Task ModificaAsync(ModificaCategoriaRequest req, CancellationToken ct = default)
    {
        var c = await _db.CntCategorie.FirstOrDefaultAsync(x => x.CategoriaID == req.CategoriaID, ct)
            ?? throw new InvalidOperationException("Categoria non trovata.");

        // Rinomina SOLO se richiesta esplicitamente (null/vuoto = descrizione invariata).
        if (!string.IsNullOrWhiteSpace(req.Categoria))
        {
            var nome = req.Categoria.Trim();
            // Nessun duplicato attivo con lo stesso nome sotto lo stesso padre.
            var padreCorrente = req.CambiaPadre ? req.CategoriaPadreID : c.CategoriaPadreID;
            var duplicato = await _db.CntCategorie.AnyAsync(x =>
                x.CategoriaID != c.CategoriaID && x.CategoriaPadreID == padreCorrente &&
                EF.Uguali(x.Categoria, nome) && x.DataFine == null, ct);
            if (duplicato) throw new InvalidOperationException("Categoria già presente per lo stesso padre.");
            c.Categoria = nome;
        }

        // Cambio padre SOLO se richiesto esplicitamente.
        if (req.CambiaPadre)
        {
            if (req.CategoriaPadreID == req.CategoriaID)
                throw new InvalidOperationException("Una categoria non può avere se stessa come padre.");

            // Anti-ciclo: il nuovo padre non deve essere un discendente.
            if (req.CategoriaPadreID is not null)
            {
                if (!await _db.CntCategorie.AnyAsync(x => x.CategoriaID == req.CategoriaPadreID, ct))
                    throw new InvalidOperationException("Categoria padre non trovata.");
                var discendenti = await DiscendentiAsync(req.CategoriaID, ct);
                if (discendenti.Contains(req.CategoriaPadreID.Value))
                    throw new InvalidOperationException("Il nuovo padre è un discendente della categoria: ciclo non ammesso.");
            }
            c.CategoriaPadreID = req.CategoriaPadreID;
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task DisattivaAsync(int categoriaId, CancellationToken ct = default)
    {
        var c = await _db.CntCategorie.FirstOrDefaultAsync(x => x.CategoriaID == categoriaId, ct)
            ?? throw new InvalidOperationException("Categoria non trovata.");

        // Riferimenti che impediscono la cancellazione fisica (FK senza cascata).
        var inUso = await _db.CntMovimenti.AnyAsync(m => m.CategoriaID == categoriaId, ct)
                    || await _db.CntCategorie.AnyAsync(x => x.CategoriaPadreID == categoriaId, ct)
                    || await _db.CntSpeseRicorrenti.AnyAsync(r => r.CategoriaID == categoriaId, ct)
                    || await _db.CntRegoleCategorizzazione.AnyAsync(r => r.CategoriaID == categoriaId, ct);

        // Categoria mai usata e senza sotto-categorie → CANCELLAZIONE FISICA (rimuove anche i suoi alias).
        if (!inUso)
        {
            var alias = await _db.CntCategorieAlias.Where(a => a.CategoriaID == categoriaId).ToListAsync(ct);
            if (alias.Count > 0) _db.CntCategorieAlias.RemoveRange(alias);
            _db.CntCategorie.Remove(c);
            await _db.SaveChangesAsync(ct);
            return;
        }

        // Altrimenti disattivazione LOGICA.
        if (c.DataFine != null && c.DataFine <= DateTime.Now) return;
        c.DataFine = DateTime.Now;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CategoriaAliasDto>> AliasAsync(int categoriaId, CancellationToken ct = default)
    {
        // NB: l'ORDER BY va sulla colonna dell'ENTITÀ (a.Alias) PRIMA della proiezione nel record.
        // Ordinare sul membro del DTO costruito via costruttore non è traducibile da EF Core.
        var q = from a in _db.CntCategorieAlias.AsNoTracking()
                join c in _db.CntCategorie on a.CategoriaID equals c.CategoriaID
                where a.CategoriaID == categoriaId
                orderby a.Alias
                select new CategoriaAliasDto(a.CategoriaAliasID, a.CategoriaID, c.Categoria, a.Alias);
        return await q.ToListAsync(ct);
    }

    public async Task<int> AssociaAliasAsync(AssociaAliasRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Alias)) throw new InvalidOperationException("Alias obbligatorio.");
        var alias = req.Alias.Trim();
        if (!await _db.CntCategorie.AnyAsync(c => c.CategoriaID == req.CategoriaID, ct))
            throw new InvalidOperationException("Categoria non trovata.");
        if (await _db.CntCategorieAlias.AnyAsync(a => EF.Uguali(a.Alias, alias), ct))
            throw new InvalidOperationException("Alias già presente (univoco).");

        var a = new CntCategorieAlias { CategoriaID = req.CategoriaID, Alias = alias };
        _db.CntCategorieAlias.Add(a);
        await _db.SaveChangesAsync(ct);
        return a.CategoriaAliasID;
    }

    public async Task RimuoviAliasAsync(int categoriaAliasId, CancellationToken ct = default)
    {
        var a = await _db.CntCategorieAlias.FirstOrDefaultAsync(x => x.CategoriaAliasID == categoriaAliasId, ct);
        if (a is null) return;
        _db.CntCategorieAlias.Remove(a);
        await _db.SaveChangesAsync(ct);
    }

    // ---- helper ----

    private async Task<HashSet<int>> DiscendentiAsync(int radiceId, CancellationToken ct)
    {
        // BFS sui figli (la gerarchia è ricorsiva).
        var risultato = new HashSet<int>();
        var queue = new Queue<int>(); queue.Enqueue(radiceId);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            var figli = await _db.CntCategorie.AsNoTracking().Where(c => c.CategoriaPadreID == id).Select(c => c.CategoriaID).ToListAsync(ct);
            foreach (var f in figli)
                if (risultato.Add(f)) queue.Enqueue(f);
        }
        return risultato;
    }
}
