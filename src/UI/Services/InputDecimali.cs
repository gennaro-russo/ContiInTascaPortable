using System.Globalization;

namespace ContiInTasca.App.Services;

/// <summary>
/// Utility per l'inserimento di importi: gestisce la sostituzione automatica del punto "."
/// con la virgola "," come separatore dei decimali (richiesta caricamento Saldi) e un parsing
/// tollerante che accetta sia "1234.56" sia "1234,56" sia "1.234,56".
/// </summary>
public static class InputDecimali
{
    /// <summary>
    /// Sostituzione "visuale" per l'input live: ogni "." digitato diventa ",".
    /// Usata nel TextChanged dei campi importo per mostrare subito la virgola.
    /// </summary>
    public static string SostituisciPuntoConVirgola(string? testo)
        => string.IsNullOrEmpty(testo) ? string.Empty : testo.Replace('.', ',');

    /// <summary>
    /// Converte un importo digitato in decimal in modo robusto.
    /// Regole: rimuove simbolo €/spazi, sostituisce "." con "," (separatore decimale italiano),
    /// interpreta l'ultima "," come separatore decimale e le eventuali altre come migliaia.
    /// Ritorna null se la stringa non è un numero valido.
    /// </summary>
    public static decimal? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var t = raw.Trim()
            .Replace("€", "")
            .Replace(" ", "")
            .Replace(" ", "")  // spazio non separabile
            .Replace("+", "");

        // Sostituzione richiesta: "." -> "," (così "1234.56" diventa "1234,56").
        t = t.Replace('.', ',');

        // L'ultima "," è il separatore decimale; le altre (migliaia) si rimuovono.
        int ultima = t.LastIndexOf(',');
        if (ultima >= 0)
        {
            var parteIntera = t[..ultima].Replace(",", "");
            var parteDec = t[(ultima + 1)..];
            t = parteIntera + "." + parteDec;
        }

        return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
    }
}
