using ContiInTasca.Archivio;
using ContiInTasca.Service.Andamento;
using ContiInTasca.Service.Banche;
using ContiInTasca.Service.Categorie;
using ContiInTasca.Service.Conti;
using ContiInTasca.Service.Dashboard;
using ContiInTasca.Service.ImportExcel;
using ContiInTasca.Service.ImportExcel.Parsers;
using ContiInTasca.Service.Movimenti;
using ContiInTasca.Service.Proiezioni;
using ContiInTasca.Service.Regole;
using ContiInTasca.Service.Saldi;
using ContiInTasca.Service.Tags;
using ContiInTasca.Service.TipologieConti;
using ContiInTasca.Shared.Andamento;
using ContiInTasca.Shared.Banche;
using ContiInTasca.Shared.Categorie;
using ContiInTasca.Shared.Conti;
using ContiInTasca.Shared.Dashboard;
using ContiInTasca.Shared.ImportExcel;
using ContiInTasca.Shared.Movimenti;
using ContiInTasca.Shared.Proiezioni;
using ContiInTasca.Shared.Regole;
using ContiInTasca.Shared.Saldi;
using ContiInTasca.Shared.Tags;
using ContiInTasca.Shared.TipologieConti;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContiInTasca.App.Services.Api;

// Stesse classi e stessi metodi dei client HTTP dell'app con server: le pagine non cambiano,
// ma qui ogni chiamata lavora sull'archivio del telefono.

/// <summary>Esito di un'operazione, con gli stessi nomi usati dalle pagine per le risposte HTTP.</summary>
public sealed record Esito(string? Errore)
{
    public bool IsSuccessStatusCode => Errore is null;
    public Testo Content => new(Errore ?? "");
    public sealed record Testo(string Valore) { public Task<string> ReadAsStringAsync() => Task.FromResult(Valore); }
}

public abstract class ApiLocale(CustodeArchivio custode)
{
    protected const int Utente = ArchivioDati.Utente;
    protected static readonly ContestoTag Ctx = new(Utente, null, true);

    protected Task<R> Fai<R>(Func<ContiInTascaDbContext, Task<R>> op) => custode.EseguiAsync(a => op(new ContiInTascaDbContext(a)));

    /// <summary>Per gli errori previsti (dati non validi) ritorna il messaggio; gli altri risalgono e finiscono nel log.</summary>
    protected async Task<Esito> Prova(Func<ContiInTascaDbContext, Task> op)
    {
        try { await Fai(async db => { await op(db); return 0; }); return new Esito((string?)null); }
        catch (InvalidOperationException ex) { return new Esito(ex.Message); }
    }

    protected async Task<(R? Valore, string? Errore)> ProvaCon<R>(Func<ContiInTascaDbContext, Task<R>> op)
    {
        try { return (await Fai(op), null); }
        catch (InvalidOperationException ex) { return (default, ex.Message); }
    }

    /// <summary>Come i client originali: null se i dati non sono validi.</summary>
    protected async Task<R?> ONull<R>(Func<ContiInTascaDbContext, Task<R>> op) where R : struct
    {
        try { return await Fai(op); }
        catch (InvalidOperationException) { return null; }
    }
}

public sealed class MovimentiApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<MovimentoDto>> RicercaAsync(RicercaMovimentiRequest f) => Fai(db => new MovimentiService(db).ListaAsync(f, null, Utente));
    public Task<IReadOnlyList<SaldoContoDto>> SaldiAsync() => Fai(db => new MovimentiService(db).SaldiAsync(null));
    public Task<int?> InserisciSpesaAsync(InserimentoSpesaRequest r) => ONull(db => new MovimentiService(db).InserisciSpesaAsync(r, null));
    public Task<Guid?> InserisciGirocontoAsync(InserimentoGirocontoRequest r) => ONull(db => new MovimentiService(db).InserisciGirocontoAsync(r, null));
    public Task<Esito> EliminaAsync(int id) => Prova(db => new MovimentiService(db).EliminaAsync(id, null));
    public Task<Esito> AggiornaCategoriaAsync(int id, int? cat, string? descr) => Prova(db => new MovimentiService(db).AggiornaCategoriaAsync(id, cat, descr, null));
    public async Task<byte[]?> ExportExcelAsync(RicercaMovimentiRequest f) => await Fai(db => new MovimentiService(db).EsportaXlsxAsync(f, null, Utente));
    public Task<IReadOnlyList<MovimentoDto>> NonCategorizzatiAsync(string k) => Fai(db => new MovimentiService(db).NonCategorizzatiPerKeywordAsync(k, null));
    public Task<IReadOnlyList<CategoriaSuggeritaDto>> CategorieSuggeriteAsync(int id) => Fai(db => new MovimentiService(db).CategorieSuggeriteAsync(id, null));
    public Task<IReadOnlyList<MovimentoDto>> NonCategorizzatiPerCategoriaAsync(int cat, int? escludi = null) => Fai(db => new MovimentiService(db).NonCategorizzatiPerCategoriaAsync(cat, escludi, null));
    public Task<int> AssegnaCategoriaMultiplaAsync(int cat, IReadOnlyList<int> ids) => Fai(db => new MovimentiService(db).AssegnaCategoriaMultiplaAsync(cat, ids, null));
    public Task<IReadOnlyList<CategoriaPropostaDto>> ProposteCategorieAsync() => Fai(db => new MovimentiService(db).ProposteCategorieAsync(null));
    public Task<IReadOnlyList<MovimentoDto>> PerIdsAsync(IReadOnlyList<int> ids) => Fai(db => new MovimentiService(db).PerIdsAsync(ids, null));
}

public sealed class ContiApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<ContoDto>> ListaAsync(string? ricerca, bool chiusi) => Fai(db => new ContiService(db).ListaAsync(new() { Ricerca = ricerca, IncludiChiusi = chiusi }, null));
    public Task<int?> CreaAsync(CreaContoRequest r) => ONull(db => new ContiService(db).CreaAsync(r, null));
    public Task<Esito> ModificaAsync(ModificaContoRequest r) => Prova(db => new ContiService(db).ModificaAsync(r, null));
    public Task<Esito> ChiudiAsync(int id) => Prova(db => new ContiService(db).ChiudiAsync(id, null));
}

public sealed class CategorieApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<CategoriaDto>> ListaAsync(string? ricerca, bool disattivate) => Fai(db => new CategorieService(db).ListaAsync(new() { Ricerca = ricerca, IncludiDisattivate = disattivate }));
    public Task<int?> CreaAsync(CreaCategoriaRequest r) => ONull(db => new CategorieService(db).CreaAsync(r));
    public Task<Esito> ModificaAsync(ModificaCategoriaRequest r) => Prova(db => new CategorieService(db).ModificaAsync(r));
    public Task<Esito> DisattivaAsync(int id) => Prova(db => new CategorieService(db).DisattivaAsync(id));
    public Task<IReadOnlyList<CategoriaAliasDto>> AliasAsync(int id) => Fai(db => new CategorieService(db).AliasAsync(id));
    public Task<Esito> AssociaAliasAsync(int id, string alias) => Prova(db => new CategorieService(db).AssociaAliasAsync(new(id, alias)));
    public Task<Esito> RimuoviAliasAsync(int id) => Prova(db => new CategorieService(db).RimuoviAliasAsync(id));
    public async Task<byte[]?> ExportExcelAsync() => await Fai(db => new CategorieExporter(db).EsportaXlsxAsync());
}

public sealed class TagApi(CustodeArchivio c) : ApiLocale(c)
{
    /// <summary>Notifica le pagine aperte quando l'elenco dei tag cambia.</summary>
    public event Action? TagCambiati;

    public Task<IReadOnlyList<TagDto>> ListaAsync() => Fai(db => new TagService(db).ListaAsync(Ctx));
    public Task<IReadOnlyList<TagBreveDto>> VisibiliAsync() => Fai(db => new TagService(db).VisibiliAsync(Ctx));
    public Task<bool> PuoGestireGlobaliAsync() => Task.FromResult(true);
    public async Task<(int? Id, string? Errore)> SalvaAsync(SalvaTagRequest r)
    {
        // Archivio di famiglia: i tag sono sempre comuni.
        var (id, err) = await ProvaCon(db => new TagService(db).SalvaAsync(r with { Visibilita = VisibilitaTag.Globale }, Ctx));
        if (err is null) TagCambiati?.Invoke();
        return (err is null ? id : null, err);
    }
    public async Task<string?> EliminaAsync(int id)
    {
        var e = (await Prova(db => new TagService(db).EliminaAsync(id, Ctx))).Errore;
        if (e is null) TagCambiati?.Invoke();
        return e;
    }
    public async Task<string?> ImpostaTagMovimentoAsync(int mov, IEnumerable<int> tag) => (await Prova(db => new TagService(db).ImpostaTagMovimentoAsync(mov, tag.ToList(), Ctx))).Errore;
    public async Task<(EsitoTagMultiploDto? Esito, string? Errore)> AssociaAsync(AssociaTagMultiplaRequest r)
    {
        var x = await ProvaCon(db => new TagService(db).AssociaMultiplaAsync(r, Ctx));
        if (x.Errore is null) TagCambiati?.Invoke();
        return x;
    }
    public async Task<IReadOnlyList<MovimentoDto>> MovimentiPeriodoAsync(MovimentiPeriodoRequest r) => (await ProvaCon(db => new TagService(db).MovimentiPeriodoAsync(r, Ctx))).Valore ?? [];
}

public sealed class RegoleApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<RegolaCategorizzazioneDto>> ListaAsync() => Fai(db => new RegoleCategorizzazioneService(db).ListaAsync());
    public Task<int?> SalvaAsync(SalvaRegolaRequest r) => ONull(db => new RegoleCategorizzazioneService(db).SalvaAsync(r, Utente));
    public Task<Esito> EliminaAsync(int id) => Prova(db => new RegoleCategorizzazioneService(db).EliminaAsync(id));
    public Task<int> ApplicaAsync() => Fai(db => new RegoleCategorizzazioneService(db).ApplicaAsync(null));
    public Task<IReadOnlyList<MovimentoRegolaDto>> AnteprimaAsync(int id) => Fai(db => new RegoleCategorizzazioneService(db).AnteprimaAsync(id, null));
}

public sealed class SaldiApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<SaldoStoricoDto>> ListaAsync(int conto) => Fai(db => new SaldiService(db).ListaAsync(conto, null));
    public async Task<SaldoStoricoDto?> RegistraAsync(RegistraSaldoRequest r) => (await ProvaCon(db => new SaldiService(db).RegistraAsync(r, null))).Valore;
    public Task<Esito> EliminaAsync(int conto, int saldo) => Prova(db => new SaldiService(db).EliminaAsync(saldo, null));
}

public sealed class AndamentoApi(CustodeArchivio c) : ApiLocale(c)
{
    public async Task<AndamentoAvanzatoDto?> GetAsync(DateTime da, DateTime a, IReadOnlyList<int>? contiIds = null, IReadOnlyList<int>? categorieIds = null, IReadOnlyList<int>? tagIds = null)
        => await Fai(db => new AndamentoService(db).GetAsync(new(contiIds, categorieIds, da, a, tagIds), null, Utente));
}

public sealed class DashboardApi(CustodeArchivio c) : ApiLocale(c)
{
    public async Task<DashboardDto?> GetAsync() => await Fai(db => new DashboardService(db).GetAsync(null));
}

public sealed class ProiezioniApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<SpesaRicorrenteDto>> RicorrentiAsync() => Fai(db => new RicorrentiService(db).ListaAsync(Utente, null));
    public async Task<(int? Id, string? Errore)> SalvaRicorrenteAsync(SalvaSpesaRicorrenteRequest r)
    {
        var (id, e) = await ProvaCon(db => new RicorrentiService(db).SalvaAsync(r, Utente, null));
        return (e is null ? id : null, e);
    }
    public Task<int> CambiaStatoAsync(IReadOnlyList<int> ids, StatoRicorrente s) => Fai(db => new RicorrentiService(db).CambiaStatoAsync(new(ids, s), Utente));
    public async Task<bool> EliminaRicorrenteAsync(int id) => (await Prova(db => new RicorrentiService(db).EliminaAsync(id, Utente))).IsSuccessStatusCode;
    public Task<(EsitoRilevamentoDto? Esito, string? Errore)> RilevaAsync() => ProvaCon(db => new RicorrentiService(db).RilevaAsync(Utente, null));
    public Task<(ProiezioneDto? Dati, string? Errore)> ProiezioneAsync(RichiestaProiezioneRequest r) => ProvaCon(db => new ProiezioniService(db).CalcolaAsync(r, Utente, null));
}

public sealed class BancheApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<BancaDto>> ListaAsync(string? ricerca) => Fai(db => new BancheService(db).ListaAsync(new() { Ricerca = ricerca }));
    public Task<int?> CreaAsync(CreaBancaRequest r) => ONull(db => new BancheService(db).CreaAsync(r));
    public Task<Esito> ModificaAsync(ModificaBancaRequest r) => Prova(db => new BancheService(db).ModificaAsync(r));
    public Task<Esito> EliminaAsync(int id) => Prova(db => new BancheService(db).EliminaAsync(id));
}

public sealed class TipologieContiApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<IReadOnlyList<ContoTipologiaDto>> ListaAsync(string? ricerca) => Fai(db => new TipologieContiService(db).ListaAsync(new() { Ricerca = ricerca }));
    public Task<int?> CreaAsync(CreaTipologiaContoRequest r) => ONull(db => new TipologieContiService(db).CreaAsync(r));
    public Task<Esito> DisattivaAsync(int id) => Prova(db => new TipologieContiService(db).DisattivaAsync(id));
}

public sealed class ImportExcelApi(CustodeArchivio c) : ApiLocale(c)
{
    private static ImportExcelService Svc(ContiInTascaDbContext db) => new(db, new IntesaA19Parser(), new IngA1Parser(), new UnicreditXlsParser(),
        NullLogger<ImportExcelService>.Instance, new RegoleCategorizzazioneService(db));

    public Task<IReadOnlyList<InfoImportContoDto>> InfoContiAsync() => Fai(db => Svc(db).InfoContiAsync(null));
    public async Task<RisultatoImportDto?> ImportaAsync(int conto, FormatoFileImport f, Stream s, string nome) => await Fai(db => Svc(db).ImportaAsync(conto, f, s, null));
    public async Task<RisultatoImportDto?> ValidaAsync(int conto, FormatoFileImport f, Stream s, string nome) => await Fai(db => Svc(db).ValidaAsync(conto, f, s, null));
}

public sealed record PersonaDto(int PersonaID, string Nome, string Cognome);

/// <summary>Intestatari dei conti: servono alle regole per riconoscere i bonifici fra conti di famiglia.</summary>
public sealed class PersoneApi(CustodeArchivio c) : ApiLocale(c)
{
    public Task<List<PersonaDto>> ListaAsync() => Fai(db => Task.FromResult(db.AnaPersone.AsNoTracking().OrderBy(p => p.Cognome).ThenBy(p => p.Nome)
        .Select(p => new PersonaDto(p.PersonaID, p.Nome, p.Cognome)).ToList()));
    public Task<Esito> AggiungiAsync(string nome, string cognome) => Prova(async db =>
    {
        nome = nome.Trim(); cognome = cognome.Trim();
        if (nome.Length < 2 || cognome.Length < 2) throw new InvalidOperationException("Indica nome e cognome.");
        if (await db.AnaPersone.AnyAsync(p => EF.Uguali(p.Nome, nome) && EF.Uguali(p.Cognome, cognome))) throw new InvalidOperationException("Persona già presente.");
        db.AnaPersone.Add(new() { Nome = nome, Cognome = cognome });
        await db.SaveChangesAsync();
    });
    public Task<Esito> EliminaAsync(int id) => Prova(async db =>
    {
        if (await db.AnaPersone.FirstOrDefaultAsync(p => p.PersonaID == id) is { } p) { db.AnaPersone.Remove(p); await db.SaveChangesAsync(); }
    });
}
