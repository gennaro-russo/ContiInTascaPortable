namespace ContiInTasca.Shared.Banche;

public sealed record BancaDto(int BancaID, string Banca, int? IndirizzoID, string? Indirizzo);

public sealed record CreaBancaRequest(string Banca, int? IndirizzoID);

public sealed record ModificaBancaRequest(int BancaID, string Banca, int? IndirizzoID);

public sealed record RicercaBancheRequest
{
    public string? Ricerca { get; set; }    // su Banca + Indirizzo (req. §3.2.2) — mutabile per binding
}
