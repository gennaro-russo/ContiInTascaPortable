
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Common;

/// <summary>
/// Categorizzazione per parole chiave (CntCategorieAlias): l'alias va cercato come parola intera
/// DENTRO il testo del movimento. Usata dagli import (Excel e PSD2) per la categoria iniziale.
/// </summary>
public static class AliasCategorie
{
    /// <summary>Alias validi (almeno 2 caratteri), dal più lungo (più specifico) al più corto.</summary>
    public static async Task<IReadOnlyList<(string Chiave, int CategoriaID)>> CaricaAsync(
        ContiInTascaDbContext db, CancellationToken ct = default)
    {
        var alias = await db.CntCategorieAlias.AsNoTracking()
            .Select(a => new { a.Alias, a.CategoriaID })
            .ToListAsync(ct);
        return alias
            .Where(a => !string.IsNullOrWhiteSpace(a.Alias) && a.Alias.Trim().Length >= 2)
            .Select(a => (Chiave: a.Alias.Trim().ToUpperInvariant(), a.CategoriaID))
            .OrderByDescending(x => x.Chiave.Length)
            .ToList();
    }

    /// <summary>Categoria del primo alias trovato nel testo; null se nessuno corrisponde.</summary>
    public static int? Risolvi(string? testo, IReadOnlyList<(string Chiave, int CategoriaID)> alias)
    {
        if (string.IsNullOrWhiteSpace(testo) || alias.Count == 0) return null;
        foreach (var (chiave, categoriaId) in alias)
            if (TestoBancario.ContieneParolaIntera(testo, chiave))
                return categoriaId;
        return null;
    }
}
