namespace ContiInTasca.Shared.Dashboard;

public sealed record BilancioDto(decimal Entrate, decimal Uscite);

public sealed record BilancioContoDto(int ContoID, string Conto, decimal Entrate, decimal Uscite);

public sealed record PuntoAndamentoDto(DateTime Giorno, decimal Entrate, decimal Uscite);

public sealed record UltimoImportDto(
    int ContoID, string Conto, string? Banca,
    DateTime? UltimoImport,
    int? NumMovimenti, decimal? SommaImporti);

/// <summary>Aggregato per categoria: importo assoluto totale dei movimenti collegati alla categoria.</summary>
public sealed record FettaCategoriaDto(int CategoriaID, string Categoria, decimal Importo);

public sealed record DashboardDto(
    BilancioDto BilancioTotale,
    IReadOnlyList<BilancioContoDto> BilanciPerConto,
    IReadOnlyList<PuntoAndamentoDto> Andamento31Giorni,
    IReadOnlyList<UltimoImportDto> UltimiImportBancari,
    IReadOnlyList<FettaCategoriaDto> SpesePerCategoriaPadre,
    IReadOnlyList<FettaCategoriaDto> SpesePerCategoriaLivello2,
    DateTime? SpesePeriodoDa = null,
    DateTime? SpesePeriodoA = null,
    int MovimentiSenzaCategoria = 0);
