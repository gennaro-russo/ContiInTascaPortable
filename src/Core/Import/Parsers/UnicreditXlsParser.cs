using System.Data;
using System.Text;
using ExcelDataReader;

namespace ContiInTasca.Service.ImportExcel.Parsers;

/// <summary>
/// Parser per l'export Excel UniCredit (.xls BIFF8 e .xlsx).
/// Formato atteso: foglio "ExportXLS", intestazioni in riga 5 (1-indexed):
///   col A = Data Registrazione, col B = Data valuta,
///   col C = Causale (codice numerico), col D = Descrizione, col E = Importo (EUR).
/// Le date sono serial OA float; l'importo può mancare (righe template vuote).
/// L'ultima riga è un footer "Dati aggiornati alle …" da ignorare.
/// </summary>
public sealed class UnicreditXlsParser : IExcelParser
{
    public Task<RisultatoParse> ParsaAsync(Stream file, CancellationToken ct = default)
    {
        // Richiesto da ExcelDataReader su Linux (Docker) per encoding CP-1252 usato da file .xls.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        using var reader = ExcelReaderFactory.CreateReader(file, new ExcelReaderConfiguration
        {
            FallbackEncoding = Encoding.GetEncoding(1252)
        });

        var ds = reader.AsDataSet(new ExcelDataSetConfiguration
        {
            ConfigureDataTable = _ => new ExcelDataTableConfiguration { UseHeaderRow = false }
        });

        // Cerca il foglio "ExportXLS"; se non trovato usa il primo disponibile.
        DataTable? sheet = ds.Tables.Contains("ExportXLS")
            ? ds.Tables["ExportXLS"]
            : ds.Tables.Count > 0 ? ds.Tables[0] : null;

        if (sheet is null)
            throw new InvalidOperationException("Il file UniCredit non contiene fogli leggibili.");

        var righe = new List<RigaImportRaw>();

        // Riga 0-4 = intestazioni/header (riga 5 in Excel 1-indexed); dati da riga 5 (0-indexed).
        const int dataStart = 5;

        for (int r = dataStart; r < sheet.Rows.Count; r++)
        {
            ct.ThrowIfCancellationRequested();
            var row = sheet.Rows[r];

            // Footer: prima cella inizia con "Dati aggiornati" → fine file.
            var primaCell = row[0]?.ToString()?.Trim() ?? "";
            if (primaCell.StartsWith("Dati aggiornati", StringComparison.OrdinalIgnoreCase))
                break;

            // Righe template/vuote: Importo assente o vuoto → skip.
            var importoRaw = row.ItemArray.Length > 4 ? row[4]?.ToString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(importoRaw))
                continue;

            // Colonna A: Data Registrazione.
            DateTime dataMovimento;
            try { dataMovimento = ParseData(row[0]); }
            catch { righe.Add(Errore(r, "Data Registrazione non valida")); continue; }

            // Colonna B: Data valuta.
            DateTime dataContabile;
            try { dataContabile = ParseData(row[1]); }
            catch { dataContabile = dataMovimento; }

            // Colonna C: Causale (codice numerico es. "208", "048").
            var causaleCode = row.ItemArray.Length > 2 ? row[2]?.ToString()?.Trim() ?? "" : "";

            // Colonna D: Descrizione (può contenere spazi di padding interni).
            var descrizione = row.ItemArray.Length > 3
                ? NormalizzaSpazi(row[3]?.ToString() ?? "")
                : "";

            // Colonna E: Importo.
            if (!decimal.TryParse(
                    importoRaw.Replace(",", "."),
                    System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var importo))
            {
                righe.Add(Errore(r, $"Importo non valido: '{importoRaw}'"));
                continue;
            }

            // Causale finale = codice + descrizione (troncato a 100 char).
            var causale = costruisciCausale(causaleCode, descrizione);

            righe.Add(new RigaImportRaw
            {
                RigaFile      = r + 1,
                DataMovimento = dataMovimento,
                DataContabile = dataContabile,
                Importo       = importo,
                Causale       = causale,
                Categoria     = null,
                Note          = string.IsNullOrEmpty(descrizione) ? null : descrizione,
                IbanFile      = null   // UniCredit XLS non espone l'IBAN nel file
            });
        }

        // Saldo finale (best-effort): cerca una cella che contiene "saldo" (+ eventualmente "final")
        // e ricava il primo numero dalla stessa riga. Da rifinire su un file UniCredit reale.
        decimal? saldoFinale = CercaSaldoFinale(sheet);

        return Task.FromResult(new RisultatoParse { Righe = righe, SaldoFinale = saldoFinale });
    }

    private static decimal? CercaSaldoFinale(DataTable sheet)
    {
        for (int r = 0; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            bool haSaldo = false;
            foreach (var cell in row.ItemArray)
            {
                var t = cell?.ToString() ?? "";
                // Richiede una label esplicita "saldo finale/contabile/disponibile" per evitare falsi positivi
                // su descrizioni di movimento che contengono la parola "saldo".
                if (t.IndexOf("saldo", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (t.IndexOf("final", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     t.IndexOf("contabil", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     t.IndexOf("disponibil", StringComparison.OrdinalIgnoreCase) >= 0))
                { haSaldo = true; break; }
            }
            if (!haSaldo) continue;

            // Preferisci righe che citano "finale"/"contabile"; comunque prova a estrarre un numero.
            foreach (var cell in row.ItemArray)
            {
                var t = cell?.ToString()?.Trim() ?? "";
                if (t.Length == 0) continue;
                if (t.IndexOf("saldo", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var v = ParseImportoIt(t);
                if (v is not null) return v;
            }
        }
        return null;
    }

    private static decimal? ParseImportoIt(string testo)
    {
        var m = System.Text.RegularExpressions.Regex.Match(testo, @"[-+]?\d[\d.]*,\d+|[-+]?\d+\.\d+|[-+]?\d+");
        if (!m.Success) return null;
        var s = m.Value;
        // Formato italiano (virgola decimale): rimuovi separatori migliaia '.', sostituisci ',' con '.'.
        if (s.Contains(',')) s = s.Replace(".", "").Replace(",", ".");
        return decimal.TryParse(s, System.Globalization.NumberStyles.Number | System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    // ── helpers ────────────────────────────────────────────────────────────────

    private static DateTime ParseData(object? val)
    {
        if (val is null) throw new FormatException("Cella vuota");
        if (val is DateTime dt) return dt.Date;
        if (val is double d)   return DateTime.FromOADate(d).Date;
        var s = val.ToString()?.Trim() ?? "";
        if (double.TryParse(s, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var oad))
            return DateTime.FromOADate(oad).Date;
        if (DateTime.TryParse(s, out var parsed)) return parsed.Date;
        throw new FormatException($"Data non riconoscibile: '{s}'");
    }

    private static string NormalizzaSpazi(string s)
    {
        s = s.Trim();
        while (s.Contains("  "))
            s = s.Replace("  ", " ");
        return s;
    }

    private static string costruisciCausale(string codice, string desc)
    {
        string raw = (string.IsNullOrEmpty(codice), string.IsNullOrEmpty(desc)) switch
        {
            (true,  true)  => "UniCredit",
            (true,  false) => desc,
            (false, true)  => codice,
            (false, false) => $"{codice} - {desc}"
        };
        return raw.Length > 100 ? raw[..100] : raw;
    }

    private static RigaImportRaw Errore(int rowIndex, string msg) => new()
    {
        RigaFile      = rowIndex + 1,
        DataMovimento = DateTime.MinValue,
        DataContabile = DateTime.MinValue,
        Importo       = 0,
        Causale       = "",
        Errore        = msg
    };
}
