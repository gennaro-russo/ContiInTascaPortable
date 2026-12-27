namespace ContiInTasca.Shared.TipologieConti;

public sealed record ContoTipologiaDto(
    int ContoTipologiaID,
    string ContoTipologia,
    bool IsContoBancario,
    byte? ContoBancarioTipologiaID,
    string? TipoContoBancario,
    DateTime DataInizio,
    DateTime? DataFine);

public sealed record CreaTipologiaContoRequest(string ContoTipologia, bool IsContoBancario, byte? ContoBancarioTipologiaID, DateTime DataInizio);

public sealed record ModificaTipologiaContoRequest(int ContoTipologiaID, string ContoTipologia, bool IsContoBancario, byte? ContoBancarioTipologiaID);

public sealed record RicercaTipologieContiRequest
{
    public string? Ricerca { get; set; }    // su ContoTipologia (req. §3.1.2) — mutabile per binding
}
