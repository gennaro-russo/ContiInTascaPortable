using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ContiInTasca.Archivio;

public sealed class PasswordErrataException() : InvalidOperationException("Password errata oppure file danneggiato.");

/// <summary>
/// AES-256-GCM: cifra e insieme garantisce che il file non sia stato alterato.
/// Due formati: archivio locale (chiave casuale custodita dal telefono) e file da portare fuori (chiave da password).
/// </summary>
public static class Cifratura
{
    public const int LunghezzaMinimaPassword = 12;
    private const int Nonce = 12, Tag = 16, Sale = 16;
    public const int Iterazioni = 600_000;
    private static readonly byte[] MagicoLocale = Encoding.ASCII.GetBytes("CITLOC01");
    private static readonly byte[] MagicoFile = Encoding.ASCII.GetBytes("CITFIL01");

    private static byte[] Comprimi(FotoArchivio f)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest)) JsonSerializer.Serialize(gz, f, ArchivioJson.Default.FotoArchivio);
        return ms.ToArray();
    }

    private static FotoArchivio Espandi(byte[] dati)
    {
        using var gz = new GZipStream(new MemoryStream(dati), CompressionMode.Decompress);
        return JsonSerializer.Deserialize(gz, ArchivioJson.Default.FotoArchivio)
               ?? throw new InvalidOperationException("Archivio vuoto.");
    }

    private static byte[] Sigilla(byte[] intestazione, byte[] chiave, byte[] chiaro)
    {
        var res = new byte[intestazione.Length + Nonce + Tag + chiaro.Length];
        intestazione.CopyTo(res, 0);
        var nonce = res.AsSpan(intestazione.Length, Nonce);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(chiave, Tag);
        aes.Encrypt(nonce, chiaro, res.AsSpan(intestazione.Length + Nonce + Tag), res.AsSpan(intestazione.Length + Nonce, Tag), intestazione);
        return res;
    }

    private static byte[] Dissigilla(byte[] file, int intestazione, byte[] chiave)
    {
        var chiaro = new byte[file.Length - intestazione - Nonce - Tag];
        using var aes = new AesGcm(chiave, Tag);
        aes.Decrypt(file.AsSpan(intestazione, Nonce), file.AsSpan(intestazione + Nonce + Tag), file.AsSpan(intestazione + Nonce, Tag),
                    chiaro, file.AsSpan(0, intestazione));
        return chiaro;
    }

    // ── Archivio locale ──
    public static byte[] CifraLocale(FotoArchivio f, byte[] chiave) => Sigilla(MagicoLocale, chiave, Comprimi(f));

    public static FotoArchivio ApriLocale(byte[] file, byte[] chiave)
    {
        if (file.Length < MagicoLocale.Length + Nonce + Tag || !file.AsSpan(0, MagicoLocale.Length).SequenceEqual(MagicoLocale))
            throw new CryptographicException("Formato dell'archivio non riconosciuto.");
        return Espandi(Dissigilla(file, MagicoLocale.Length, chiave));
    }

    // ── File protetto da password (backup e scambio) ──
    public static string? ControllaPassword(string? p)
    {
        if (string.IsNullOrWhiteSpace(p) || p.Length < LunghezzaMinimaPassword)
            return $"Usa almeno {LunghezzaMinimaPassword} caratteri: ad esempio quattro parole a caso.";
        if (p.Distinct().Count() < 6) return "Password troppo semplice.";
        return null;
    }

    private static byte[] Deriva(string password, ReadOnlySpan<byte> sale, int iter)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)), sale, iter, HashAlgorithmName.SHA256, 32);

    public static byte[] CifraFile(FotoArchivio f, string password)
    {
        if (ControllaPassword(password) is { } err) throw new InvalidOperationException(err);
        var testa = new byte[MagicoFile.Length + 4 + Sale];
        MagicoFile.CopyTo(testa, 0);
        BinaryPrimitives.WriteInt32LittleEndian(testa.AsSpan(MagicoFile.Length), Iterazioni);
        RandomNumberGenerator.Fill(testa.AsSpan(MagicoFile.Length + 4));
        var k = Deriva(password, testa.AsSpan(MagicoFile.Length + 4), Iterazioni);
        try { return Sigilla(testa, k, Comprimi(f)); }
        finally { CryptographicOperations.ZeroMemory(k); }
    }

    public static bool IsFileProtetto(byte[] file) => file.Length > MagicoFile.Length && file.AsSpan(0, MagicoFile.Length).SequenceEqual(MagicoFile);

    public static FotoArchivio ApriFile(byte[] file, string password)
    {
        int testa = MagicoFile.Length + 4 + Sale;
        if (file.Length < testa + Nonce + Tag || !IsFileProtetto(file))
            throw new InvalidOperationException("Questo non è un file di ContiInTasca (.cit).");
        int iter = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(MagicoFile.Length));
        // Limiti: un file alterato non deve né abbassare la protezione né bloccare il telefono.
        if (iter < Iterazioni || iter > 5_000_000) throw new InvalidOperationException("Parametri del file non validi.");
        var k = Deriva(password, file.AsSpan(MagicoFile.Length + 4, Sale), iter);
        byte[] chiaro;
        try { chiaro = Dissigilla(file, testa, k); }
        catch (CryptographicException) { throw new PasswordErrataException(); }
        finally { CryptographicOperations.ZeroMemory(k); }
        return Espandi(chiaro);
    }
}
