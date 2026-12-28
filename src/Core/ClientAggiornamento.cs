using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContiInTasca.Aggiornamento;

public sealed record Manifesto(string Versione, int Build, string? Note, string Url, string Sha256, long Dimensione);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(Manifesto))]
internal sealed partial class ManifestoJson : JsonSerializerContext;

public sealed class AggiornamentoException(string m) : Exception(m);

/// <summary>Legge il manifest su GitHub e scarica l'APK (o lo zip per Windows) verificandone l'impronta. Non invia dati.</summary>
public sealed class ClientAggiornamento(HttpClient http, string indirizzo, string estensione = ".apk")
{
    public const long Massimo = 200L * 1024 * 1024;

    /// <summary>Il manifest se c'è una versione più nuova di quella installata, altrimenti null.</summary>
    public async Task<Manifesto?> CercaAsync(int buildInstallata, CancellationToken ct = default)
    {
        try
        {
            using var r = await http.GetAsync(indirizzo, ct);
            if (r.StatusCode == HttpStatusCode.NotFound) throw new AggiornamentoException("Nessun aggiornamento pubblicato.");
            if (!r.IsSuccessStatusCode) throw new AggiornamentoException($"GitHub ha risposto con un errore ({(int)r.StatusCode}). Riprova più tardi.");
            Manifesto? m;
            try { m = JsonSerializer.Deserialize(await r.Content.ReadAsStringAsync(ct), ManifestoJson.Default.Manifesto); }
            catch (JsonException) { throw new AggiornamentoException("Le informazioni sull'aggiornamento non sono leggibili."); }
            if (m is null || m.Url is null || m.Sha256 is not { Length: 64 }) throw new AggiornamentoException("Le informazioni sull'aggiornamento sono incomplete.");
            if (m.Build <= buildInstallata) return null;
            if (!Uri.TryCreate(m.Url, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != new Uri(indirizzo).Host)
                throw new AggiornamentoException("L'indirizzo dell'aggiornamento non è valido.");
            return m;
        }
        catch (HttpRequestException) { throw new AggiornamentoException("Non riesco a collegarmi. Controlla la connessione."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AggiornamentoException("Il collegamento è troppo lento. Riprova."); }
    }

    public async Task<string> ScaricaAsync(Manifesto m, string cartella, Action<double>? avanzamento = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(cartella);
        var file = Path.Combine(cartella, "aggiornamento" + estensione); var part = file + ".part";
        if (File.Exists(file) && await ImprontaAsync(file, ct) == m.Sha256.ToLowerInvariant()) return file;
        try
        {
            using var r = await http.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!r.IsSuccessStatusCode) throw new AggiornamentoException("Il file dell'aggiornamento non è disponibile.");
            await using (var s = await r.Content.ReadAsStreamAsync(ct))
            await using (var f = File.Create(part))
            {
                var buf = new byte[81920]; long tot = 0; int n;
                while ((n = await s.ReadAsync(buf, ct)) > 0)
                {
                    tot += n;
                    if (tot > Massimo) throw new AggiornamentoException("Il file dell'aggiornamento è troppo grande.");
                    await f.WriteAsync(buf.AsMemory(0, n), ct);
                    if (m.Dimensione > 0) avanzamento?.Invoke(Math.Min(100, tot * 100.0 / m.Dimensione));
                }
            }
            if (await ImprontaAsync(part, ct) != m.Sha256.ToLowerInvariant()) throw new AggiornamentoException("Il file scaricato è incompleto o alterato: non viene installato.");
            File.Move(part, file, true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or HttpIOException) { throw new AggiornamentoException("Scaricamento interrotto. Riprova."); }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    private static async Task<string> ImprontaAsync(string f, CancellationToken ct)
    {
        await using var s = File.OpenRead(f);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct));
    }
}
