using ContiInTasca.Shared.Saldi;
using ContiInTasca.Shared.Tags;

namespace ContiInTasca.Shared.Movimenti;

public sealed record MovimentoDto(
    int MovimentoID,
    string Movimento,
    DateTime DataMovimento,
    DateTime DataContabile,
    decimal Importo,
    byte TipoMovimentoID,
    string TipoMovimento,
    Guid? GirocontoID,
    int? CategoriaID,
    string? Categoria,
    int ContoID,
    string Conto,
    int? BancaID,
    string? Banca,
    int? MovimentoBancarioID,
    string? Note,
    string? Descrizione = null,   // descrizione libera dell'utente (in coda con default per compatibilità costruttori)
    IReadOnlyList<TagBreveDto>? Tags = null);   // tag visibili all'utente corrente

/// <summary>Inserimento manuale di una Spesa/Entrata (singolo conto).</summary>
public sealed record InserimentoSpesaRequest
{
    public required string Movimento { get; init; }
    public required int ContoID { get; init; }
    public required int CategoriaID { get; init; }
    public required decimal Importo { get; init; }
    public required DateTime DataMovimento { get; init; }
    public DateTime? DataContabile { get; init; }
    public string? Note { get; init; }
}

/// <summary>
/// Aggiornamento di categoria e descrizione di un movimento (dialog "Modifica movimento").
/// CategoriaID null = nessuna categoria; Descrizione null/vuota = descrizione rimossa.
/// </summary>
public sealed record AggiornaCategoriaMovimentoRequest(int? CategoriaID, string? Descrizione = null);

/// <summary>Assegnazione di una categoria a più movimenti contemporaneamente.</summary>
public sealed record AssegnaCategoriaMultiplaRequest(int CategoriaID, IReadOnlyList<int> MovimentiIDs);

/// <summary>
/// Proposta di categoria ricavata dall'analisi di causali/note dei movimenti non categorizzati.
/// Porta gli ID dei movimenti coinvolti (così l'anteprima e l'associazione funzionano anche per
/// le regole non testuali, es. accrediti di alimentazione conto).
/// </summary>
public sealed record CategoriaPropostaDto(
    string Keyword,
    int Conteggio,
    decimal ImportoTotale,
    string EsempioCausale,
    IReadOnlyList<int> MovimentiIDs);

/// <summary>Richiesta di movimenti per lista di ID (anteprima proposta).</summary>
public sealed record MovimentiPerIdsRequest(IReadOnlyList<int> MovimentiIDs);

/// <summary>
/// Categoria suggerita per un movimento: un alias in anagrafica (CntCategorieAlias)
/// compare nella causale o nelle note del movimento. Ordinata per specificità
/// (alias più lungo prima). Serve a individuare al volo negozio → categoria merceologica.
/// </summary>
public sealed record CategoriaSuggeritaDto(int CategoriaID, string Categoria, string Alias);

/// <summary>Giroconto: genera 2 movimenti collegati dallo stesso GirocontoID.</summary>
public sealed record InserimentoGirocontoRequest
{
    public required string Movimento { get; init; }
    public required int ContoOrigineID { get; init; }
    public required int ContoDestinazioneID { get; init; }
    public required int CategoriaID { get; init; }
    public required decimal Importo { get; init; }    // sempre positivo
    public required DateTime DataMovimento { get; init; }
    public DateTime? DataContabile { get; init; }
    public string? Note { get; init; }
}

/// <summary>Filtri ricerca movimenti: rapido + avanzato (req. §5.1.2-§5.1.3). Proprietà mutabili per supportare il two-way binding di MudBlazor.</summary>
public sealed record RicercaMovimentiRequest
{
    public string? RicercaVeloce { get; set; }    // Movimento, Categoria, Conto, Importo, Note
    public string? Movimento { get; set; }
    public IReadOnlyList<int>? CategorieID { get; set; }
    /// <summary>True = solo movimenti SENZA categoria.</summary>
    public bool? SenzaCategoria { get; set; }
    public IReadOnlyList<int>? ContiID { get; set; }
    public IReadOnlyList<int>? BancheID { get; set; }
    public decimal? ImportoDa { get; set; }
    public decimal? ImportoA { get; set; }
    public DateTime? DataMovimentoDa { get; set; }
    public DateTime? DataMovimentoA { get; set; }
    public DateTime? DataContabileDa { get; set; }
    public DateTime? DataContabileA { get; set; }
    public string? Note { get; set; }
    public string? Descrizione { get; set; }
    /// <summary>Tag selezionati: movimenti che hanno almeno uno (TagTutti=false, OR) o tutti (TagTutti=true, AND) i tag.</summary>
    public IReadOnlyList<int>? TagIDs { get; set; }
    public bool TagTutti { get; set; }
    /// <summary>True = solo movimenti SENZA alcun tag (visibile).</summary>
    public bool? SenzaTag { get; set; }
    public int Pagina { get; set; } = 1;
    public int RigheXPagina { get; set; } = 100;
}

/// <summary>
/// Saldi per conto (req. §5.1.6).
/// - SaldoCorrente: saldo calcolato come somma dei movimenti del conto.
/// - SaldoBancarioContabile/Disponibile: saldo denormalizzato su CntConti (es. sync PSD2).
/// - UltimoSaldoStoricizzato / DataUltimoSaldoStoricizzato / OrigineUltimoSaldoStoricizzato:
///   ultimo record di CntContiSaldiStorico (per data più recente), con la modalità di rilevamento.
/// - DifferenzaStoricizzato = SaldoCorrente − UltimoSaldoStoricizzato.
/// </summary>
public sealed record SaldoContoDto(
    int ContoID,
    string Conto,
    string? Banca,
    string Valuta,
    decimal SaldoCorrente,
    decimal? SaldoBancarioContabile,
    decimal? SaldoBancarioDisponibile,
    DateTime? DataUltimoAggiornamentoSaldo,
    decimal? Differenza,
    decimal? UltimoSaldoStoricizzato = null,
    DateTime? DataUltimoSaldoStoricizzato = null,
    OrigineSaldo? OrigineUltimoSaldoStoricizzato = null,
    decimal? DifferenzaStoricizzato = null);
