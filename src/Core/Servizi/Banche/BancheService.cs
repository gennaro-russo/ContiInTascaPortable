
using ContiInTasca.Model.Entities;
using ContiInTasca.Shared.Banche;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Banche;

public interface IBancheService
{
    Task<IReadOnlyList<BancaDto>> ListaAsync(RicercaBancheRequest filtro, CancellationToken ct = default);
    Task<int> CreaAsync(CreaBancaRequest req, CancellationToken ct = default);
    Task ModificaAsync(ModificaBancaRequest req, CancellationToken ct = default);
    /// <summary>Eliminazione FISICA. Vietata se ci sono conti collegati.</summary>
    Task EliminaAsync(int bancaId, CancellationToken ct = default);
}

public sealed class BancheService : IBancheService
{
    private readonly ContiInTascaDbContext _db;
    public BancheService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<BancaDto>> ListaAsync(RicercaBancheRequest filtro, CancellationToken ct = default)
    {
        var q = from b in _db.CntBanche.AsNoTracking()
                select new { b, indirizzo = (string?)null };
        if (!string.IsNullOrWhiteSpace(filtro.Ricerca))
        {
            var t = filtro.Ricerca.Trim();
            q = q.Where(x => EF.Functions.Like(x.b.Banca, $"%{t}%")
                          || (x.indirizzo != null && EF.Functions.Like(x.indirizzo, $"%{t}%")));
        }
        return await q.OrderBy(x => x.b.Banca)
            .Select(x => new BancaDto(x.b.BancaID, x.b.Banca, x.b.IndirizzoID, x.indirizzo))
            .ToListAsync(ct);
    }

    public async Task<int> CreaAsync(CreaBancaRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Banca))
            throw new InvalidOperationException("Descrizione banca obbligatoria.");
        var b = new CntBanche { Banca = req.Banca.Trim(), IndirizzoID = req.IndirizzoID };
        _db.CntBanche.Add(b);
        await _db.SaveChangesAsync(ct);
        return b.BancaID;
    }

    public async Task ModificaAsync(ModificaBancaRequest req, CancellationToken ct = default)
    {
        var b = await _db.CntBanche.FirstOrDefaultAsync(x => x.BancaID == req.BancaID, ct)
            ?? throw new InvalidOperationException("Banca non trovata.");
        b.Banca = req.Banca.Trim();
        b.IndirizzoID = req.IndirizzoID;
        await _db.SaveChangesAsync(ct);
    }

    public async Task EliminaAsync(int bancaId, CancellationToken ct = default)
    {
        var b = await _db.CntBanche.FirstOrDefaultAsync(x => x.BancaID == bancaId, ct)
            ?? throw new InvalidOperationException("Banca non trovata.");
        if (await _db.CntConti.AnyAsync(c => c.BancaID == bancaId, ct))
            throw new InvalidOperationException("Banca con conti associati: non eliminabile.");
        _db.CntBanche.Remove(b);
        await _db.SaveChangesAsync(ct);
    }
}
