
using ContiInTasca.Shared.Dashboard;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Dashboard;

public interface IDashboardService
{
    Task<DashboardDto> GetAsync(int? scopeUtenteId, CancellationToken ct = default);
}

public sealed class DashboardService : IDashboardService
{
    private readonly ContiInTascaDbContext _db;
    public DashboardService(ContiInTascaDbContext db) => _db = db;

    public async Task<DashboardDto> GetAsync(int? scopeUtenteId, CancellationToken ct = default)
    {
        var contiVisibili = ContiVisibili(scopeUtenteId);
        var movimenti = _db.CntMovimenti.AsNoTracking().Where(m => contiVisibili.Contains(m.ContoID));

        // 1) Bilancio totale (req. §8.1)
        var entrateTot = await movimenti.Where(m => m.Importo > 0).SumAsync(m => (decimal?)m.Importo, ct) ?? 0m;
        var usciteTot  = await movimenti.Where(m => m.Importo < 0).SumAsync(m => (decimal?)m.Importo, ct) ?? 0m;
        var bilancio = new BilancioDto(entrateTot, Math.Abs(usciteTot));

        // 2) Bilancio per conto (req. §8.2)
        var perConto = await (from c in _db.CntConti.AsNoTracking()
                              where contiVisibili.Contains(c.ContoID)
                              join m in _db.CntMovimenti.AsNoTracking() on c.ContoID equals m.ContoID into mj
                              from m in mj.DefaultIfEmpty()
                              group new { c, m } by new { c.ContoID, c.Conto } into g
                              select new BilancioContoDto(
                                  g.Key.ContoID, g.Key.Conto,
                                  g.Where(x => x.m != null && x.m.Importo > 0).Sum(x => (decimal?)x.m!.Importo) ?? 0m,
                                  Math.Abs(g.Where(x => x.m != null && x.m.Importo < 0).Sum(x => (decimal?)x.m!.Importo) ?? 0m))).ToListAsync(ct);

        // 3) Andamento 31 giorni (req. §8.3)
        var inizio = DateTime.Today.AddDays(-30);
        var puntiRaw = await movimenti
            .Where(m => m.DataMovimento >= inizio)
            .GroupBy(m => m.DataMovimento.Date)
            .Select(g => new
            {
                Giorno = g.Key,
                Entrate = g.Where(x => x.Importo > 0).Sum(x => (decimal?)x.Importo) ?? 0m,
                Uscite  = Math.Abs(g.Where(x => x.Importo < 0).Sum(x => (decimal?)x.Importo) ?? 0m)
            })
            .ToListAsync(ct);
        var mappa = puntiRaw.ToDictionary(p => p.Giorno, p => p);
        var punti = Enumerable.Range(0, 31)
            .Select(d => inizio.AddDays(d))
            .Select(g => mappa.TryGetValue(g, out var v)
                ? new PuntoAndamentoDto(g, v.Entrate, v.Uscite)
                : new PuntoAndamentoDto(g, 0m, 0m))
            .ToList();

        // 4) Ultimo import bancario: solo con Open Banking, che qui non c'è.
        var risultatiUltimi = new List<UltimoImportDto>();

        // 5) Pie per categoria padre (req. utente §2.2)
        // 6) Pie per categoria di 2° livello (req. utente §2.3)
        //    Logica: aggreghiamo l'ABS(importo) di tutti i movimenti dei conti visibili che hanno
        //    una categoria associata. La gerarchia delle categorie e' a >=2 livelli (CategoriaPadreID).
        var categorie = await _db.CntCategorie.AsNoTracking()
            .Select(c => new { c.CategoriaID, c.Categoria, c.CategoriaPadreID })
            .ToListAsync(ct);
        var categorieById = categorie.ToDictionary(x => x.CategoriaID);

        // Limitato agli ultimi ~32 giorni, come gli altri grafici/report della dashboard.
        var aggrMovCat = await movimenti
            .Where(m => m.CategoriaID != null && m.DataMovimento >= inizio && m.Importo < 0 && m.GirocontoID == null)   // solo spese
            .GroupBy(m => m.CategoriaID!.Value)
            .Select(g => new { CategoriaID = g.Key, Importo = g.Sum(x => (decimal?)Math.Abs(x.Importo)) ?? 0m })
            .ToListAsync(ct);

        // Risolvi la "radice" (padre senza padre) per ogni categoria
        int Radice(int catId)
        {
            var corrente = catId;
            var guard = 0;
            while (guard++ < 64 && categorieById.TryGetValue(corrente, out var c) && c.CategoriaPadreID is int p)
                corrente = p;
            return corrente;
        }

        // Risolvi la categoria di "2° livello" (figlio diretto della radice). Se la categoria È la radice,
        // viene considerata come categoria di 2° livello di se stessa per non perdere il movimento.
        int Livello2(int catId)
        {
            var corrente = catId;
            var prec = corrente;
            var guard = 0;
            while (guard++ < 64 && categorieById.TryGetValue(corrente, out var c) && c.CategoriaPadreID is int p)
            { prec = corrente; corrente = p; }
            // corrente = radice; prec = secondo livello (o la stessa radice se non c'è gerarchia)
            return prec;
        }

        var perRadice = aggrMovCat
            .GroupBy(x => Radice(x.CategoriaID))
            .Select(g => new FettaCategoriaDto(
                g.Key,
                categorieById.TryGetValue(g.Key, out var c) ? c.Categoria : "(?)",
                g.Sum(x => x.Importo)))
            .OrderByDescending(f => f.Importo)
            .ToList();

        var perLiv2 = aggrMovCat
            .GroupBy(x => Livello2(x.CategoriaID))
            .Select(g => new FettaCategoriaDto(
                g.Key,
                categorieById.TryGetValue(g.Key, out var c) ? c.Categoria : "(?)",
                g.Sum(x => x.Importo)))
            .OrderByDescending(f => f.Importo)
            .ToList();

        // Periodo coperto dalle spese categorizzate (per mostrarlo sui grafici a torta).
        var periodo = await movimenti
            .Where(m => m.CategoriaID != null && m.DataMovimento >= inizio && m.Importo < 0 && m.GirocontoID == null)   // solo spese
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Min = g.Min(m => (DateTime?)m.DataMovimento),
                Max = g.Max(m => (DateTime?)m.DataMovimento)
            })
            .FirstOrDefaultAsync(ct);

        // Movimenti SENZA categoria (tutti, non solo ultimi 32gg): da categorizzare.
        var senzaCategoria = await movimenti.CountAsync(m => m.CategoriaID == null, ct);

        return new DashboardDto(bilancio, perConto, punti, risultatiUltimi, perRadice, perLiv2,
            periodo?.Min, periodo?.Max, senzaCategoria);
    }

    private IEnumerable<int> ContiVisibili(int? scopeUtenteId) =>
        Common.ScopeQueries.ContiVisibili(_db, scopeUtenteId) ?? _db.CntConti.AsNoTracking().Select(c => c.ContoID);
}
