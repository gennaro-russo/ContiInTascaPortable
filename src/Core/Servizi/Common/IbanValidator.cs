using System.Text.RegularExpressions;

namespace ContiInTasca.Service.Common;

/// <summary>Validatore IBAN: formato + checksum mod-97 (ISO 13616).</summary>
public static class IbanValidator
{
    private static readonly Regex Formato = new("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$", RegexOptions.Compiled);

    public static bool IsValido(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban)) return false;
        var s = iban.Replace(" ", "").ToUpperInvariant();
        if (s.Length < 15 || s.Length > 34) return false;
        if (!Formato.IsMatch(s)) return false;
        // Sposta i primi 4 caratteri in fondo, converti lettere in 10..35, mod 97 = 1.
        var riarrangiato = s[4..] + s[..4];
        var numerico = new System.Text.StringBuilder(riarrangiato.Length * 2);
        foreach (var c in riarrangiato)
            numerico.Append(char.IsLetter(c) ? (c - 'A' + 10).ToString() : c.ToString());
        // Calcolo mod 97 a blocchi (evita BigInteger).
        int resto = 0;
        foreach (var ch in numerico.ToString())
            resto = (resto * 10 + (ch - '0')) % 97;
        return resto == 1;
    }

    /// <summary>Italia (IT): IT + 2 cifre check + 1 CIN + 5 ABI + 5 CAB + 12 c/c = 27 caratteri.</summary>
    public static bool IsItaliano(string? iban) =>
        IsValido(iban) && iban!.Replace(" ", "").ToUpperInvariant().StartsWith("IT") &&
        iban.Replace(" ", "").Length == 27;
}
