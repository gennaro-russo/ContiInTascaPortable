namespace ContiInTasca.Service.ImportExcel.Parsers;

/// <summary>Riga "grezza" prodotta da un parser, prima della riconciliazione con il conto/categorie.</summary>
public sealed class RigaImportRaw
{
    public int RigaFile { get; init; }
    public DateTime DataMovimento { get; init; }
    public DateTime DataContabile { get; init; }
    public decimal Importo { get; init; }
    public string Causale { get; init; } = string.Empty;
    public string? Categoria { get; init; }       // hint per riconciliazione alias
    public string? Note { get; init; }
    public string? IbanFile { get; init; }        // estratto dal file (per verifica conto, §5.2.1.4)
    public string? Errore { get; init; }
}

/// <summary>
/// Risultato del parsing di un file: le righe movimento + (opzionale) i saldi dichiarati dal file.
/// ING espone sia il Saldo iniziale che quello finale; UniCredit il solo Saldo finale; Intesa nessuno.
/// </summary>
public sealed class RisultatoParse
{
    public IReadOnlyList<RigaImportRaw> Righe { get; init; } = Array.Empty<RigaImportRaw>();
    public decimal? SaldoIniziale { get; init; }
    public decimal? SaldoFinale { get; init; }

    public static RisultatoParse Solo(IReadOnlyList<RigaImportRaw> righe) => new() { Righe = righe };
}

public interface IExcelParser
{
    /// <summary>Estrae le righe grezze (ed eventuali saldi) dal file. Eccezioni → InvalidOperationException con messaggio utente.</summary>
    Task<RisultatoParse> ParsaAsync(Stream file, CancellationToken ct = default);
}
