namespace ContiInTasca.Shared.Proiezioni;

/// <summary>Stato di una spesa/entrata ricorrente.</summary>
public enum StatoRicorrente : byte
{
    /// <summary>Rilevata automaticamente dallo storico, da confermare.</summary>
    Proposta = 1,
    /// <summary>Confermata: entra nelle proiezioni.</summary>
    Confermata = 2,
    /// <summary>Scartata: non verrà più proposta.</summary>
    Ignorata = 3
}

/// <summary>Spesa/entrata ricorrente (lettura).</summary>
public sealed record SpesaRicorrenteDto(
    int SpesaRicorrenteID,
    string Descrizione,
    int ContoID,
    string Conto,
    int? CategoriaID,
    string? Categoria,
    string? ParolaChiave,
    /// <summary>&lt;0 uscita, &gt;0 entrata.</summary>
    decimal ImportoPrevisto,
    /// <summary>Ogni quanti mesi: 1, 2, 3, 6, 12.</summary>
    byte Frequenza,
    byte? GiornoMese,
    DateTime DataInizio,
    DateTime? DataFine,
    StatoRicorrente Stato,
    /// <summary>Movimenti dello storico riconosciuti come occorrenze (ultimi 18 mesi).</summary>
    int Occorrenze,
    DateTime? UltimaOccorrenza,
    DateTime? ProssimaScadenza,
    /// <summary>Impatto medio mensile (ImportoPrevisto / Frequenza).</summary>
    decimal ImportoMensile);

/// <summary>Creazione/modifica di una ricorrente (SpesaRicorrenteID null = nuova, inserita già Confermata).</summary>
public sealed record SalvaSpesaRicorrenteRequest(
    int? SpesaRicorrenteID,
    string Descrizione,
    int ContoID,
    int? CategoriaID,
    string? ParolaChiave,
    decimal ImportoPrevisto,
    byte Frequenza,
    byte? GiornoMese,
    DateTime DataInizio,
    DateTime? DataFine,
    StatoRicorrente Stato);

/// <summary>Cambio di stato di più ricorrenti (conferma/ignora in blocco).</summary>
public sealed record CambiaStatoRicorrentiRequest(IReadOnlyList<int> IDs, StatoRicorrente Stato);

/// <summary>Esito del rilevamento automatico.</summary>
public sealed record EsitoRilevamentoDto(int Nuove, int Aggiornate, int Rimosse);

/// <summary>Parametri della proiezione.</summary>
public sealed record RichiestaProiezioneRequest(
    /// <summary>Mesi da proiettare (default 12, max 24).</summary>
    int Mesi = 12,
    /// <summary>Mesi di storico per le medie per categoria (default 12, max 36).</summary>
    int MesiStorico = 12,
    /// <summary>Conti da includere. Null/vuoto = tutti i conti visibili.</summary>
    IReadOnlyList<int>? ContiID = null);

/// <summary>Saldo di fine mese (storico e previsto) di un conto.</summary>
public sealed record SerieSaldoContoDto(
    int ContoID,
    string Conto,
    decimal SaldoAttuale,
    /// <summary>Saldi a fine mese degli ultimi MesiStorico mesi (dal più vecchio).</summary>
    IReadOnlyList<decimal> Storico,
    /// <summary>Saldi previsti a fine mese per i prossimi Mesi mesi.</summary>
    IReadOnlyList<decimal> Previsto);

/// <summary>Previsione mensile di una macro-categoria (radice): importo con segno (&lt;0 uscite).</summary>
public sealed record ProiezioneCategoriaDto(
    int? CategoriaID,
    string Categoria,
    /// <summary>Media mensile storica (movimenti NON coperti da ricorrenti).</summary>
    decimal MediaMensile,
    /// <summary>Media mensile delle ricorrenti confermate di questa categoria.</summary>
    decimal RicorrentiMensile,
    IReadOnlyList<decimal> Previsto);

/// <summary>Entrate/uscite di un mese: reale (storico) o previsto.</summary>
public sealed record ConfrontoMeseDto(
    DateTime Mese,
    decimal Entrate,
    decimal Uscite,
    bool Previsto);

/// <summary>Risultato della proiezione.</summary>
public sealed record ProiezioneDto(
    DateTime DataCalcolo,
    /// <summary>Primo giorno dei mesi storici (dal più vecchio).</summary>
    IReadOnlyList<DateTime> MesiStorici,
    /// <summary>Primo giorno dei mesi previsti (il primo è il mese corrente, per la parte residua).</summary>
    IReadOnlyList<DateTime> MesiPrevisti,
    IReadOnlyList<SerieSaldoContoDto> SaldiPerConto,
    IReadOnlyList<ProiezioneCategoriaDto> PerCategoria,
    IReadOnlyList<ConfrontoMeseDto> Confronto,
    int RicorrentiConfermate,
    int RicorrentiDaConfermare);
