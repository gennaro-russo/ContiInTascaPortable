namespace ContiInTasca.Shared.Conti;

public sealed record ContoDto(
    int ContoID,
    int ContoTipologiaID,
    string ContoTipologia,
    bool IsContoBancario,
    string Conto,
    DateTime DataInizio,
    DateTime? DataFine,
    int? BancaID,
    string? Banca,
    string? IBAN,
    string Valuta,
    int? ConsensoID,
    decimal? SaldoBancarioContabile,
    decimal? SaldoBancarioDisponibile,
    DateTime? DataUltimoAggiornamentoSaldo);

public sealed record CreaContoRequest
{
    public required int ContoTipologiaID { get; init; }
    public required string Conto { get; init; }
    public required DateTime DataInizio { get; init; }
    public int? BancaID { get; init; }
    public string? IBAN { get; init; }
    public string? SwiftBic { get; init; }
    public string Valuta { get; init; } = "EUR";
}

public sealed record ModificaContoRequest
{
    public required int ContoID { get; init; }
    public required int ContoTipologiaID { get; init; }
    public required string Conto { get; init; }
    public int? BancaID { get; init; }
    public string? IBAN { get; init; }
    public string? SwiftBic { get; init; }
}

public sealed record RicercaContiRequest
{
    public string? Ricerca { get; set; }            // su ContoTipologia + Conto + Banca (req. §3) — mutabile per binding
    public bool IncludiChiusi { get; set; }
}
