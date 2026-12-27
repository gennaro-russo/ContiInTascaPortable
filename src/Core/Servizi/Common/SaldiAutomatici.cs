
using ContiInTasca.Model.Entities;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Common;

/// <summary>
/// Saldi acquisiti in automatico dagli import (CntContiSaldiStorico con Origine = Import).
/// Un saldo inserito a mano (Origine = Manuale) per la stessa data non viene mai sovrascritto.
/// </summary>
public static class SaldiAutomatici
{
    public const byte OrigineImport = 2;

    /// <summary>Inserisce o aggiorna il saldo del giorno. Non salva: lo fa il chiamante.</summary>
    public static async Task UpsertAsync(ContiInTascaDbContext db, int contoId, DateTime data,
        decimal saldoContabile, decimal saldoDisponibile, CancellationToken ct = default)
    {
        var d = data.Date;
        var esistente = await db.CntContiSaldiStorico
            .FirstOrDefaultAsync(s => s.ContoID == contoId && s.DataSaldo == d, ct);

        if (esistente is null)
        {
            db.CntContiSaldiStorico.Add(new CntContiSaldiStorico
            {
                ContoID = contoId,
                DataSaldo = d,
                SaldoContabile = saldoContabile,
                SaldoDisponibile = saldoDisponibile,
                Origine = OrigineImport
            });
        }
        else if (esistente.Origine == OrigineImport)
        {
            esistente.SaldoContabile = saldoContabile;
            esistente.SaldoDisponibile = saldoDisponibile;
        }
        // Origine Manuale → invariato: il dato inserito dall'utente ha la priorità.
    }
}
