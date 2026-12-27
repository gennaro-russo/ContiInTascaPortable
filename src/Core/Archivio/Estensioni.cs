namespace ContiInTasca.Archivio;

/// <summary>
/// Metodi con gli stessi nomi usati dai servizi di ContiInTasca, qui su dati in memoria:
/// così la logica portata dall'app con server resta quella originale.
/// </summary>
public static class Estensioni
{
    public static Task<List<T>> ToListAsync<T>(this IEnumerable<T> q, CancellationToken ct = default) => Task.FromResult(q.ToList());
    public static Task<T?> FirstOrDefaultAsync<T>(this IEnumerable<T> q, CancellationToken ct = default) => Task.FromResult(q.FirstOrDefault());
    public static Task<T?> FirstOrDefaultAsync<T>(this IEnumerable<T> q, Func<T, bool> f, CancellationToken ct = default) => Task.FromResult(q.FirstOrDefault(f));
    public static Task<bool> AnyAsync<T>(this IEnumerable<T> q, Func<T, bool> f, CancellationToken ct = default) => Task.FromResult(q.Any(f));
    public static Task<int> CountAsync<T>(this IEnumerable<T> q, Func<T, bool> f, CancellationToken ct = default) => Task.FromResult(q.Count(f));
    public static Task<decimal?> SumAsync<T>(this IEnumerable<T> q, Func<T, decimal?> f, CancellationToken ct = default) => Task.FromResult(q.Sum(f));
    public static Task<R?> MinAsync<T, R>(this IEnumerable<T> q, Func<T, R> f, CancellationToken ct = default) => Task.FromResult(q.Min(f));
    public static Task<R?> MaxAsync<T, R>(this IEnumerable<T> q, Func<T, R> f, CancellationToken ct = default) => Task.FromResult(q.Max(f));
    public static Task<Dictionary<K, T>> ToDictionaryAsync<T, K>(this IEnumerable<T> q, Func<T, K> k, CancellationToken ct = default) where K : notnull
        => Task.FromResult(q.ToDictionary(k));
    public static Task<Dictionary<K, V>> ToDictionaryAsync<T, K, V>(this IEnumerable<T> q, Func<T, K> k, Func<T, V> v, CancellationToken ct = default) where K : notnull
        => Task.FromResult(q.ToDictionary(k, v));
}

/// <summary>Confronti di testo come in SQL Server (senza distinzione fra maiuscole e minuscole).</summary>
public static class EF
{
    public static class Functions
    {
        /// <summary>Solo il caso "%testo%" (contiene), l'unico usato dai servizi.</summary>
        public static bool Like(string? valore, string modello)
            => valore is not null && valore.Contains(modello[1..^1], StringComparison.OrdinalIgnoreCase);
    }

    public static bool Uguali(string? a, string? b) => string.Equals(a?.TrimEnd(), b?.TrimEnd(), StringComparison.OrdinalIgnoreCase);
}
