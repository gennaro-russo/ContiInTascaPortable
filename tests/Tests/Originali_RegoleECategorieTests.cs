using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Categorie;
using ContiInTasca.Service.Regole;
using ContiInTasca.Service.Tags;
using FluentAssertions;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Tests;

public class RegoleECategorieTests
{
    [Fact]
    public async Task Disattiva_categoria_usata_solo_da_una_ricorrente_e_logica_non_fisica()
    {
        var db = DbTest.Nuovo();
        db.CntCategorie.Add(new CntCategorie { CategoriaID = 10, Categoria = "Abbonamenti", DataInizio = new DateTime(2020, 1, 1) });
        db.CntSpeseRicorrenti.Add(new CntSpeseRicorrenti
        {
            SpesaRicorrenteID = 1, UtenteID = 1, Descrizione = "Netflix", ContoID = 1, CategoriaID = 10,
            ImportoPrevisto = -9.99m, Frequenza = 1, DataInizio = new DateTime(2026, 1, 1), Stato = 2
        });
        await db.SaveChangesAsync();

        await new CategorieService(db).DisattivaAsync(10);

        var c = await db.CntCategorie.SingleAsync(x => x.CategoriaID == 10);
        c.DataFine.Should().NotBeNull();
    }

    [Fact]
    public async Task Disattiva_categoria_usata_da_una_regola_e_logica_non_fisica()
    {
        var db = DbTest.Nuovo();
        db.CntCategorie.Add(new CntCategorie { CategoriaID = 10, Categoria = "Giroconti", DataInizio = new DateTime(2020, 1, 1) });
        db.CntRegoleCategorizzazione.Add(new CntRegoleCategorizzazione { RegolaID = 1, CategoriaID = 10, Priorita = 1, Attivo = true });
        await db.SaveChangesAsync();

        await new CategorieService(db).DisattivaAsync(10);

        (await db.CntCategorie.AnyAsync(x => x.CategoriaID == 10)).Should().BeTrue();
    }

    // Tolto «Applica_non_mette_il_tag_personale_di_un_utente…»: qui l'archivio è comune e i tag sono di tutti.

    [Fact]
    public async Task Applica_collega_i_bonifici_ISP_per_qualunque_persona_in_anagrafica()
    {
        var db = DbTest.Nuovo();
        DbTest.Intestatario(db, utenteId: 1, personaId: 1, contoId: 1, "Anna", "Bianchi");
        DbTest.Intestatario(db, utenteId: 1, personaId: 2, contoId: 2, "Anna", "Bianchi");
        db.CntCategorie.Add(new CntCategorie { CategoriaID = 10, Categoria = "Giroconto", DataInizio = new DateTime(2020, 1, 1) });
        db.CntRegoleCategorizzazione.Add(new CntRegoleCategorizzazione
        {
            RegolaID = 1, ContoPartenzaID = 1, ContoArrivoID = 2, Direzione = 2, CategoriaID = 10, Priorita = 1, Attivo = true
        });
        var d = new DateTime(2026, 10, 5);
        db.CntMovimenti.Add(DbTest.Movimento(1, 1, -100m, d, "Bonifico in uscita", "Bonifico A Favore Di Anna Bianchi Spese casa"));
        db.CntMovimenti.Add(DbTest.Movimento(2, 2, 100m, d.AddDays(1), "Bonifico in entrata", "PER: Spese casa TRN: ABC"));
        await db.SaveChangesAsync();

        await new RegoleCategorizzazioneService(db).ApplicaAiMovimentiAsync(scopeUtenteId: 1, new[] { 1, 2 });

        (await db.CntMovimenti.SingleAsync(m => m.MovimentoID == 1)).CategoriaID.Should().Be(10);
    }

    [Fact]
    public async Task ApplicaAiMovimenti_non_tocca_lo_storico_fuori_dal_periodo()
    {
        var db = DbTest.Nuovo();
        DbTest.Intestatario(db, utenteId: 1, personaId: 1, contoId: 1);
        db.CntCategorie.Add(new CntCategorie { CategoriaID = 10, Categoria = "Streaming", DataInizio = new DateTime(2020, 1, 1) });
        db.CntRegoleCategorizzazione.Add(new CntRegoleCategorizzazione { RegolaID = 1, NoteLike = "NETFLIX", CategoriaID = 10, Priorita = 1, Attivo = true });
        db.CntMovimenti.Add(DbTest.Movimento(1, 1, -9.99m, new DateTime(2024, 1, 5), "POS", "NETFLIX.COM"));  // vecchio
        db.CntMovimenti.Add(DbTest.Movimento(2, 1, -9.99m, new DateTime(2026, 10, 5), "POS", "NETFLIX.COM")); // nuovo
        await db.SaveChangesAsync();

        var n = await new RegoleCategorizzazioneService(db).ApplicaAiMovimentiAsync(scopeUtenteId: 1, new[] { 2 });

        n.Should().Be(1);
        (await db.CntMovimenti.SingleAsync(m => m.MovimentoID == 1)).CategoriaID.Should().BeNull();
        (await db.CntMovimenti.SingleAsync(m => m.MovimentoID == 2)).CategoriaID.Should().Be(10);
    }
}
