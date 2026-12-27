
using ContiInTasca.Model.Entities;
using ContiInTasca.Shared.TipologieConti;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.TipologieConti;

public interface ITipologieContiService
{
    Task<IReadOnlyList<ContoTipologiaDto>> ListaAsync(RicercaTipologieContiRequest filtro, CancellationToken ct = default);
    Task<int> CreaAsync(CreaTipologiaContoRequest req, CancellationToken ct = default);
    Task ModificaAsync(ModificaTipologiaContoRequest req, CancellationToken ct = default);
    /// <summary>Eliminazione LOGICA (DataFine = ora). Vietata se collegata a conti attivi.</summary>
    Task DisattivaAsync(int tipologiaId, CancellationToken ct = default);
}

public sealed class TipologieContiService : ITipologieContiService
{
    private readonly ContiInTascaDbContext _db;
    public TipologieContiService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<ContoTipologiaDto>> ListaAsync(RicercaTipologieContiRequest filtro, CancellationToken ct = default)
    {
        var q = from t in _db.CntContiTipologie.AsNoTracking()
                select new { t, tipoBanc = t.IsContoBancario ? "Conto bancario" : null };
        if (!string.IsNullOrWhiteSpace(filtro.Ricerca))
            q = q.Where(x => EF.Functions.Like(x.t.ContoTipologia, $"%{filtro.Ricerca.Trim()}%"));
        return await q.OrderBy(x => x.t.ContoTipologia)
            .Select(x => new ContoTipologiaDto(
                x.t.ContoTipologiaID, x.t.ContoTipologia, x.t.IsContoBancario,
                x.t.ContoBancarioTipologiaID, x.tipoBanc, x.t.DataInizio, x.t.DataFine))
            .ToListAsync(ct);
    }

    public async Task<int> CreaAsync(CreaTipologiaContoRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.ContoTipologia))
            throw new InvalidOperationException("Descrizione tipologia obbligatoria.");
        if (req.IsContoBancario && req.ContoBancarioTipologiaID is null)
            throw new InvalidOperationException("Per i conti bancari indicare la tipologia conto bancario.");
        if (await _db.CntContiTipologie.AnyAsync(t => EF.Uguali(t.ContoTipologia, req.ContoTipologia) && t.DataFine == null, ct))
            throw new InvalidOperationException("Tipologia già esistente e attiva.");

        var t = new CntContiTipologie
        {
            ContoTipologia = req.ContoTipologia.Trim(),
            IsContoBancario = req.IsContoBancario,
            ContoBancarioTipologiaID = req.IsContoBancario ? req.ContoBancarioTipologiaID : null,
            DataInizio = req.DataInizio
        };
        _db.CntContiTipologie.Add(t);
        await _db.SaveChangesAsync(ct);
        return t.ContoTipologiaID;
    }

    public async Task ModificaAsync(ModificaTipologiaContoRequest req, CancellationToken ct = default)
    {
        var t = await _db.CntContiTipologie.FirstOrDefaultAsync(x => x.ContoTipologiaID == req.ContoTipologiaID, ct)
            ?? throw new InvalidOperationException("Tipologia non trovata.");
        if (req.IsContoBancario && req.ContoBancarioTipologiaID is null)
            throw new InvalidOperationException("Per i conti bancari indicare la tipologia conto bancario.");
        t.ContoTipologia = req.ContoTipologia.Trim();
        t.IsContoBancario = req.IsContoBancario;
        t.ContoBancarioTipologiaID = req.IsContoBancario ? req.ContoBancarioTipologiaID : null;
        await _db.SaveChangesAsync(ct);
    }

    public async Task DisattivaAsync(int tipologiaId, CancellationToken ct = default)
    {
        var t = await _db.CntContiTipologie.FirstOrDefaultAsync(x => x.ContoTipologiaID == tipologiaId, ct)
            ?? throw new InvalidOperationException("Tipologia non trovata.");
        if (t.DataFine != null) return;
        if (await _db.CntConti.AnyAsync(c => c.ContoTipologiaID == tipologiaId && c.DataFine == null, ct))
            throw new InvalidOperationException("Tipologia collegata a conti attivi: prima chiuderli/cambiarli.");
        t.DataFine = DateTime.Now;
        await _db.SaveChangesAsync(ct);
    }
}
