using ClosedXML.Excel;

namespace ContiInTasca.Service.ImportExcel.Parsers;

/// <summary>
/// Parser Intesa Sanpaolo (req. §5.2.1): intestazioni in riga 19 (A19..H19), valori dalla 20 in poi.
/// Colonne: Data | Operazione | Dettagli | Conto o carta | Contabilizzazione | Categoria | Valuta | Importo.
/// </summary>
public sealed class IntesaA19Parser : IExcelParser
{
    private const int RIGA_HEADER = 19;
    private const int COL_DATA          = 1;
    private const int COL_OPERAZIONE    = 2;
    private const int COL_DETTAGLI      = 3;
    private const int COL_CONTOCARTA    = 4;
    private const int COL_CATEGORIA     = 6;
    private const int COL_IMPORTO       = 8;

    public Task<RisultatoParse> ParsaAsync(Stream file, CancellationToken ct = default)
    {
        var risultato = new List<RigaImportRaw>();
        using var wb = new XLWorkbook(file);
        var ws = wb.Worksheet(1);

        var ultimaRiga = ws.LastRowUsed()?.RowNumber() ?? RIGA_HEADER;
        for (int r = RIGA_HEADER + 1; r <= ultimaRiga; r++)
        {
            ct.ThrowIfCancellationRequested();
            var cellaData = ws.Cell(r, COL_DATA);
            if (cellaData.IsEmpty()) continue;

            try
            {
                var data = LeggiData(cellaData);
                var operazione = ws.Cell(r, COL_OPERAZIONE).GetString().Trim();
                var dettagli   = ws.Cell(r, COL_DETTAGLI).GetString().Trim();
                var contoCarta = ws.Cell(r, COL_CONTOCARTA).GetString().Trim();
                var categoria  = ws.Cell(r, COL_CATEGORIA).GetString().Trim();
                var importo    = ws.Cell(r, COL_IMPORTO).GetDouble();

                risultato.Add(new RigaImportRaw
                {
                    RigaFile = r,
                    DataMovimento = data,
                    DataContabile = data, // §5.2.1.1: stesso valore
                    Importo = (decimal)importo,
                    Causale = operazione,
                    Categoria = string.IsNullOrWhiteSpace(categoria) ? operazione : categoria,
                    Note = string.IsNullOrWhiteSpace(dettagli) ? null : dettagli,
                    IbanFile = EstraiIbanDaContoCarta(contoCarta)
                });
            }
            catch (Exception ex)
            {
                risultato.Add(new RigaImportRaw { RigaFile = r, Errore = $"Errore parsing: {ex.Message}" });
            }
        }
        return Task.FromResult(RisultatoParse.Solo(risultato));
    }

    private static DateTime LeggiData(IXLCell c)
    {
        if (c.DataType == XLDataType.DateTime) return c.GetDateTime();
        var s = c.GetString().Trim();
        if (DateTime.TryParse(s, System.Globalization.CultureInfo.GetCultureInfo("it-IT"), out var d)) return d;
        return DateTime.Parse(s);
    }

    /// <summary>Es. "Conto 1000/00013334" → "00013334" (ultime 12 cifre dell'IBAN, §5.2.1.4).</summary>
    private static string? EstraiIbanDaContoCarta(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var idx = s.LastIndexOf('/');
        var coda = (idx >= 0 ? s[(idx + 1)..] : s).Trim();
        // mantieni solo cifre/lettere
        var pulito = new string(coda.Where(char.IsLetterOrDigit).ToArray());
        return pulito.Length >= 8 ? pulito : null;
    }
}
