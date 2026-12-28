using System.Text.Json;
using ClosedXML.Excel;
using ContiInTasca.App.Services;
using ContiInTasca.App.Services.Api;
using ContiInTasca.Archivio;
using ContiInTasca.Model.Entities;
using ContiInTasca.Shared.ImportExcel;
using ContiInTasca.Shared.Movimenti;
using ContiInTasca.Shared.Tags;
using FluentAssertions;

namespace ContiInTasca.Tests;

public sealed class Finto : IProtettoreChiave
{
    public bool Rotto;
    public byte[] Proteggi(byte[] c) => c.Select(b => (byte)(b ^ 0x5A)).ToArray();
    public byte[] Apri(byte[] c) => Rotto ? throw new InvalidOperationException("chiave persa") : Proteggi(c);
}

public sealed class Finta : IPiattaforma
{
    public Dictionary<string, string> P = new(); public (string Nome, byte[] Dati) Ultimo; public bool Ok = true;
    public string Versione => "t"; public string? Leggi(string k) => P.GetValueOrDefault(k); public void Scrivi(string k, string v) => P[k] = v;
    public Task<bool> CondividiAsync(string n, byte[] d, string t) { Ultimo = (n, d); return Task.FromResult(true); }
    public string Copie = Path.Combine(Path.GetTempPath(), "cit-copie-" + Guid.NewGuid()); public string CartellaCopie(string id) => Copie;
    public bool Computer => false; public Nuvola? Nuvola; public int Scritture;
    public Task<FileSincro?> ScegliSincroAsync(bool nuovo, string n) => Task.FromResult<FileSincro?>(new("id", n));
    public Task<byte[]> LeggiSincroAsync(string id) => Nuvola!.SenzaRete ? throw new InvalidOperationException("senza rete") : Task.FromResult(Nuvola.File.ToArray());
    public Task ScriviSincroAsync(string id, byte[] d) { if (Nuvola!.SenzaRete) throw new InvalidOperationException("senza rete"); Nuvola.File = d; Scritture++; return Task.CompletedTask; }
    public void PulisciTemporanei() { } public bool BloccoDisponibile => true; public Task<bool> AutenticaAsync(string m) => Task.FromResult(Ok);
    public bool PuoAggiornare => false; public Task InstallaAsync(string a) => Task.CompletedTask; public string CartellaAggiornamenti => "";
}

public sealed class Nuvola { public byte[] File = []; public bool SenzaRete; }

public sealed class Telefono
{
    public string Cart = Path.Combine(Path.GetTempPath(), "cit-" + Guid.NewGuid()); public Finto Prot = new(); public Finta Piatt = new();
    public CustodeArchivio C; public GestoreFile G; public MovimentiApi Mov; public CategorieApi Cat; public TagApi Tag; public ImportExcelApi Imp; public ContiApi Conti;
    public Telefono() { C = null!; G = null!; Mov = null!; Cat = null!; Tag = null!; Imp = null!; Conti = null!; Riapri(); }
    public void Riapri() { C = new(Cart, Prot); G = new(C, Piatt); Mov = new(C); Cat = new(C); Tag = new(C); Imp = new(C); Conti = new(C); }
    public Task<R> Vedi<R>(Func<ArchivioDati, R> f) => C.EseguiAsync(a => Task.FromResult(f(a)));
    public async Task<int> ContoAsync(string nome = "ING", int banca = 2) =>
        (await Conti.CreaAsync(new() { Conto = nome, ContoTipologiaID = 1, DataInizio = DateTime.Today, BancaID = banca, IBAN = "IT60X0542811101000000123456" }))!.Value;
    public async Task<byte[]> FileAsync() { await G.EsportaAsync(ArchivioTests.Pwd); return Piatt.Ultimo.Dati; }
    /// <summary>Impronta dei dati vivi, per confrontare due telefoni.</summary>
    public Task<string> Impronta() => Vedi(a => { var f = a.Fotografa(); string S<T>(List<Riga<T>> r, Func<T, long> k) => string.Join("\n", r.Where(x => !x.Eliminato).OrderBy(x => k(x.Dati)).Select(x => JsonSerializer.Serialize(x.Dati, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)ArchivioJson.Default.GetTypeInfo(typeof(T))!)));
        return S(f.Movimenti, x => x.Chiave()) + S(f.Categorie, x => x.Chiave()) + S(f.MovimentiTag, x => x.Chiave()) + S(f.Tag, x => x.Chiave()) + S(f.Alias, x => x.Chiave()) + S(f.Conti, x => x.Chiave()) + S(f.Saldi, x => x.Chiave()) + S(f.Ricorrenti, x => x.Chiave()) + S(f.TipologieConti, x => x.Chiave()); });
}

public class ArchivioTests
{
    public const string Pwd = "cavallo batteria graffetta corretto";

    private static async Task<int> Spesa(Telefono t, int conto, decimal imp, string causale, string categoria = "Spesa")
    {
        var cat = await t.Vedi(a => a.Categorie.Vive().First(c => c.Categoria == categoria).CategoriaID);
        return (await t.Mov.InserisciSpesaAsync(new InserimentoSpesaRequest { Movimento = causale, ContoID = conto, CategoriaID = cat, Importo = imp, DataMovimento = new DateTime(2026, 12, 1) }))!.Value;
    }

    private static async Task<(Telefono A, Telefono B, int Conto)> Coppia()
    {
        var a = new Telefono(); await a.G.NuovoAsync(); var conto = await a.ContoAsync();
        var b = new Telefono(); await b.G.RipristinaAsync(await a.FileAsync(), Pwd);
        return (a, b, conto);
    }

    private static async Task Allinea(Telefono a, Telefono b)
    {
        await b.G.UnisciAsync(await a.FileAsync(), Pwd);
        await a.G.UnisciAsync(await b.FileAsync(), Pwd);
        (await a.Impronta()).Should().Be(await b.Impronta());
    }

    // ───────── persistenza e cifratura ─────────

    [Fact]
    public async Task I_dati_restano_dopo_la_riapertura_e_il_file_non_e_in_chiaro()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync(); await Spesa(t, c, -12.5m, "FARMACIA SEGRETA");
        t.Riapri(); await t.C.CaricaAsync();
        t.C.Stato.Should().Be(StatoArchivio.Pronto);
        (await t.Mov.RicercaAsync(new())).Single().Movimento.Should().Be("FARMACIA SEGRETA");
        foreach (var f in Directory.GetFiles(t.Cart))
            System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(f)).Should().NotContain("FARMACIA").And.NotContain("IT60X");
    }

    [Fact]
    public async Task File_principale_rovinato_si_recupera_la_copia_precedente()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync(); await Spesa(t, c, -1, "uno"); await Spesa(t, c, -2, "due");
        var f = Path.Combine(t.Cart, "archivio.dat"); var b = File.ReadAllBytes(f); b[^5] ^= 1; File.WriteAllBytes(f, b);
        t.Riapri(); await t.C.CaricaAsync();
        t.C.Stato.Should().Be(StatoArchivio.Pronto); t.C.Errore.Should().NotBeNull();
        (await t.Mov.RicercaAsync(new())).Should().ContainSingle();
    }

    [Fact]
    public async Task File_principale_mancante_si_recupera_la_copia_precedente()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); await t.ContoAsync();
        File.Delete(Path.Combine(t.Cart, "archivio.dat"));
        t.Riapri(); await t.C.CaricaAsync();
        t.C.Stato.Should().Be(StatoArchivio.Pronto);
    }

    [Fact]
    public async Task Chiave_persa_non_parte_un_archivio_vuoto_e_il_file_si_conserva()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); await t.ContoAsync(); var file = await t.FileAsync();
        t.Prot.Rotto = true; t.Riapri(); await t.C.CaricaAsync();
        t.C.Stato.Should().Be(StatoArchivio.Illeggibile);
        t.Prot.Rotto = false;
        await t.G.RipristinaAsync(file, Pwd);
        (await t.Conti.ListaAsync(null, false)).Should().ContainSingle();
        File.Exists(Path.Combine(t.Cart, "archivio.dat.illeggibile")).Should().BeTrue();
    }

    [Fact]
    public async Task Backup_password_sbagliata_file_alterato_e_password_debole_sono_rifiutati()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var file = await t.FileAsync();
        await t.Invoking(x => x.G.RipristinaAsync(file, "password sbagliata")).Should().ThrowAsync<PasswordErrataException>();
        foreach (var i in new[] { 15, 30, 60, file.Length - 1 })
        {
            var x = (byte[])file.Clone(); x[i] ^= 1;
            await t.Invoking(y => y.G.RipristinaAsync(x, Pwd)).Should().ThrowAsync<InvalidOperationException>();
        }
        var pochi = (byte[])file.Clone(); BitConverter.GetBytes(1).CopyTo(pochi, 8);
        await t.Invoking(y => y.G.RipristinaAsync(pochi, Pwd)).Should().ThrowAsync<InvalidOperationException>().WithMessage("Parametri*");
        await t.Invoking(y => y.G.EsportaAsync("corta")).Should().ThrowAsync<InvalidOperationException>();
        await t.Invoking(y => y.G.EsportaAsync("aaaaaaaaaaaaaaaa")).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Due_backup_uguali_producono_file_diversi()
    {
        var t = new Telefono(); await t.G.NuovoAsync();
        (await t.FileAsync()).Should().NotEqual(await t.FileAsync());
    }

    [Fact]
    public async Task Operazione_fallita_non_lascia_dati_a_meta()
    {
        var t = new Telefono(); await t.G.NuovoAsync();
        (await t.Tag.SalvaAsync(new SalvaTagRequest(null, "Vacanze", null, VisibilitaTag.Globale))).Errore.Should().BeNull();
        (await t.Tag.SalvaAsync(new SalvaTagRequest(null, "VACANZE", null, VisibilitaTag.Globale))).Errore.Should().Contain("Esiste già");
        await t.ContoAsync();   // un'altra operazione che salva
        (await t.Tag.VisibiliAsync()).Should().ContainSingle();
    }

    // ───────── unione fra due telefoni ─────────

    [Fact]
    public async Task Inserimenti_su_entrambi_i_telefoni_si_sommano()
    {
        var (a, b, c) = await Coppia();
        await Spesa(a, c, -10, "da A"); await Spesa(b, c, -20, "da B");
        await Allinea(a, b);
        (await a.Mov.RicercaAsync(new())).Should().HaveCount(2);
        var e = await a.G.UnisciAsync(await b.FileAsync(), Pwd);
        (e.Nuovi + e.Aggiornati + e.Eliminati + e.DoppioniTolti).Should().Be(0, "unire di nuovo non cambia nulla");
    }

    [Fact]
    public async Task Vince_la_modifica_piu_recente_e_le_eliminazioni_si_propagano()
    {
        var (a, b, c) = await Coppia();
        var m1 = await Spesa(a, c, -10, "uno"); var m2 = await Spesa(a, c, -20, "due"); await Allinea(a, b);
        await a.Mov.AggiornaCategoriaAsync(m1, null, "vecchia"); await Task.Delay(5);
        await b.Mov.AggiornaCategoriaAsync(m1, null, "nuova"); await b.Mov.EliminaAsync(m2);
        await Allinea(a, b);
        (await a.Mov.RicercaAsync(new())).Should().ContainSingle().Which.Descrizione.Should().Be("nuova");
    }

    [Fact]
    public async Task Stesso_file_della_banca_su_due_telefoni_non_raddoppia_ma_i_movimenti_uguali_nel_file_restano()
    {
        var (a, b, c) = await Coppia();
        var file = Ing(("01/12/2026", "Pagamento carta", "presso BAR", -1.20m), ("01/12/2026", "Pagamento carta", "presso BAR", -1.20m), ("02/12/2026", "Bonifico", "affitto", -500m));
        (await a.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(file), "x"))!.RigheInserite.Should().Be(3);
        (await b.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(file), "x"))!.RigheInserite.Should().Be(3);
        var suB = (await b.Mov.RicercaAsync(new())).First(m => m.Importo == -500); await b.Mov.AggiornaCategoriaAsync(suB.MovimentoID, null, "Affitto dicembre");
        await Allinea(a, b);
        var l = await a.Mov.RicercaAsync(new());
        l.Should().HaveCount(3); l.Sum(m => m.Importo).Should().Be(-502.40m);
        l.Single(m => m.Importo == -500).Descrizione.Should().Be("Affitto dicembre");
        await Allinea(a, b); (await b.Mov.RicercaAsync(new())).Should().HaveCount(3);
    }

    [Fact]
    public async Task Spese_a_mano_uguali_restano_entrambe()
    {
        var (a, b, c) = await Coppia(); await Spesa(a, c, -1.20m, "caffè"); await Spesa(b, c, -1.20m, "caffè");
        await Allinea(a, b); (await a.Mov.RicercaAsync(new())).Should().HaveCount(2);
    }

    [Fact]
    public async Task Categoria_eliminata_su_un_telefono_e_usata_sull_altro_si_recupera()
    {
        var (a, b, c) = await Coppia();
        var cat = (await a.Cat.CreaAsync(new("Hobby", null, DateTime.Today)))!.Value; await Allinea(a, b);
        await a.Cat.DisattivaAsync(cat); await Spesa(b, c, -30, "colla", "Hobby");
        await Allinea(a, b);
        (await a.Mov.RicercaAsync(new())).Single().Categoria.Should().Be("Hobby");
    }

    [Fact]
    public async Task Categorie_e_tag_con_lo_stesso_nome_si_fondono()
    {
        var (a, b, c) = await Coppia();
        foreach (var t in new[] { a, b })
        {
            await t.Cat.CreaAsync(new("Hobby", null, DateTime.Today)); var m = await Spesa(t, c, -5, "x" + (t == a), "Hobby");
            var (id, _) = await t.Tag.SalvaAsync(new(null, "Natale", null, VisibilitaTag.Globale)); await t.Tag.ImpostaTagMovimentoAsync(m, [id!.Value]);
        }
        await Allinea(a, b);
        (await a.Cat.ListaAsync("Hobby", true)).Should().ContainSingle();
        (await a.Tag.ListaAsync()).Should().ContainSingle().Which.NumeroMovimenti.Should().Be(2);
        (await a.Mov.RicercaAsync(new())).Should().OnlyContain(m => m.Categoria == "Hobby");
    }

    [Fact]
    public async Task Spostamenti_incrociati_non_creano_cicli()
    {
        var (a, b, _) = await Coppia();
        var x = (await a.Cat.CreaAsync(new("X", null, DateTime.Today)))!.Value; var y = (await a.Cat.CreaAsync(new("Y", null, DateTime.Today)))!.Value; await Allinea(a, b);
        await a.Cat.ModificaAsync(new(x, null, y, true)); await b.Cat.ModificaAsync(new(y, null, x, true));
        await Allinea(a, b);
        (await a.Vedi(d => d.Categorie.Righe[x].Dati.CategoriaPadreID is null || d.Categorie.Righe[y].Dati.CategoriaPadreID is null)).Should().BeTrue();
    }

    [Fact]
    public async Task Archivi_diversi_non_si_mescolano_e_nulla_cambia()
    {
        var a = new Telefono(); await a.G.NuovoAsync(); var b = new Telefono(); await b.G.NuovoAsync(); await b.ContoAsync("Altro");
        var prima = await a.Impronta(); var f = await b.FileAsync();
        await a.Invoking(t => t.G.UnisciAsync(f, Pwd)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*altro archivio*");
        (await a.Impronta()).Should().Be(prima);
    }

    [Fact]
    public async Task Modifiche_casuali_su_due_telefoni_convergono_sempre()
    {
        for (int seme = 0; seme < 12; seme++)
        {
            var r = new Random(seme); var (a, b, c) = await Coppia(); var c2 = await a.ContoAsync("Due"); await Allinea(a, b);
            for (int giro = 0; giro < 3; giro++)
            {
                foreach (var t in new[] { a, b })
                    for (int k = 0; k < 12; k++)
                    {
                        var movs = await t.Mov.RicercaAsync(new()); var cats = await t.Cat.ListaAsync(null, false); var cat = cats[r.Next(cats.Count)].CategoriaID;
                        switch (r.Next(10))
                        {
                            case 0: await t.Mov.InserisciSpesaAsync(new InserimentoSpesaRequest { Movimento = "m" + r.Next(5), ContoID = c, CategoriaID = cat, Importo = -r.Next(1, 99), DataMovimento = new DateTime(2026, 12, 1) }); break;
                            case 1: if (movs.Count > 0) await t.Mov.EliminaAsync(movs[r.Next(movs.Count)].MovimentoID); break;
                            case 2: if (movs.Count > 0) await t.Mov.AggiornaCategoriaAsync(movs[r.Next(movs.Count)].MovimentoID, cat, "d" + r.Next(9)); break;
                            case 3: await t.Cat.CreaAsync(new("N" + r.Next(4), r.Next(2) == 0 ? null : cat, DateTime.Today)); break;
                            case 4: await t.Cat.DisattivaAsync(cat); break;
                            case 5: await t.Cat.ModificaAsync(new(cat, null, cats[r.Next(cats.Count)].CategoriaID, true)); break;
                            case 7: await t.Mov.InserisciGirocontoAsync(new() { Movimento = "g", ContoOrigineID = c, ContoDestinazioneID = c2, CategoriaID = cat, Importo = r.Next(1, 50), DataMovimento = new DateTime(2026, 12, 2) }); break;
                            case 8: await new ProiezioniApi(t.C).SalvaRicorrenteAsync(new(null, "R" + r.Next(3), c, null, "PAROLA" + r.Next(3), -r.Next(10, 14), 1, 5, new DateTime(2026, 1, 5), null, (ContiInTasca.Shared.Proiezioni.StatoRicorrente)r.Next(1, 4))); break;
                            case 9: await new TipologieContiApi(t.C).CreaAsync(new("T" + r.Next(3), r.Next(2) == 0, 1, new DateTime(2026, 1, 1))); break;
                            case 6: await t.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(Ing(("03/12/2026", "POS", "presso " + r.Next(3), -r.Next(1, 4)))), "x"); break;
                        }
                    }
                await Allinea(a, b);
                (await a.Mov.RicercaAsync(new() { RigheXPagina = 500 })).Where(m => m.GirocontoID != null).Sum(m => m.Importo).Should().Be(0);
            }
        }
    }

    // ───────── import ─────────

    public static byte[] Ing(params (string Data, string Causale, string Descr, decimal Imp)[] righe)
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Movimenti"); ws.Cell(1, 1).Value = "Intestazione";
        string[] h = ["DATA CONTABILE", "DATA VALUTA", "CAUSALE", "DESCRIZIONE OPERAZIONE", "IMPORTO IN EURO"];
        for (int i = 0; i < h.Length; i++) ws.Cell(10, i + 1).Value = h[i];
        int r = 11; foreach (var x in righe) { ws.Cell(r, 1).Value = x.Data; ws.Cell(r, 2).Value = x.Data; ws.Cell(r, 3).Value = x.Causale; ws.Cell(r, 4).Value = x.Descr; ws.Cell(r, 5).Value = x.Imp.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " EUR"; r++; }
        using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }

    [Fact]
    public async Task Reimportare_lo_stesso_file_non_duplica_nemmeno_le_causali_lunghe()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync();
        var f = Ing(("01/12/2026", new string('A', 90) + " CAUSALE PIÙ LUNGA DI CENTO CARATTERI", "x", -10m), ("02/12/2026", "Pagamento", "presso EUROSPIN ROMA", -20m));
        (await t.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(f), "x"))!.RigheInserite.Should().Be(2);
        var bis = (await t.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(f), "x"))!;
        bis.RigheInserite.Should().Be(0); bis.RigheDuplicate.Should().Be(2);
        (await t.Mov.RicercaAsync(new() { RicercaVeloce = "eurospin" })).Should().ContainSingle().Which.Categoria.Should().Be("Eurospin");
    }

    [Fact]
    public async Task Controllare_un_file_non_scrive_nulla()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync(); var prima = await t.Impronta();
        await t.Imp.ValidaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(Ing(("01/12/2026", "a", "b", -1m))), "x");
        (await t.Impronta()).Should().Be(prima);
    }

    [Fact]
    public async Task Dati_del_server_con_ID_originali_e_tag_comuni()
    {
        var json = """
        {"Formato":"ContiInTasca-Server-1","Conti":[{"ContoID":3,"ContoTipologiaID":1,"Conto":"ING","DataInizio":"2020-01-01T00:00:00","BancaID":2,"Valuta":"EUR","SystemDate":"2026-06-01T10:11:12.1234567","AccountPSD2ID":"x"}],
        "Banche":[{"BancaID":2,"Banca":"ING","IndirizzoID":9}],"TipologieConti":[{"ContoTipologiaID":1,"ContoTipologia":"Conto Corrente","IsContoBancario":true,"DataInizio":"2000-01-01T00:00:00"}],
        "Categorie":[{"CategoriaID":7,"Categoria":"Spesa","DataInizio":"2020-01-01T00:00:00","CategoriaPadreID":null}],
        "Movimenti":[{"MovimentoID":501,"Movimento":"POS","DataMovimento":"2026-12-01T00:00:00","DataContabile":"2026-12-01T00:00:00","Importo":-12.3400,"TipoMovimentoID":1,"GirocontoID":null,"CategoriaID":7,"ContoID":3,"MovimentoBancarioID":44}],
        "Tag":[{"TagID":1,"Tag":"Mare","Visibilita":1,"UtenteID":5}],"MovimentiTag":[{"MovimentoID":501,"TagID":1}]}
        """;
        var t = new Telefono(); (await t.G.ImportaServerAsync(System.Text.Encoding.UTF8.GetBytes(json))).Should().Be((1, 1, 1));
        var m = (await t.Mov.RicercaAsync(new())).Single();
        m.MovimentoID.Should().Be(501); m.Importo.Should().Be(-12.34m); m.Tags!.Single().Tag.Should().Be("Mare");
        (await Spesa(t, 3, -1, "nuovo")).Should().BeGreaterThan(ArchivioDati.IdPerDispositivo);
    }

    [Fact]
    public async Task Diecimila_movimenti_si_gestiscono_in_tempi_ragionevoli()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync();
        await t.C.EseguiAsync(async a => { var db = new ContiInTascaDbContext(a); db.CntMovimenti.AddRange(Enumerable.Range(0, 10_000).Select(i => new CntMovimenti { MovimentoID = i + 1, Movimento = "Pagamento POS " + i, Note = "Operazione presso NEGOZIO " + i % 300, ContoID = c, TipoMovimentoID = 1, Importo = -i % 97 - 1, DataMovimento = DateTime.Today.AddDays(-i / 8), DataContabile = DateTime.Today })); await db.SaveChangesAsync(); return 0; });
        var sw = System.Diagnostics.Stopwatch.StartNew(); await t.Mov.RicercaAsync(new() { RicercaVeloce = "negozio 12" }); var ricerca = sw.ElapsedMilliseconds;
        sw.Restart(); await Spesa(t, c, -1, "x"); var salva = sw.ElapsedMilliseconds;
        sw.Restart(); await new ProiezioniApi(t.C).RilevaAsync(); await new ProiezioniApi(t.C).ProiezioneAsync(new() { }); var pro = sw.ElapsedMilliseconds;
        Console.WriteLine($"ricerca {ricerca} ms, salvataggio {salva} ms, proiezioni {pro} ms, file {new FileInfo(Path.Combine(t.Cart, "archivio.dat")).Length / 1024} KB");
        ricerca.Should().BeLessThan(1500); salva.Should().BeLessThan(2000);
    }

    // ───────── correzioni dalla revisione ─────────

    [Fact]
    public async Task Server_con_ID_negativi_si_rinumera_con_tutti_i_riferimenti()
    {
        var json = """
        {"Formato":"ContiInTasca-Server-1","TipologieConti":[{"ContoTipologiaID":1,"ContoTipologia":"Conto Corrente","IsContoBancario":true,"DataInizio":"2000-01-01T00:00:00"}],
        "Conti":[{"ContoID":-2147483648,"ContoTipologiaID":1,"Conto":"ING","DataInizio":"2020-01-01T00:00:00","Valuta":"EUR"},{"ContoID":-2147483647,"ContoTipologiaID":1,"Conto":"ISP","DataInizio":"2020-01-01T00:00:00","Valuta":"EUR"}],
        "Categorie":[{"CategoriaID":0,"Categoria":"Figlia","DataInizio":"2020-01-01T00:00:00","CategoriaPadreID":1},{"CategoriaID":1,"Categoria":"Padre","DataInizio":"2020-01-01T00:00:00"}],
        "Movimenti":[{"MovimentoID":-5,"Movimento":"POS","DataMovimento":"2026-12-01T00:00:00","DataContabile":"2026-12-01T00:00:00","Importo":-10,"TipoMovimentoID":1,"CategoriaID":0,"ContoID":-2147483647}],
        "Tag":[{"TagID":-1,"Tag":"Mare","Visibilita":1,"UtenteID":5}],"MovimentiTag":[{"MovimentoID":-5,"TagID":-1}],
        "Regole":[{"RegolaID":-3,"ContoPartenzaID":-2147483648,"ContoArrivoID":-2147483647,"CategoriaID":0,"Priorita":1,"Attivo":true,"Direzione":0}],"RegoleTag":[{"RegolaID":-3,"TagID":-1}],
        "Saldi":[{"ContoSaldoStoricoID":-9,"ContoID":-2147483648,"DataSaldo":"2026-12-01T00:00:00","SaldoContabile":5,"SaldoDisponibile":5,"Origine":1}],
        "Ricorrenti":[{"SpesaRicorrenteID":-1,"Descrizione":"Affitto","ContoID":-2147483648,"ParolaChiave":"AFFITTO","ImportoPrevisto":-800,"Frequenza":1,"DataInizio":"2026-01-01T00:00:00","Stato":2,"UtenteID":1},
                      {"SpesaRicorrenteID":-2,"Descrizione":"Affitto","ContoID":-2147483648,"ParolaChiave":"AFFITTO","ImportoPrevisto":-800,"Frequenza":1,"DataInizio":"2026-01-01T00:00:00","Stato":2,"UtenteID":2}]}
        """;
        var t = new Telefono(); await t.G.ImportaServerAsync(System.Text.Encoding.UTF8.GetBytes(json));
        var m = (await t.Mov.RicercaAsync(new())).Single();
        m.MovimentoID.Should().BePositive(); m.Conto.Should().Be("ISP"); m.Categoria.Should().Be("Figlia"); m.Tags!.Single().Tag.Should().Be("Mare");
        (await t.Cat.ListaAsync("Figlia", false)).Single().PercorsoGerarchico.Should().Be("Padre > Figlia");
        (await new RegoleApi(t.C).ListaAsync()).Single().CategoriaID.Should().BePositive();
        var ing = (await t.Conti.ListaAsync("ING", false)).Single().ContoID;
        (await new SaldiApi(t.C).ListaAsync(ing)).Should().ContainSingle();
        (await new ProiezioniApi(t.C).RicorrentiAsync()).Should().ContainSingle("due utenti avevano la stessa ricorrente");
    }

    [Fact]
    public async Task Giroconto_eliminato_e_modificato_non_resta_a_meta()
    {
        foreach (var eliminaDopo in new[] { false, true })
        {
            var (a, b, c) = await Coppia(); var c2 = await a.ContoAsync("Altro");
            var cat = (await a.Cat.ListaAsync("Banca", false))[0].CategoriaID;
            await a.Mov.InserisciGirocontoAsync(new() { Movimento = "giro", ContoOrigineID = c, ContoDestinazioneID = c2, CategoriaID = cat, Importo = 500, DataMovimento = DateTime.Today });
            await Allinea(a, b);
            var riga = (await a.Mov.RicercaAsync(new()))[0].MovimentoID;
            if (eliminaDopo) { await b.Mov.AggiornaCategoriaAsync(riga, null, "nota"); await Task.Delay(5); await a.Mov.EliminaAsync(riga); }
            else { await a.Mov.EliminaAsync(riga); await Task.Delay(5); await b.Mov.AggiornaCategoriaAsync(riga, null, "nota"); }
            await Allinea(a, b);
            var l = await a.Mov.RicercaAsync(new());
            l.Should().HaveCount(eliminaDopo ? 0 : 2); l.Sum(m => m.Importo).Should().Be(0);
        }
    }

    [Fact]
    public async Task Ricorrente_confermata_su_entrambi_i_telefoni_resta_una()
    {
        var (a, b, c) = await Coppia();
        foreach (var t in new[] { a, b })
            (await new ProiezioniApi(t.C).SalvaRicorrenteAsync(new(null, "Affitto", c, null, "AFFITTO CASA", -800, 1, 5, new DateTime(2026, 1, 5), null, ContiInTasca.Shared.Proiezioni.StatoRicorrente.Confermata))).Errore.Should().BeNull();
        await Allinea(a, b);
        (await new ProiezioniApi(a.C).RicorrentiAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task File_sovrapposti_con_causale_generica_non_perdono_spese()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync();
        async Task<int> Imp(params (string, string, string, decimal)[] r) => (await t.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(Ing(r)), "x"))!.RigheInserite;
        (await Imp(("01/12/2026", "PAGAMENTO CARTA", "presso BAR", -10))).Should().Be(1);
        (await Imp(("01/12/2026", "PAGAMENTO CARTA", "presso BAR", -10), ("01/12/2026", "PAGAMENTO CARTA", "presso LIBRERIA", -10))).Should().Be(1);
        (await Imp(("01/12/2026", "PAGAMENTO CARTA", "presso BAR", -10), ("01/12/2026", "PAGAMENTO CARTA", "presso BAR", -10), ("01/12/2026", "PAGAMENTO CARTA", "presso LIBRERIA", -10))).Should().Be(1, "un secondo caffè nel file più completo");
        (await t.Mov.RicercaAsync(new())).Sum(m => m.Importo).Should().Be(-30);
    }

    [Fact]
    public async Task Tipologie_di_conto_create_su_due_telefoni_non_si_scambiano()
    {
        var (a, b, _) = await Coppia();
        var ta = (await new TipologieContiApi(a.C).CreaAsync(new("Buoni pasto", false, null, DateTime.Today)))!.Value;
        await new TipologieContiApi(b.C).CreaAsync(new("Prepagata", true, 1, DateTime.Today));
        await new TipologieContiApi(b.C).CreaAsync(new("Buoni pasto", false, null, DateTime.Today));
        await a.Conti.CreaAsync(new() { Conto = "Ticket", ContoTipologiaID = ta, DataInizio = DateTime.Today });
        await Allinea(a, b);
        (await b.Conti.ListaAsync("Ticket", false)).Single().ContoTipologia.Should().Be("Buoni pasto");
        (await new TipologieContiApi(a.C).ListaAsync("Buoni")).Should().ContainSingle();
    }

    [Fact]
    public async Task Scrittura_non_riuscita_riporta_la_memoria_a_com_era()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync(); var cat = (await t.Cat.ListaAsync("Spesa", false))[0].CategoriaID;
        var req = new InserimentoSpesaRequest { Movimento = "x", ContoID = c, CategoriaID = cat, Importo = -1, DataMovimento = DateTime.Today };
        var blocca = Path.Combine(t.Cart, "archivio.dat.tmp"); Directory.CreateDirectory(blocca);
        (await t.Mov.InserisciSpesaAsync(req)).Should().BeNull();
        Directory.Delete(blocca);
        (await t.Mov.RicercaAsync(new())).Should().BeEmpty();
        (await t.Mov.InserisciSpesaAsync(req)).Should().NotBeNull(); (await t.Mov.RicercaAsync(new())).Should().ContainSingle();
    }

    [Fact]
    public void Le_date_si_salvano_senza_fuso_orario()
    {
        var m = new CntMovimenti { MovimentoID = 1, DataMovimento = DateTime.SpecifyKind(new DateTime(2026, 12, 1), DateTimeKind.Local) };
        var j = JsonSerializer.Serialize(m, ArchivioJson.Default.CntMovimenti); j.Should().Contain("\"2026-12-01T00:00:00.0000000\"");
        JsonSerializer.Deserialize("{\"DataMovimento\":\"2026-12-01T00:00:00-05:00\"}", ArchivioJson.Default.CntMovimenti)!.DataMovimento.Should().Be(new DateTime(2026, 12, 1));
    }

    [Fact]
    public async Task Categoria_corretta_a_mano_vince_su_quella_automatica_quando_si_tolgono_i_doppioni()
    {
        foreach (var suA in new[] { true, false })
        {
            var (a, b, c) = await Coppia(); var file = Ing(("01/12/2026", "Pagamento", "presso CONAD", -9m));
            var (chi, altro) = suA ? (a, b) : (b, a);
            await chi.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(file), "x");
            var regali = (await chi.Cat.ListaAsync("Regali", false))[0].CategoriaID;
            await chi.Mov.AggiornaCategoriaAsync((await chi.Mov.RicercaAsync(new()))[0].MovimentoID, regali, "regalo"); await Task.Delay(5);
            await altro.Imp.ImportaAsync(c, FormatoFileImport.IngDirect_A1, new MemoryStream(file), "x");
            await Allinea(a, b);
            var m = (await a.Mov.RicercaAsync(new())).Single(); m.Categoria.Should().Be("Regali"); m.Descrizione.Should().Be("regalo");
        }
    }

    [Fact]
    public async Task Movimento_con_categoria_disattivata_resta_modificabile()
    {
        var t = new Telefono(); await t.G.NuovoAsync(); var c = await t.ContoAsync(); var m = await Spesa(t, c, -5, "x", "Regali");
        var cat = (await t.Mov.RicercaAsync(new()))[0].CategoriaID!.Value; await t.Cat.DisattivaAsync(cat);
        (await t.Mov.AggiornaCategoriaAsync(m, cat, "nuova descrizione")).Errore.Should().BeNull();
    }

    // ───────── blocco ─────────

    [Fact]
    public async Task Serratura_si_richiude_dopo_il_tempo_scelto_e_non_si_disattiva_senza_sblocco()
    {
        var p = new Finta(); var s = new Serratura(p);
        (await s.ApriAsync()).Should().BeTrue(); s.Secondi = 0; s.InSecondoPiano(); s.InPrimoPiano(); s.Aperta.Should().BeFalse();
        p.Ok = false; (await s.ApriAsync()).Should().BeFalse(); s.Aperta.Should().BeFalse();
        (await s.ImpostaAsync(false)).Should().BeFalse(); s.Attivo.Should().BeTrue();
    }
}
