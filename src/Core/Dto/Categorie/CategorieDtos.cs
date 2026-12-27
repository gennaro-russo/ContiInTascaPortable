namespace ContiInTasca.Shared.Categorie;

public sealed record CategoriaDto(
    int CategoriaID,
    string Categoria,
    int? CategoriaPadreID,
    string? CategoriaPadre,
    string PercorsoGerarchico,    // es. "Spese > Casa > Utenze"
    DateTime DataInizio,
    DateTime? DataFine);

public sealed record CreaCategoriaRequest(string Categoria, int? CategoriaPadreID, DateTime DataInizio);

/// <summary>
/// Modifica parziale: <paramref name="Categoria"/> null/vuota = descrizione INVARIATA;
/// <paramref name="CambiaPadre"/> false = padre INVARIATO (così lo spostamento non può
/// mai sovrascrivere la descrizione e viceversa).
/// </summary>
public sealed record ModificaCategoriaRequest(int CategoriaID, string? Categoria, int? CategoriaPadreID, bool CambiaPadre);

public sealed record RicercaCategorieRequest
{
    public string? Ricerca { get; set; }    // su Categoria (req. §4) — mutabile per binding
    public bool IncludiDisattivate { get; set; }
}

public sealed record CategoriaAliasDto(int CategoriaAliasID, int CategoriaID, string Categoria, string Alias);

public sealed record AssociaAliasRequest(int CategoriaID, string Alias);
