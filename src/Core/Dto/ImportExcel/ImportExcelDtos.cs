namespace ContiInTasca.Shared.ImportExcel;

public enum FormatoFileImport
{
    /// <summary>Intesa Sanpaolo Excel con intestazioni in A19 (req. §5.2.1).</summary>
    IntesaSanpaolo_A19 = 1,
    /// <summary>ING Direct Excel con intestazioni in A1 (req. §5.2.2).</summary>
    IngDirect_A1 = 2,
    /// <summary>UniCredit export XLS (BIFF8): 5 colonne, intestazioni riga 5, date come OA-float.</summary>
    Unicredit_XLS = 3
}

/// <summary>Riga di anteprima/risultato per ogni movimento elaborato dall'import.</summary>
public sealed record RigaImportDto(
    int Riga,
    DateTime DataMovimento,
    DateTime DataContabile,
    decimal Importo,
    string Causale,
    string? Categoria,
    string? Note,
    bool Duplicato,
    bool Inserito,
    string? Errore);

public sealed record RisultatoImportDto(
    int ContoID,
    string Conto,
    FormatoFileImport Formato,
    int TotaleRighe,
    int RigheInserite,
    int RigheDuplicate,
    int RigheErrore,
    decimal TotaleImporti,
    IReadOnlyList<RigaImportDto> Dettaglio,
    decimal? SaldoIniziale = null,
    DateTime? DataSaldoIniziale = null,
    decimal? SaldoFinale = null,
    DateTime? DataSaldoFinale = null,
    int RigheNonCategorizzate = 0,
    IReadOnlyList<MerchantNonMappatoDto>? MerchantNonMappati = null,
    int RigheInAttesa = 0,
    IReadOnlyList<PossibileDoppioneDto>? PossibiliDoppioni = null);

/// <summary>Riga nuova con stesso giorno e importo di un movimento già presente, ma testi che non si assomigliano: decide l'utente.</summary>
public sealed record PossibileDoppioneDto(DateTime Data, decimal Importo, string TestoFile, string TestoArchivio);

/// <summary>
/// Merchant/causale ricorrente che NON ha trovato una regola di categoria, con quante righe lo
/// citano. Usato nell'anteprima per proporre all'utente la creazione della regola (categoria/sottocategoria).
/// </summary>
public sealed record MerchantNonMappatoDto(string Merchant, int Conteggio);

public sealed record AvviaImportRequest(int ContoID, FormatoFileImport Formato);

/// <summary>Info aggregate sui movimenti già importati per un conto (usate nella UI Import Excel).</summary>
public sealed record InfoImportContoDto(
    int ContoID,
    string Conto,
    string? Banca,
    DateTime? DataMinImport,
    DateTime? DataMaxImport,
    int NumMovimenti);
