
namespace ContiInTasca.Shared.Tags;

/// <summary>Visibilità di un tag: Personale = solo il creatore; Globale = tutti (gestione solo admin).</summary>
public enum VisibilitaTag : byte
{
    Personale = 1,
    Globale = 2
}

/// <summary>Tag in forma compatta (chip sui movimenti, selettori).</summary>
public sealed record TagBreveDto(int TagID, string Tag, string? Colore, VisibilitaTag Visibilita = VisibilitaTag.Personale);

/// <summary>Tag per la pagina di gestione: con statistiche sui movimenti collegati (visibili all'utente).</summary>
public sealed record TagDto(
    int TagID,
    string Tag,
    string? Colore,
    VisibilitaTag Visibilita,
    int UtenteID,
    string? Proprietario,
    /// <summary>True se l'utente corrente può modificare/eliminare il tag.</summary>
    bool Modificabile,
    int NumeroMovimenti,
    decimal TotaleEntrate,
    decimal TotaleUscite,
    DateTime? PrimoMovimento,
    DateTime? UltimoMovimento);

/// <summary>Creazione/modifica di un tag (TagID null = nuovo).</summary>
public sealed record SalvaTagRequest(int? TagID, string Tag, string? Colore, VisibilitaTag Visibilita);

/// <summary>Imposta l'elenco COMPLETO dei tag di un singolo movimento (sostituisce i tag visibili attuali).</summary>
public sealed record ImpostaTagMovimentoRequest(IReadOnlyList<int> TagIDs);

/// <summary>Aggiunge (o rimuove, se Rimuovi=true) uno o più tag a un gruppo di movimenti.</summary>
public sealed record AssociaTagMultiplaRequest(IReadOnlyList<int> TagIDs, IReadOnlyList<int> MovimentiIDs, bool Rimuovi = false);

/// <summary>
/// Selezione di movimenti per periodo (anche su più conti) da taggare in blocco.
/// Restituisce l'anteprima: l'utente deseleziona eventuali movimenti e poi conferma con AssociaTagMultipla.
/// </summary>
public sealed record MovimentiPeriodoRequest(
    DateTime DataDa,
    DateTime DataA,
    /// <summary>Conti da includere. Null/vuoto = tutti i conti visibili.</summary>
    IReadOnlyList<int>? ContiID = null,
    /// <summary>True = filtra sulla data contabile invece che sulla data movimento.</summary>
    bool UsaDataContabile = false,
    /// <summary>0 = entrate e uscite, 1 = solo entrate, 2 = solo uscite.</summary>
    byte Direzione = 0,
    /// <summary>True = esclude i giroconti fra conti propri.</summary>
    bool EscludiGiroconti = false);

/// <summary>Esito di un'operazione massiva sui tag.</summary>
public sealed record EsitoTagMultiploDto(int Aggiunti, int Rimossi);
