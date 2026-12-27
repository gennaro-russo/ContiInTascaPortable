using System.Text;
using System.Text.RegularExpressions;

namespace ContiInTasca.Service.Common;

/// <summary>
/// Primitive comuni per analizzare i testi bancari (causale, note, descrizione):
/// parole "boilerplate" da ignorare, tokenizzazione, normalizzazione e confronto.
/// Usate da proposte di categoria, regole di categorizzazione e spese ricorrenti:
/// tenere qui l'unica copia, così una correzione vale ovunque.
/// </summary>
public static class TestoBancario
{
    /// <summary>Parole che non identificano il merchant/beneficiario (pagamenti, bonifici, mesi, forme societarie).</summary>
    public static readonly IReadOnlySet<string> Stopword = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "PAGAMENTO","POS","CARTA","GOOGLE","APPLE","SAMSUNG","PAY","MASTERCARD","MAESTRO","VISA","NFC","CONTACTLESS",
        "DEL","DI","DELLA","DELLO","EUR","EURO","OPERAZIONE","ADDEBITO","ACCREDITO","BONIFICO","SEPA","ORE",
        "PRESSO","ACQUISTO","PAGOBANCOMAT","BANCOMAT","PRELIEVO","PRELEVAMENTO","DISPOSIZIONE","DA","PER","CON","SU",
        "ADD","ACC","COMM","COMMISSIONE","COMMISSIONI","CANONE","IMPOSTA","BOLLO","RID","SDD","TRN","ID","REF",
        // Boilerplate bonifici/addebiti: "Bonifico in Uscita/Entrata" non descrive il merchant.
        "USCITA","ENTRATA","ISTANTANEO","ISTANTANEA","FAVORE","VOSTRO","VOSTRA","DISPOSTO","DISPOSTA",
        "ORDINE","ORDINANTE","BENEFICIARIO","BENEF","BEN","CREDITORE","MANDATO","ADDEBITI","DIRETTI","DIRETTO",
        "CRO","IBAN","BIC","SWIFT","CAUSALE","RIFERIMENTO","RIF","VALUTA","DATA","NOTE","ESTERO","INTERNET","ONLINE",
        // Boilerplate note POS ISP ("Operazione ... del ... alle ore ... Importo in divisa=...").
        "ALLE","IMPORTO","DIVISA","DIV",
        "THE","AND","SRL","SPA","SNC",
        "GEN","FEB","MAR","APR","MAG","GIU","LUG","AGO","SET","OTT","NOV","DIC"
    };

    private static readonly Regex _rxSep = new(@"[^A-Z0-9ÀÁÈÉÌÍÒÓÙÚ]+", RegexOptions.Compiled);
    // PAN mascherato ("XXXXXXXXXXXX5076"): non identifica il merchant.
    private static readonly Regex _rxPan = new(@"^X{3,}\d*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Token grezzi (maiuscolo, separati su tutto ciò che non è lettera/cifra), nell'ordine.</summary>
    public static string[] Tokenizza(string? s) =>
        string.IsNullOrWhiteSpace(s) ? Array.Empty<string>() : _rxSep.Split(s.ToUpperInvariant());

    /// <summary>
    /// True se il token identifica il merchant: almeno 3 caratteri, non boilerplate, non PAN mascherato.
    /// Con <paramref name="ammettiCifre"/> = false scarta anche i token che contengono cifre (date, codici
    /// che cambiano a ogni addebito: serve per riconoscere le occorrenze di una ricorrente); altrimenti
    /// scarta solo i token interamente numerici.
    /// </summary>
    public static bool Significativo(string t, bool ammettiCifre) =>
        t.Length >= 3 && !Stopword.Contains(t) && !_rxPan.IsMatch(t)
        && (ammettiCifre ? !t.All(char.IsDigit) : !t.Any(char.IsDigit));

    // Parole che compaiono in negozi diversi: come regola prenderebbero spese che non c'entrano.
    private static readonly HashSet<string> Generiche = new(StringComparer.OrdinalIgnoreCase)
        { "ROMA","MILANO","NAPOLI","TORINO","FIRENZE","BOLOGNA","ITALIA","ITA","VIA","VLE","VIALE","PIAZZA","TUTTI","TUTTO","DUE","TRE","WWW","COM","SRLS","SAS","NUM","TRANSAZIONE" };

    /// <summary>
    /// Parola chiave proposta per la regola di un negozio: la prima che lo identifica, mai la città.
    /// Se è corta (es. "BAR") si aggiunge la successiva; se non ce n'è nessuna, tutto il nome.
    /// </summary>
    public static string ParolaChiave(string merchant)
    {
        var nome = merchant.Trim().ToUpperInvariant();
        var t = Tokenizza(nome).Where(x => x.Length > 0).ToArray();
        for (int i = 0; i < t.Length; i++)
        {
            if (!Significativo(t[i], ammettiCifre: false) || Generiche.Contains(t[i])) continue;
            var due = i + 1 < t.Length ? $"{t[i]} {t[i + 1]}" : t[i];
            return t[i].Length <= 4 && nome.Contains(due) ? due : t[i];
        }
        return nome;
    }

    /// <summary>Solo lettere/cifre, in maiuscolo: "MC DONALD'S" → "MCDONALDS".</summary>
    public static string Squash(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToUpperInvariant(ch));
        return sb.ToString();
    }

    /// <summary>
    /// True se <paramref name="parola"/> compare in <paramref name="testo"/> come parola INTERA
    /// (non preceduta/seguita da lettere o cifre), senza distinzione maiuscole/minuscole.
    /// Evita i falsi positivi delle chiavi corte (es. "ENI" dentro "TELEFONIA").
    /// </summary>
    public static bool ContieneParolaIntera(string testo, string parola)
    {
        if (parola.Length == 0) return false;
        for (int i = testo.IndexOf(parola, StringComparison.OrdinalIgnoreCase); i >= 0;
             i = testo.IndexOf(parola, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            int fine = i + parola.Length;
            bool inizioOk = i == 0 || !char.IsLetterOrDigit(testo[i - 1]);
            bool fineOk = fine >= testo.Length || !char.IsLetterOrDigit(testo[fine]);
            if (inizioOk && fineOk) return true;
        }
        return false;
    }
}
