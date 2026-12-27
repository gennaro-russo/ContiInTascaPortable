
using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Common;
using ContiInTasca.Shared.Conti;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Conti;

public interface IContiService
{
    /// <summary>Lista conti. Se <paramref name="scopeUtenteId"/> non è null, filtra per visibilità utente (req. §9).</summary>
    Task<IReadOnlyList<ContoDto>> ListaAsync(RicercaContiRequest filtro, int? scopeUtenteId, CancellationToken ct = default);
    Task<ContoDto?> DettaglioAsync(int contoId, int? scopeUtenteId, CancellationToken ct = default);
    Task<int> CreaAsync(CreaContoRequest req, int? proprietarioPersonaId, CancellationToken ct = default);
    Task ModificaAsync(ModificaContoRequest req, int? scopeUtenteId, CancellationToken ct = default);
    /// <summary>Chiusura logica del conto (DataFine = ora).</summary>
    Task ChiudiAsync(int contoId, int? scopeUtenteId, CancellationToken ct = default);
}

public sealed class ContiService : IContiService
{
    private readonly ContiInTascaDbContext _db;
    public ContiService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<ContoDto>> ListaAsync(RicercaContiRequest filtro, int? scopeUtenteId, CancellationToken ct = default)
    {
        var q = BaseQuery(scopeUtenteId);
        if (!filtro.IncludiChiusi) q = q.Where(x => x.c.DataFine == null || x.c.DataFine > DateTime.Now);
        if (!string.IsNullOrWhiteSpace(filtro.Ricerca))
        {
            var t = filtro.Ricerca.Trim();
            q = q.Where(x => EF.Functions.Like(x.tp.ContoTipologia, $"%{t}%")
                          || EF.Functions.Like(x.c.Conto, $"%{t}%")
                          || (x.b != null && EF.Functions.Like(x.b.Banca, $"%{t}%")));
        }
        return await q.OrderBy(x => x.c.Conto).Select(Mapper()).ToListAsync(ct);
    }

    public async Task<ContoDto?> DettaglioAsync(int contoId, int? scopeUtenteId, CancellationToken ct = default)
        => await BaseQuery(scopeUtenteId).Where(x => x.c.ContoID == contoId).Select(Mapper()).FirstOrDefaultAsync(ct);

    public async Task<int> CreaAsync(CreaContoRequest req, int? proprietarioPersonaId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Conto)) throw new InvalidOperationException("Descrizione conto obbligatoria.");
        if (string.IsNullOrWhiteSpace(req.Valuta) || req.Valuta.Length != 3) throw new InvalidOperationException("Valuta ISO 4217 (3 caratteri) obbligatoria.");

        var tipologia = await _db.CntContiTipologie.FirstOrDefaultAsync(t => t.ContoTipologiaID == req.ContoTipologiaID, ct)
            ?? throw new InvalidOperationException("Tipologia conto non trovata.");

        if (tipologia.IsContoBancario)
        {
            if (req.BancaID is null) throw new InvalidOperationException("Per un conto bancario indicare la banca.");
            if (!await _db.CntBanche.AnyAsync(b => b.BancaID == req.BancaID, ct))
                throw new InvalidOperationException("Banca non trovata.");
            if (string.IsNullOrWhiteSpace(req.IBAN) || !IbanValidator.IsValido(req.IBAN))
                throw new InvalidOperationException("IBAN non valido (controllo formato + mod-97).");
        }

        var c = new CntConti
        {
            ContoTipologiaID = req.ContoTipologiaID,
            Conto = req.Conto.Trim(),
            DataInizio = req.DataInizio,
            BancaID = tipologia.IsContoBancario ? req.BancaID : null,
            IBAN = tipologia.IsContoBancario ? req.IBAN?.Replace(" ", "").ToUpperInvariant() : null,
            SwiftBic = tipologia.IsContoBancario ? req.SwiftBic : null,
            Valuta = req.Valuta.ToUpperInvariant()
        };
        _db.CntConti.Add(c);
        await _db.SaveChangesAsync(ct);

        return c.ContoID;
    }

    public async Task ModificaAsync(ModificaContoRequest req, int? scopeUtenteId, CancellationToken ct = default)
    {
        var c = await CaricaScopataAsync(req.ContoID, scopeUtenteId, ct);
        var tipologia = await _db.CntContiTipologie.FirstOrDefaultAsync(t => t.ContoTipologiaID == req.ContoTipologiaID, ct)
            ?? throw new InvalidOperationException("Tipologia conto non trovata.");
        if (tipologia.IsContoBancario)
        {
            if (req.BancaID is null) throw new InvalidOperationException("Per un conto bancario indicare la banca.");
            if (!string.IsNullOrWhiteSpace(req.IBAN) && !IbanValidator.IsValido(req.IBAN))
                throw new InvalidOperationException("IBAN non valido.");
        }
        c.ContoTipologiaID = req.ContoTipologiaID;
        c.Conto = req.Conto.Trim();
        c.BancaID = tipologia.IsContoBancario ? req.BancaID : null;
        c.IBAN = tipologia.IsContoBancario ? req.IBAN?.Replace(" ", "").ToUpperInvariant() : null;
        c.SwiftBic = tipologia.IsContoBancario ? req.SwiftBic : null;
        await _db.SaveChangesAsync(ct);
    }

    public async Task ChiudiAsync(int contoId, int? scopeUtenteId, CancellationToken ct = default)
    {
        var c = await CaricaScopataAsync(contoId, scopeUtenteId, ct);
        if (c.DataFine != null && c.DataFine <= DateTime.Now) return;
        c.DataFine = DateTime.Now;
        await _db.SaveChangesAsync(ct);
    }

    // ---- helper ----

    private IEnumerable<RigaQuery> BaseQuery(int? scopeUtenteId)
    {
        var q = from c in _db.CntConti.AsNoTracking()
                join tp in _db.CntContiTipologie on c.ContoTipologiaID equals tp.ContoTipologiaID
                join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                from b in bj.DefaultIfEmpty()
                select new RigaQuery { c = c, tp = tp, b = b };
        // Visibilità (req. §9): solo conti dove esiste una persona dell'utente come intestatario.
        if (Common.ScopeQueries.ContiVisibili(_db, scopeUtenteId) is { } contiUtente)
            q = q.Where(x => contiUtente.Contains(x.c.ContoID));
        return q;
    }

    private async Task<CntConti> CaricaScopataAsync(int contoId, int? scopeUtenteId, CancellationToken ct)
    {
        var c = await _db.CntConti.FirstOrDefaultAsync(x => x.ContoID == contoId, ct)
            ?? throw new InvalidOperationException("Conto non trovato.");
        if (!await Common.ScopeQueries.ContoVisibileAsync(_db, contoId, scopeUtenteId, ct))
            throw new InvalidOperationException("Conto non visibile all'utente corrente.");
        return c;
    }

    private static Func<RigaQuery, ContoDto> Mapper()
        => x => new ContoDto(
            x.c.ContoID, x.tp.ContoTipologiaID, x.tp.ContoTipologia, x.tp.IsContoBancario,
            x.c.Conto, x.c.DataInizio, x.c.DataFine,
            x.c.BancaID, x.b != null ? x.b.Banca : null,
            x.c.IBAN, x.c.Valuta,
            x.c.ConsensoID, x.c.SaldoBancarioContabile, x.c.SaldoBancarioDisponibile,
            x.c.DataUltimoAggiornamentoSaldo);

    private sealed class RigaQuery { public CntConti c = null!; public CntContiTipologie tp = null!; public CntBanche? b; }
}
