using ContiInTasca.Shared.Tags;

namespace ContiInTasca.Shared.Regole;

/// <summary>Direzione del movimento su cui agisce la regola.</summary>
public enum DirezioneRegola : byte
{
    Qualsiasi = 0,
    Entrata = 1,   // importo > 0
    Uscita = 2     // importo < 0
}

/// <summary>Regola speciale di categorizzazione (lettura).</summary>
public sealed record RegolaCategorizzazioneDto(
    int RegolaID,
    string? Descrizione,
    int? ContoPartenzaID,
    string? ContoPartenza,
    int? ContoArrivoID,
    string? ContoArrivo,
    string? IbanArrivo,
    DirezioneRegola Direzione,
    string? NoteLike,
    int? CategoriaID,
    string? Categoria,
    int Priorita,
    bool Attivo,
    IReadOnlyList<TagBreveDto>? Tags = null);

/// <summary>Movimento mostrato nell'anteprima di una regola (cosa verrebbe categorizzato).</summary>
public sealed record MovimentoRegolaDto(
    int MovimentoID,
    DateTime Data,
    string Causale,
    string Conto,
    decimal Importo,
    string? Note);

/// <summary>Creazione/aggiornamento di una regola (RegolaID null = nuova).</summary>
public sealed record SalvaRegolaRequest(
    int? RegolaID,
    string? Descrizione,
    int? ContoPartenzaID,
    int? ContoArrivoID,
    string? IbanArrivo,
    DirezioneRegola Direzione,
    string? NoteLike,
    int? CategoriaID,
    int Priorita,
    bool Attivo,
    /// <summary>Tag assegnati dalla regola (facoltativi; obbligatori se manca la categoria).</summary>
    IReadOnlyList<int>? TagIDs = null);
