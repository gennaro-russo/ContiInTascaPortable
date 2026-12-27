namespace ContiInTasca.Shared.Saldi;

/// <summary>Origine di un saldo storicizzato.</summary>
public enum OrigineSaldo : byte
{
    Manuale = 1,
    Import = 2
}

/// <summary>
/// Riga dello storico saldi di un conto, con il confronto fra saldo registrato e
/// saldo ricostruito dai movimenti.
/// SaldoDaMovimenti = [saldo precedente] + [somma movimenti dal giorno del saldo precedente
/// (escluso) fino al giorno di questo saldo (incluso)]. Null per il primo saldo (manca il precedente).
/// Differenza = Saldo - SaldoDaMovimenti. Zero = quadratura OK.
/// </summary>
public sealed record SaldoStoricoDto(
    int ContoSaldoStoricoID,
    int ContoID,
    DateTime DataSaldo,
    decimal Saldo,
    OrigineSaldo Origine,
    decimal? SaldoDaMovimenti,
    decimal? Differenza);

/// <summary>Richiesta di registrazione/aggiornamento manuale di un saldo a una certa data.</summary>
public sealed record RegistraSaldoRequest(
    int ContoID,
    DateTime DataSaldo,
    decimal Saldo);
