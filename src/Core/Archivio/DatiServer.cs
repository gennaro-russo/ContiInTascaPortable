using ContiInTasca.Model.Entities;

namespace ContiInTasca.Archivio;

/// <summary>File prodotto da scripts/Esporta-DatiServer.ps1 a partire dal database SQL Server.</summary>
public sealed class DatiServer
{
    public string? Formato { get; set; }
    public List<CntMovimenti>? Movimenti { get; set; }
    public List<CntConti>? Conti { get; set; }
    public List<CntCategorie>? Categorie { get; set; }
    public List<CntCategorieAlias>? Alias { get; set; }
    public List<CntTag>? Tag { get; set; }
    public List<CntMovimentiTag>? MovimentiTag { get; set; }
    public List<CntRegoleCategorizzazione>? Regole { get; set; }
    public List<CntRegoleCategorizzazioneTag>? RegoleTag { get; set; }
    public List<CntSpeseRicorrenti>? Ricorrenti { get; set; }
    public List<CntContiSaldiStorico>? Saldi { get; set; }
    public List<CntContiTipologie>? TipologieConti { get; set; }
    public List<CntBanche>? Banche { get; set; }
    public List<AnaPersone>? Persone { get; set; }

    public const string FormatoAtteso = "ContiInTasca-Server-1";

    public static DatiServer Leggi(byte[] json)
    {
        DatiServer? d;
        try
        {
            ReadOnlySpan<byte> s = json;
            if (s.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) s = s[3..];
            d = System.Text.Json.JsonSerializer.Deserialize(s, ArchivioJson.Default.DatiServer);
        }
        catch (System.Text.Json.JsonException ex) { throw new InvalidOperationException($"Il file non è leggibile: {ex.Message}"); }
        if (d?.Formato != FormatoAtteso) throw new InvalidOperationException("Il file non è un'esportazione dei dati di ContiInTasca.");
        if (d.Conti is null || d.Movimenti is null || d.Categorie is null || d.TipologieConti is null) throw new InvalidOperationException("L'esportazione è incompleta: mancano conti, movimenti, categorie o tipologie.");
        return d;
    }

    /// <summary>Crea un archivio con i dati del server, mantenendo gli ID positivi e rinumerando gli altri.</summary>
    public ArchivioDati Converti()
    {
        Rinumera();
        var doppie = ArchivioDati.RicorrentiDoppie(Ricorrenti ?? [], r => r.UtenteID).ToHashSet();
        Ricorrenti?.RemoveAll(r => doppie.Contains(r.SpesaRicorrenteID));

        var a = new ArchivioDati();
        a.Partecipa();
        Metti(a, a.TipologieConti, TipologieConti);
        Metti(a, a.Banche, Banche, b => b.IndirizzoID = null);
        // Consensi e saldi PSD2 non servono senza server.
        Metti(a, a.Conti, Conti, c => { c.ConsensoID = null; c.AccountPSD2ID = null; });
        Metti(a, a.Categorie, Categorie);
        Metti(a, a.Alias, Alias);
        // Un solo archivio di famiglia: i tag personali diventano di tutti.
        Metti(a, a.Tag, Tag, t => { t.UtenteID = ArchivioDati.Utente; t.Visibilita = 2; });
        Metti(a, a.Movimenti, Movimenti, m => { m.MovimentoBancarioID = null; m.Origine = 0; });
        Metti(a, a.MovimentiTag, MovimentiTag);
        Metti(a, a.Regole, Regole);
        Metti(a, a.RegoleTag, RegoleTag);
        Metti(a, a.Ricorrenti, Ricorrenti, r => r.UtenteID = ArchivioDati.Utente);
        Metti(a, a.Saldi, Saldi);
        Metti(a, a.Persone, Persone);
        if (a.TipologieConti.Righe.Count == 0) DatiIniziali.SeminaTipologie(a);
        a.RiordinaDopoImport();
        a.DaSalvare = true;
        return a;
    }

    /// <summary>
    /// Molte tabelle del server numerano da -2147483648: qui servono ID positivi, nell'intervallo 1…9.999.999
    /// riservato ai dati di partenza. I riferimenti si aggiornano di conseguenza.
    /// </summary>
    private void Rinumera()
    {
        static Dictionary<int, int> Mappa<T>(List<T>? l, Func<T, int> id, Action<T, int> metti)
        {
            var m = new Dictionary<int, int>();
            var usati = (l ?? []).Select(id).Where(Valido).ToHashSet();
            int prossimo = 1;
            foreach (var x in (l ?? []).OrderBy(id).ToList())
            {
                int v = id(x), n = v;
                if (!Valido(v))
                {
                    while (!usati.Add(prossimo)) prossimo++;
                    n = prossimo;
                    if (!Valido(n)) throw new InvalidOperationException("Troppi dati da importare.");
                }
                if (!m.TryAdd(v, n)) throw new InvalidOperationException("Esportazione non valida: identificativi ripetuti.");
                metti(x, n);
            }
            return m;
        }
        static bool Valido(int v) => v > 0 && v < ArchivioDati.IdPerDispositivo;
        static int Rif(Dictionary<int, int> m, int v, string cosa) => m.TryGetValue(v, out var n) ? n : throw new InvalidOperationException($"Esportazione incompleta: manca {cosa}.");
        static int? RifN(Dictionary<int, int> m, int? v, string cosa) => v is { } x ? Rif(m, x, cosa) : null;

        var tip = Mappa(TipologieConti, x => x.ContoTipologiaID, (x, n) => x.ContoTipologiaID = n);
        var ban = Mappa(Banche, x => x.BancaID, (x, n) => x.BancaID = n);
        var con = Mappa(Conti, x => x.ContoID, (x, n) => x.ContoID = n);
        var cat = Mappa(Categorie, x => x.CategoriaID, (x, n) => x.CategoriaID = n);
        var tag = Mappa(Tag, x => x.TagID, (x, n) => x.TagID = n);
        var mov = Mappa(Movimenti, x => x.MovimentoID, (x, n) => x.MovimentoID = n);
        var reg = Mappa(Regole, x => x.RegolaID, (x, n) => x.RegolaID = n);
        Mappa(Alias, x => x.CategoriaAliasID, (x, n) => x.CategoriaAliasID = n);
        Mappa(Ricorrenti, x => x.SpesaRicorrenteID, (x, n) => x.SpesaRicorrenteID = n);
        Mappa(Saldi, x => x.ContoSaldoStoricoID, (x, n) => x.ContoSaldoStoricoID = n);
        Mappa(Persone, x => x.PersonaID, (x, n) => x.PersonaID = n);

        const string C = "un conto", K = "una categoria", T = "un tag", M = "un movimento", R = "una regola";
        foreach (var x in Conti ?? []) { x.ContoTipologiaID = Rif(tip, x.ContoTipologiaID, "una tipologia di conto"); x.BancaID = RifN(ban, x.BancaID, "una banca"); }
        foreach (var x in Categorie ?? []) x.CategoriaPadreID = RifN(cat, x.CategoriaPadreID, K);
        foreach (var x in Alias ?? []) x.CategoriaID = Rif(cat, x.CategoriaID, K);
        foreach (var x in Movimenti ?? []) { x.ContoID = Rif(con, x.ContoID, C); x.CategoriaID = RifN(cat, x.CategoriaID, K); }
        foreach (var x in MovimentiTag ?? []) { x.MovimentoID = Rif(mov, x.MovimentoID, M); x.TagID = Rif(tag, x.TagID, T); }
        foreach (var x in Regole ?? []) { x.ContoPartenzaID = RifN(con, x.ContoPartenzaID, C); x.ContoArrivoID = RifN(con, x.ContoArrivoID, C); x.CategoriaID = RifN(cat, x.CategoriaID, K); }
        foreach (var x in RegoleTag ?? []) { x.RegolaID = Rif(reg, x.RegolaID, R); x.TagID = Rif(tag, x.TagID, T); }
        foreach (var x in Ricorrenti ?? []) { x.ContoID = Rif(con, x.ContoID, C); x.CategoriaID = RifN(cat, x.CategoriaID, K); }
        foreach (var x in Saldi ?? []) x.ContoID = Rif(con, x.ContoID, C);
    }

    private static void Metti<T>(ArchivioDati a, DatiTabella<T> t, List<T>? righe, Action<T>? prepara = null) where T : class, IEntita<T>
    {
        foreach (var r in righe ?? [])
        {
            prepara?.Invoke(r);
            var k = r.Chiave();
            if (k <= 0) throw new InvalidOperationException("Esportazione non valida: record senza identificativo.");
            if (t.Righe.ContainsKey(k)) throw new InvalidOperationException("Esportazione non valida: identificativi ripetuti.");
            t.Righe[k] = new Riga<T> { Dati = r, Mod = a.Adesso() };
        }
    }
}
