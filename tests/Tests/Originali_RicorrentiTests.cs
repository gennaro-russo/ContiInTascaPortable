using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Proiezioni;
using ContiInTasca.Shared.Proiezioni;
using FluentAssertions;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Tests;

public class RicorrentiTests
{
    private static CntSpeseRicorrenti Ricorrente(DateTime inizio, DateTime? fine, byte giorno) => new()
    {
        Descrizione = "Test", ContoID = 1, ImportoPrevisto = -10m, Frequenza = 1,
        GiornoMese = giorno, DataInizio = inizio, DataFine = fine, Stato = (byte)StatoRicorrente.Confermata
    };

    [Fact]
    public void ScadeNelMese_esclude_l_occorrenza_dopo_la_data_fine()
    {
        var r = Ricorrente(new DateTime(2026, 1, 1), new DateTime(2026, 11, 10), giorno: 27);
        RicorrentiService.ScadeNelMese(r, new DateTime(2026, 10, 1)).Should().BeTrue();
        RicorrentiService.ScadeNelMese(r, new DateTime(2026, 11, 1)).Should().BeFalse();
    }

    [Fact]
    public void ScadeNelMese_esclude_l_occorrenza_prima_della_data_inizio()
    {
        var r = Ricorrente(new DateTime(2026, 12, 20), null, giorno: 5);
        RicorrentiService.ScadeNelMese(r, new DateTime(2026, 12, 1)).Should().BeFalse();
        RicorrentiService.ScadeNelMese(r, new DateTime(2027, 1, 1)).Should().BeTrue();
        RicorrentiService.ProssimaScadenza(r, new DateTime(2026, 12, 1)).Should().Be(new DateTime(2027, 1, 5));
    }

    [Fact]
    public async Task CambiaStato_rifiuta_uno_stato_non_valido()
    {
        var db = DbTest.Nuovo();
        var svc = new RicorrentiService(db);
        var act = () => svc.CambiaStatoAsync(new CambiaStatoRicorrentiRequest(new[] { 1 }, (StatoRicorrente)0), utenteId: 1);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Salva_rifiuta_uno_stato_non_valido()
    {
        var db = DbTest.Nuovo();
        DbTest.Intestatario(db, utenteId: 1, personaId: 1, contoId: 1);
        var svc = new RicorrentiService(db);
        var req = new SalvaSpesaRicorrenteRequest(null, "Netflix", 1, null, "NETFLIX", -9.99m, 1, 5,
            new DateTime(2026, 1, 1), null, (StatoRicorrente)4);
        var act = () => svc.SalvaAsync(req, utenteId: 1, scope: 1);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Rileva_non_ripropone_una_ricorrente_ignorata_dopo_un_aumento_di_prezzo()
    {
        var db = DbTest.Nuovo();
        DbTest.Intestatario(db, utenteId: 1, personaId: 1, contoId: 1);
        var oggi = DateTime.Today;
        // 6 addebiti mensili Netflix a 12,99 (prezzo aumentato: +30% rispetto ai 9,99 salvati).
        for (int i = 0; i < 6; i++)
            db.CntMovimenti.Add(DbTest.Movimento(100 + i, 1, -12.99m, oggi.AddMonths(-i).AddDays(-1), "Pagamento POS NETFLIX COM"));
        db.CntSpeseRicorrenti.Add(new CntSpeseRicorrenti
        {
            SpesaRicorrenteID = 1, UtenteID = 1, Descrizione = "Netflix", ContoID = 1, ParolaChiave = "NETFLIX",
            ImportoPrevisto = -9.99m, Frequenza = 1, GiornoMese = 5, DataInizio = oggi.AddYears(-2),
            Stato = (byte)StatoRicorrente.Ignorata
        });
        await db.SaveChangesAsync();

        var esito = await new RicorrentiService(db).RilevaAsync(utenteId: 1, scope: 1);

        esito.Nuove.Should().Be(0);
        (await db.CntSpeseRicorrenti.ToListAsync()).Count.Should().Be(1);
    }
}
