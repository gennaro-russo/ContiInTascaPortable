using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace ContiInTasca.Service.ImportExcel.Parsers;

/// <summary>
/// Parser ING ("Conto Corrente Arancio") — nuovo template 2026.
/// Struttura: blocco metadati in alto (Intestazione, N. conto, IBAN, Saldo iniziale, Saldo finale,
/// "LISTA MOVIMENTI dal .. al .."), intestazioni colonne su una riga dedicata
/// (DATA CONTABILE | DATA VALUTA | CAUSALE | DESCRIZIONE OPERAZIONE | IMPORTO IN EURO) e movimenti a seguire.
/// Il parser individua dinamicamente la riga di header e le colonne per nome, così da tollerare
/// piccoli spostamenti di righe/colonne nel template. Estrae anche Saldo iniziale e finale.
/// Legge anche l'export «movements_AAAAMMGG.xlsx» del sito ING: Data_Operazione (= data contabile) |
/// Data_Valuta (= giorno del pagamento) | Entrate | Uscite | Descrizione | Descrizione_Completa | Stato.
/// </summary>
public sealed class IngA1Parser : IExcelParser
{
    private static readonly Regex Presso = new(@"presso\s+(?<v>.+?)(\s+Transazione|$)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    // Export con Entrate/Uscite: negozio prima di «Carta N.», creditore prima di «Addebito SDD», controparte dei bonifici.
    private static readonly Regex[] Controparti =
    [
        new(@"presso:?\s+(?<v>.+?)\s+Carta\s+N", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline),
        new(@"^(?<v>(?!Prelev).+?)(\s+[A-Z]{2})?\s+Carta\s+N", RegexOptions.Compiled | RegexOptions.Singleline),
        new(@"^(?<v>.+?)\s+Addebito\s+SDD", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline),
    ];
    private static readonly Regex Ordinante = new(@"Ordinante:\s*(?<v>.+?)\s+Beneficiario:", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Beneficiario = new(@"Beneficiario:\s*(?<v>.+?)\s+(IBAN|Banca|Data)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    // Numero italiano con eventuale segno e suffisso valuta: "+220,52 EUR", "-1.234,56".
    private static readonly Regex NumeroIt = new(@"[-+]?\d[\d.]*,\d+",
        RegexOptions.Compiled);

    public Task<RisultatoParse> ParsaAsync(Stream file, CancellationToken ct = default)
    {
        var righe = new List<RigaImportRaw>();
        using var wb = new XLWorkbook(file);
        var ws = wb.Worksheet(1);

        var ultima = ws.LastRowUsed()?.RowNumber() ?? 0;

        // 1) Individua la riga di header (quella che contiene "DATA CONTABILE") e mappa le colonne per nome.
        int rigaHeader = 0;
        var col = new Dictionary<string, int>();
        for (int r = 1; r <= Math.Min(ultima, 40); r++)
        {
            var rowMap = MappaIntestazioni(ws, r);
            // Le note in alto parlano di «data valuta» e «registrazione contabile»: una vera intestazione ha più colonne.
            if (rowMap.ContainsKey("DATACONT") && rowMap.Count >= 3)
            {
                rigaHeader = r;
                col = rowMap;
                break;
            }
        }
        if (rigaHeader == 0)
            throw new InvalidOperationException(
                "Formato ING non riconosciuto: non trovo la riga con le intestazioni «DATA CONTABILE» oppure «Data_Operazione».");

        int colDataCont = col.GetValueOrDefault("DATACONT");
        int colDataVal  = col.GetValueOrDefault("DATAVAL", colDataCont);
        int colCausale  = col.GetValueOrDefault("CAUSALE");
        int colDescr    = col.GetValueOrDefault("DESCR");
        int colImporto  = col.GetValueOrDefault("IMPORTO");
        int colEntrate  = col.GetValueOrDefault("ENTRATE");
        int colUscite   = col.GetValueOrDefault("USCITE");
        int colCompleta = col.GetValueOrDefault("COMPLETA");
        int colStato    = col.GetValueOrDefault("STATO");
        bool dueColonne = colImporto == 0 && colEntrate > 0 && colUscite > 0;
        int inAttesa = 0;
        if ((colImporto == 0 && !dueColonne) || colDataCont == 0)
            throw new InvalidOperationException("Formato ING non riconosciuto: colonne Data/Importo mancanti.");

        // 2) Saldo iniziale / finale dal blocco metadati (righe sopra l'header).
        decimal? saldoIniziale = null, saldoFinale = null;
        for (int r = 1; r < rigaHeader; r++)
        {
            foreach (var c in ws.Row(r).CellsUsed())
            {
                var t = c.GetString();
                if (t.IndexOf("saldo iniziale", StringComparison.OrdinalIgnoreCase) >= 0)
                    saldoIniziale ??= ParseImporto(t);
                else if (t.IndexOf("saldo finale", StringComparison.OrdinalIgnoreCase) >= 0)
                    saldoFinale ??= ParseImporto(t);
            }
        }

        // 3) Movimenti.
        // Difesa contro "used range" gonfiato (tipico degli export bancari: formattazioni su righe
        // vuote fino a ~1.048.576). Senza un limite, il ciclo farebbe centinaia di migliaia di
        // iterazioni con accesso cella ClosedXML → tempi enormi e crash per esaurimento memoria.
        // I movimenti sono contigui: dopo un blocco di righe vuote i dati sono finiti.
        const int MaxVuoteConsecutive = 50;
        int vuoteConsecutive = 0;
        for (int r = rigaHeader + 1; r <= ultima; r++)
        {
            ct.ThrowIfCancellationRequested();
            var cDataCont = ws.Cell(r, colDataCont);
            if (cDataCont.IsEmpty())
            {
                if (++vuoteConsecutive >= MaxVuoteConsecutive) break;
                continue;
            }
            vuoteConsecutive = 0;

            // «Autorizzato» con data «-»: quando sarà contabilizzato avrà un altro testo, importarlo ora creerebbe un doppione.
            if (cDataCont.GetString().Trim() is "-" or "–"
                || (colStato > 0 && ws.Cell(r, colStato).GetString().Trim() is { Length: > 0 } stato
                    && !stato.StartsWith("contabilizzat", StringComparison.OrdinalIgnoreCase)))
            {
                inAttesa++;
                continue;
            }

            try
            {
                if (dueColonne)
                {
                    righe.Add(LeggiRigaDueColonne(ws, r, cDataCont, colDataVal, colEntrate, colUscite, colDescr, colCompleta));
                    continue;
                }

                var dataContabile = LeggiData(cDataCont);
                var dataMovimento = colDataVal > 0 ? LeggiData(ws.Cell(r, colDataVal)) : dataContabile;
                var causale       = colCausale > 0 ? ws.Cell(r, colCausale).GetString().Trim() : "";
                var descrizione   = colDescr   > 0 ? ws.Cell(r, colDescr).GetString().Trim()   : "";
                var importo       = LeggiImporto(ws.Cell(r, colImporto));

                // Hint categoria: "presso X (Transazione)?" dalla descrizione.
                string? categoria = null;
                var m = Presso.Match(descrizione);
                if (m.Success) categoria = m.Groups["v"].Value.Trim();

                var causaleFinale = !string.IsNullOrWhiteSpace(causale)
                    ? causale
                    : (string.IsNullOrWhiteSpace(categoria) ? descrizione : categoria!);

                righe.Add(new RigaImportRaw
                {
                    RigaFile      = r,
                    DataMovimento = dataMovimento,
                    DataContabile = dataContabile,
                    Importo       = importo,
                    Causale       = causaleFinale,
                    Categoria     = categoria,
                    Note          = string.IsNullOrWhiteSpace(descrizione) ? null : descrizione,
                    TestoVariabile = true
                });
            }
            catch (Exception ex)
            {
                righe.Add(new RigaImportRaw { RigaFile = r, Errore = $"Errore parsing: {ex.Message}" });
            }
        }

        return Task.FromResult(new RisultatoParse
        {
            Righe = righe,
            SaldoIniziale = saldoIniziale,
            SaldoFinale = saldoFinale,
            RigheInAttesa = inAttesa
        });
    }

    private static RigaImportRaw LeggiRigaDueColonne(IXLWorksheet ws, int r, IXLCell cDataCont,
        int colDataVal, int colEntrate, int colUscite, int colDescr, int colCompleta)
    {
        var dataContabile = LeggiData(cDataCont);
        var cEntrata = ws.Cell(r, colEntrate);
        var cUscita = ws.Cell(r, colUscite);
        if (cEntrata.IsEmpty() && cUscita.IsEmpty()) throw new FormatException("importo mancante.");
        var importo = (cEntrata.IsEmpty() ? 0 : Math.Abs(LeggiImporto(cEntrata))) - (cUscita.IsEmpty() ? 0 : Math.Abs(LeggiImporto(cUscita)));

        var descrizione = colDescr > 0 ? ws.Cell(r, colDescr).GetString().Trim() : "";
        var completa = colCompleta > 0 ? ws.Cell(r, colCompleta).GetString().Trim() : "";
        var controparte = TrovaControparte(completa, importo);
        return new RigaImportRaw
        {
            RigaFile = r,
            DataContabile = dataContabile,
            DataMovimento = ws.Cell(r, colDataVal) is { } v && !v.IsEmpty() ? LeggiData(v) : dataContabile,
            Importo = importo,
            Causale = descrizione.Length > 0 ? descrizione : completa,
            Categoria = controparte,
            Note = completa.Length > 0 ? completa : null,
            TestoVariabile = true
        };
    }

    private static string? TrovaControparte(string testo, decimal importo)
    {
        var bonifico = (importo > 0 ? Ordinante : Beneficiario).Match(testo);
        if (bonifico.Success) return bonifico.Groups["v"].Value.Trim();
        foreach (var rx in Controparti)
            if (rx.Match(testo) is { Success: true } m) return m.Groups["v"].Value.Trim();
        return null;
    }

    /// <summary>Mappa, per la riga data, header→colonna usando chiavi normalizzate.</summary>
    private static Dictionary<string, int> MappaIntestazioni(IXLWorksheet ws, int riga)
    {
        var map = new Dictionary<string, int>();
        foreach (var c in ws.Row(riga).CellsUsed())
        {
            var t = c.GetString().Trim().ToUpperInvariant();
            if (t.Length == 0) continue;
            int n = c.Address.ColumnNumber;
            if (t.Contains("DATA") && t.Contains("CONTABIL")) map["DATACONT"] = n;
            else if (t.Contains("DATA") && t.Contains("VALUTA")) map["DATAVAL"] = n;
            else if (t.Contains("DATA") && t.Contains("OPERAZIONE")) map.TryAdd("DATACONT", n);
            else if (t is "ENTRATE") map["ENTRATE"] = n;
            else if (t is "USCITE") map["USCITE"] = n;
            else if (t is "STATO") map["STATO"] = n;
            else if (t.Contains("DESCRIZIONE") && t.Contains("COMPLETA")) map["COMPLETA"] = n;
            else if (t.Contains("CAUSALE")) map["CAUSALE"] = n;
            else if (t.Contains("DESCRIZIONE")) map["DESCR"] = n;
            else if (t.Contains("IMPORTO")) map["IMPORTO"] = n;
        }
        return map;
    }

    private static DateTime LeggiData(IXLCell c)
    {
        if (c.DataType == XLDataType.DateTime) return c.GetDateTime();
        var s = c.GetString().Trim();
        return DateTime.Parse(s, CultureInfo.GetCultureInfo("it-IT"));
    }

    private static decimal LeggiImporto(IXLCell c)
    {
        if (c.DataType == XLDataType.Number) return (decimal)c.GetDouble();
        var parsed = ParseImporto(c.GetString());
        if (parsed is null) throw new FormatException($"Importo non valido: '{c.GetString()}'");
        return parsed.Value;
    }

    /// <summary>Estrae un importo da testo italiano: "+220,52 EUR", "-1.234,56" → decimal. Null se assente.</summary>
    private static decimal? ParseImporto(string testo)
    {
        if (string.IsNullOrWhiteSpace(testo)) return null;
        var m = NumeroIt.Match(testo);
        if (!m.Success) return null;
        var t = m.Value.Replace(".", "").Replace(",", ".");
        return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
