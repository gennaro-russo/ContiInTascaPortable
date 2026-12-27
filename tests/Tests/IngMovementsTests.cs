using ClosedXML.Excel;
using ContiInTasca.Shared.ImportExcel;
using FluentAssertions;
using Xunit;

namespace ContiInTasca.Tests;

/// <summary>Export «movements_AAAAMMGG.xlsx» del sito ING. Dati inventati, struttura identica al file vero.</summary>
public class IngMovementsTests
{
    private sealed record R(string? Operazione, string Valuta, decimal Importo, string Descrizione, string Completa, string Stato = "Contabilizzato");

    private static MemoryStream File(params R[] righe)
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Movimenti");
        ws.Cell(1, 1).Value = "Conto Corrente: 1234567";
        ws.Cell(5, 1).Value = "Saldo Finale: 1.234,56";
        ws.Cell(6, 1).Value = "Nota: Il saldo finale del periodo temporale selezionato considera solo i movimenti contabilizzati";
        ws.Cell(8, 1).Value = "Nota: Per le carte di credito la data valuta è quella di registrazione contabile dell'operazione";
        ws.Cell(9, 1).Value = "Nota: Per le carte di debito la data operazione non è quella in cui il pagamento è stato effettuato (pari alla data valuta)";
        string[] h = ["Data_Operazione", "Data_Valuta", "Entrate", "Uscite", "Descrizione", "Descrizione_Completa", "Stato"];
        for (int i = 0; i < h.Length; i++) ws.Cell(13, i + 1).Value = h[i];
        int n = 14;
        foreach (var r in righe)
        {
            if (r.Operazione is null) ws.Cell(n, 1).Value = "-"; else ws.Cell(n, 1).Value = DateTime.ParseExact(r.Operazione, "dd/MM/yyyy", null);
            ws.Cell(n, 2).Value = DateTime.ParseExact(r.Valuta, "dd/MM/yyyy", null);
            ws.Cell(n, r.Importo > 0 ? 3 : 4).Value = r.Importo;
            ws.Cell(n, 5).Value = r.Descrizione; ws.Cell(n, 6).Value = r.Completa; ws.Cell(n, 7).Value = r.Stato; n++;
        }
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0; return ms;
    }

    private static R Carta(string op, string val, decimal imp, string negozio) => new(op, val, imp, "Pagamento Visa Debit", $"{negozio} IT Carta N. ***** 111 Data operazione {val}");
    private static async Task<(Telefono T, int C)> NuovoAsync() { var t = new Telefono(); await t.G.NuovoAsync(); return (t, await t.ContoAsync()); }
    private static async Task<RisultatoImportDto> Imp(Telefono t, int c, Stream f) => (await t.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, f, "x"))!;

    [Fact]
    public async Task Legge_date_segni_saldo_e_salta_i_solo_autorizzati()
    {
        var (t, c) = await NuovoAsync();
        var r = await Imp(t, c, File(
            new R(null, "28/11/2026", -31.15m, "VISA DEBIT", "FARMACIA VERDI", "Autorizzato"),
            Carta("27/11/2026", "25/11/2026", -80.41m, "NEGOZIO UNO ROMA"),
            new R("16/11/2026", "16/11/2026", 1000m, "Bonifico Istantaneo", "Ordinante: BIANCHI ANNA Beneficiario: AN NA BIANCHI Banca Ordinante: BANCA X Data accredito: 16/11/2026 Causale: spese")));
        (r.RigheInserite, r.RigheInAttesa, r.RigheErrore, r.TotaleImporti).Should().Be((2, 1, 0, 919.59m));
        (r.SaldoFinale, r.DataSaldoFinale).Should().Be((1234.56m, new DateTime(2026, 11, 27)));
        r.MerchantNonMappati!.Select(m => m.Merchant).Should().BeEquivalentTo("NEGOZIO UNO ROMA", "BIANCHI ANNA");
        var spesa = (await t.Mov.RicercaAsync(new() { RigheXPagina = 50 })).Single(m => m.Importo < 0);
        (spesa.DataMovimento, spesa.DataContabile).Should().Be((new DateTime(2026, 11, 25), new DateTime(2026, 11, 27)));
    }

    [Fact]
    public async Task Autorizzato_poi_contabilizzato_entra_una_volta_sola()
    {
        var (t, c) = await NuovoAsync();
        (await Imp(t, c, File(new R(null, "28/11/2026", -31.15m, "VISA DEBIT", "FARMACIA VERDI", "Autorizzato")))).RigheInserite.Should().Be(0);
        var dopo = Carta("30/11/2026", "28/11/2026", -31.15m, "FARMACIA VERDI ROMA");
        (await Imp(t, c, File(dopo))).RigheInserite.Should().Be(1);
        var bis = await Imp(t, c, File(dopo));
        (bis.RigheInserite, bis.RigheDuplicate).Should().Be((0, 1));
    }

    [Fact]
    public async Task Non_duplica_cio_che_era_gia_entrato_col_vecchio_formato()
    {
        var (t, c) = await NuovoAsync();
        var vecchio = ArchivioTests.Ing(("25/11/2026", "PAGAMENTO CARTA", "Operazione presso SUPERSPESA SRL ROMA", -20m), ("26/11/2026", "PRELIEVO CARTA", "Prelievo ATM", -250m), ("27/11/2026", "PAGAMENTO CARTA", "presso BAR ALFA ROMA", -10m));
        await Imp(t, c, new MemoryStream(vecchio));
        var r = await Imp(t, c, File(
            Carta("27/11/2026", "25/11/2026", -20m, "SUPERSPESA SRL ROMA"), Carta("27/11/2026", "25/11/2026", -20m, "SUPERSPESA SRL ROMA"),
            new R("27/11/2026", "26/11/2026", -250m, "Prelievo Bancomat", "Prelevamento carta N ***** 111"),
            Carta("30/11/2026", "27/11/2026", -10m, "LIBRERIA BETA ROMA")));
        // La seconda spesa uguale è vera; bar e libreria hanno in comune solo la città: entra, ma viene segnalata.
        (r.RigheInserite, r.RigheDuplicate).Should().Be((2, 2));
        r.PossibiliDoppioni.Should().ContainSingle().Which.TestoFile.Should().Be("LIBRERIA BETA ROMA");
    }

    [Fact]
    public async Task Due_spese_uguali_in_negozi_diversi_restano_due()
    {
        var (t, c) = await NuovoAsync();
        var f = new[] { Carta("27/11/2026", "25/11/2026", -10m, "BAR ALFA ROMA"), Carta("27/11/2026", "25/11/2026", -10m, "LIBRERIA BETA ROMA") };
        (await Imp(t, c, File(f[0]))).RigheInserite.Should().Be(1);
        var r = await Imp(t, c, File(f));
        (r.RigheInserite, r.RigheDuplicate, r.PossibiliDoppioni!.Count).Should().Be((1, 1, 0));
    }

    [Theory]
    [InlineData("SUPERSPESA SRL ROMA", "SUPERSPESA")]
    [InlineData("ROMA PARCHEGGIO 4 ROMA", "PARCHEGGIO")]
    [InlineData("BAR ALFA ROMA", "BAR ALFA")]
    [InlineData("TUTTI I DOLCI NAPOLI", "DOLCI")]
    [InlineData("47 ROMA", "47 ROMA")]
    public void La_parola_chiave_proposta_non_e_mai_la_citta(string negozio, string attesa) =>
        ContiInTasca.Service.Common.TestoBancario.ParolaChiave(negozio).Should().Be(attesa);

    [Fact]
    public async Task File_vero_se_presente()
    {
        if (Environment.GetEnvironmentVariable("ING_VERO") is not { } p) return;
        var (t, c) = await NuovoAsync();
        var r = await Imp(t, c, new MemoryStream(await System.IO.File.ReadAllBytesAsync(p)));
        Console.WriteLine($"VERO righe={r.TotaleRighe} ins={r.RigheInserite} err={r.RigheErrore} attesa={r.RigheInAttesa} tot={r.TotaleImporti} saldo={r.SaldoFinale} al {r.DataSaldoFinale:d} dubbi={r.PossibiliDoppioni!.Count} noncat={r.RigheNonCategorizzate}");
        foreach (var m in r.MerchantNonMappati!) Console.WriteLine($"  {m.Conteggio} {m.Merchant}");
        r = await Imp(t, c, new MemoryStream(await System.IO.File.ReadAllBytesAsync(p)));
        Console.WriteLine($"VERO bis ins={r.RigheInserite} dup={r.RigheDuplicate}");
    }
}
