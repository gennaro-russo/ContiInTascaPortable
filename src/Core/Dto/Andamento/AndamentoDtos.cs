using ContiInTasca.Shared.Dashboard;

namespace ContiInTasca.Shared.Andamento;

/// <summary>Parametri di filtro per il report andamento avanzato.</summary>
public sealed record FiltroAndamentoRequest(
    /// <summary>IDs dei conti da includere. Null/vuoto = tutti i conti visibili.</summary>
    IReadOnlyList<int>? ContiIds,
    /// <summary>IDs delle categorie da includere. Null/vuoto = tutte le categorie.</summary>
    IReadOnlyList<int>? CategorieIds,
    DateTime DataDa,
    DateTime DataA,
    /// <summary>IDs dei tag (OR). Null/vuoto = nessun filtro tag.</summary>
    IReadOnlyList<int>? TagIds = null);

/// <summary>Punto del grafico giornaliero (entrate e uscite di un singolo giorno).</summary>
public sealed record PuntoAndamentoAvanzatoDto(
    DateTime Giorno,
    decimal Entrate,
    decimal Uscite);

/// <summary>Riepilogo entrate/uscite per singolo conto nel periodo filtrato.</summary>
public sealed record RiepilogoContoDto(
    int ContoID,
    string Conto,
    decimal Entrate,
    decimal Uscite);

/// <summary>Riepilogo importo (assoluto) per categoria nel periodo filtrato.</summary>
public sealed record RiepilogoCategoriaDto(
    int? CategoriaID,
    string Categoria,
    decimal Importo);

/// <summary>Risposta completa del report andamento avanzato.</summary>
public sealed record AndamentoAvanzatoDto(
    IReadOnlyList<PuntoAndamentoAvanzatoDto> Punti,
    decimal TotaleEntrate,
    decimal TotaleUscite,
    IReadOnlyList<RiepilogoContoDto> PerConto,
    IReadOnlyList<RiepilogoCategoriaDto> PerCategoria,
    IReadOnlyList<FettaCategoriaDto>? SpesePerCategoriaPadre = null,
    IReadOnlyList<FettaCategoriaDto>? SpesePerCategoriaLivello2 = null,
    IReadOnlyList<RiepilogoTagDto>? PerTag = null);

/// <summary>Riepilogo per tag nel periodo filtrato (un movimento con più tag conta in ciascuno).</summary>
public sealed record RiepilogoTagDto(
    int TagID,
    string Tag,
    string? Colore,
    int NumeroMovimenti,
    decimal Entrate,
    decimal Uscite);
