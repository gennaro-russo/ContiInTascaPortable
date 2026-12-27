using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Common;

/// <summary>
/// Visibilità dei conti. Nell'app senza server l'archivio è uno solo ed è condiviso in famiglia:
/// chi lo apre vede tutti i conti. Il parametro resta per non cambiare i servizi.
/// </summary>
public static class ScopeQueries
{
    public static IEnumerable<int>? ContiVisibili(ContiInTascaDbContext db, int? scopeUtenteId) => null;
    public static Task<bool> ContoVisibileAsync(ContiInTascaDbContext db, int contoId, int? scopeUtenteId, CancellationToken ct) => Task.FromResult(true);
}
