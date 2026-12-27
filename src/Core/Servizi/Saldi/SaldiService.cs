
using ContiInTasca.Model.Entities;
using ContiInTasca.Shared.Saldi;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Saldi;

public interface ISaldiService
{
    /// <summary>Storico saldi di un conto (più recente prima) con confronto saldo↔movimenti.</summary>
    Task<IReadOnlyList<SaldoStoricoDto>> ListaAsync(int contoId, int? scopeUtenteId, CancellationToken ct = default);

    /// <summary>Registra (o aggiorna) un saldo manuale a una data.</summary>
    Task<SaldoStoricoDto> RegistraAsync(RegistraSaldoRequest req, int? scopeUtenteId, CancellationToken ct = default);

    /// <summary>Elimina un saldo storicizzato.</summary>
    Task EliminaAsync(int contoSaldoStoricoId, int? scopeUtenteId, CancellationToken ct = default);
}

public sealed class SaldiService : ISaldiService
{
    private const byte OrigineManuale = 1;

    private readonly ContiInTascaDbContext _db;
    public SaldiService(ContiInTascaDbContext db) => _db = db;

    public async Task<IReadOnlyList<SaldoStoricoDto>> ListaAsync(int contoId, int? scopeUtenteId, CancellationToken ct = default)
    {
        await VerificaContoVisibileAsync(contoId, scopeUtenteId, ct);

        // Saldi in ordine cronologico crescente per applicare la formula incrementale.
        var saldi = await _db.CntContiSaldiStorico.AsNoTracking()
            .Where(s => s.ContoID == contoId)
            .OrderBy(s => s.DataSaldo)
            .ToListAsync(ct);

        if (saldi.Count == 0) return Array.Empty<SaldoStoricoDto>();

        // Movimenti del conto (data + importo) per il calcolo delle somme fra due saldi.
        var movimenti = await _db.CntMovimenti.AsNoTracking()
            .Where(m => m.ContoID == contoId)
            .Select(m => new { m.DataMovimento, m.Importo })
            .ToListAsync(ct);

        var risultato = new List<SaldoStoricoDto>(saldi.Count);
        for (int i = 0; i < saldi.Count; i++)
        {
            var cur = saldi[i];
            decimal? saldoDaMovimenti = null;
            decimal? differenza = null;

            if (i > 0)
            {
                var prev = saldi[i - 1];
                // Movimenti dal giorno del saldo precedente (escluso) al giorno corrente (incluso).
                var somma = movimenti
                    .Where(m => m.DataMovimento.Date > prev.DataSaldo.Date
                             && m.DataMovimento.Date <= cur.DataSaldo.Date)
                    .Sum(m => m.Importo);
                saldoDaMovimenti = prev.SaldoContabile + somma;
                differenza = cur.SaldoContabile - saldoDaMovimenti;
            }

            risultato.Add(new SaldoStoricoDto(
                cur.ContoSaldoStoricoID, cur.ContoID, cur.DataSaldo, cur.SaldoContabile,
                (OrigineSaldo)cur.Origine, saldoDaMovimenti, differenza));
        }

        // Più recente prima per la UI.
        risultato.Reverse();
        return risultato;
    }

    public async Task<SaldoStoricoDto> RegistraAsync(RegistraSaldoRequest req, int? scopeUtenteId, CancellationToken ct = default)
    {
        await VerificaContoVisibileAsync(req.ContoID, scopeUtenteId, ct);
        var d = req.DataSaldo.Date;

        var esistente = await _db.CntContiSaldiStorico
            .FirstOrDefaultAsync(s => s.ContoID == req.ContoID && s.DataSaldo == d, ct);

        if (esistente is null)
        {
            esistente = new CntContiSaldiStorico
            {
                ContoID = req.ContoID,
                DataSaldo = d,
                SaldoContabile = req.Saldo,
                SaldoDisponibile = req.Saldo,
                Origine = OrigineManuale
            };
            _db.CntContiSaldiStorico.Add(esistente);
        }
        else
        {
            esistente.SaldoContabile = req.Saldo;
            esistente.SaldoDisponibile = req.Saldo;
            esistente.Origine = OrigineManuale; // l'inserimento manuale ha la priorità
        }

        await _db.SaveChangesAsync(ct);
        return new SaldoStoricoDto(esistente.ContoSaldoStoricoID, esistente.ContoID, esistente.DataSaldo,
            esistente.SaldoContabile, (OrigineSaldo)esistente.Origine, null, null);
    }

    public async Task EliminaAsync(int contoSaldoStoricoId, int? scopeUtenteId, CancellationToken ct = default)
    {
        var saldo = await _db.CntContiSaldiStorico
            .FirstOrDefaultAsync(s => s.ContoSaldoStoricoID == contoSaldoStoricoId, ct)
            ?? throw new InvalidOperationException("Saldo non trovato.");

        await VerificaContoVisibileAsync(saldo.ContoID, scopeUtenteId, ct);

        _db.CntContiSaldiStorico.Remove(saldo);
        await _db.SaveChangesAsync(ct);
    }

    private async Task VerificaContoVisibileAsync(int contoId, int? scopeUtenteId, CancellationToken ct)
    {
        var esiste = await _db.CntConti.AsNoTracking().AnyAsync(c => c.ContoID == contoId, ct);
        if (!esiste) throw new InvalidOperationException("Conto non trovato.");

        if (!await Common.ScopeQueries.ContoVisibileAsync(_db, contoId, scopeUtenteId, ct))
            throw new InvalidOperationException("Conto non visibile all'utente corrente.");
    }
}
