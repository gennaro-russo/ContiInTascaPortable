using System.Text.Json;
using System.Text.Json.Serialization;
using ContiInTasca.Model.Entities;

namespace ContiInTasca.Archivio;

/// <summary>Telefono che ha partecipato all'archivio: il numero riserva un intervallo di ID.</summary>
public sealed record Partecipante(int Numero, Guid Guid);

/// <summary>Contenuto dell'archivio così come viene serializzato (e poi sempre cifrato).</summary>
public sealed class FotoArchivio
{
    public int Versione { get; set; } = 1;
    public Guid ArchivioID { get; set; }
    public int Dispositivo { get; set; }
    public Guid DispositivoGuid { get; set; }
    public DateTime Creato { get; set; }
    public List<Partecipante> Partecipanti { get; set; } = new();
    public List<Riga<CntMovimenti>> Movimenti { get; set; } = new();
    public List<Riga<CntConti>> Conti { get; set; } = new();
    public List<Riga<CntCategorie>> Categorie { get; set; } = new();
    public List<Riga<CntCategorieAlias>> Alias { get; set; } = new();
    public List<Riga<CntTag>> Tag { get; set; } = new();
    public List<Riga<CntMovimentiTag>> MovimentiTag { get; set; } = new();
    public List<Riga<CntRegoleCategorizzazione>> Regole { get; set; } = new();
    public List<Riga<CntRegoleCategorizzazioneTag>> RegoleTag { get; set; } = new();
    public List<Riga<CntSpeseRicorrenti>> Ricorrenti { get; set; } = new();
    public List<Riga<CntContiSaldiStorico>> Saldi { get; set; } = new();
    public List<Riga<CntContiTipologie>> TipologieConti { get; set; } = new();
    public List<Riga<CntBanche>> Banche { get; set; } = new();
    public List<Riga<AnaPersone>> Persone { get; set; } = new();

    /// <summary>Impronta dei soli dati (non di quale dispositivo ha scritto il file): uguale = niente da sincronizzare.</summary>
    public string Impronta()
    {
        static List<Riga<T>> O<T>(List<Riga<T>> l) where T : class, IEntita<T> => l.OrderBy(r => r.Dati.Chiave()).ToList();
        var f = new FotoArchivio
        {
            ArchivioID = ArchivioID, Partecipanti = Partecipanti.OrderBy(p => p.Numero).ToList(),
            Movimenti = O(Movimenti), Conti = O(Conti), Categorie = O(Categorie), Alias = O(Alias), Tag = O(Tag), MovimentiTag = O(MovimentiTag),
            Regole = O(Regole), RegoleTag = O(RegoleTag), Ricorrenti = O(Ricorrenti), Saldi = O(Saldi),
            TipologieConti = O(TipologieConti), Banche = O(Banche), Persone = O(Persone)
        };
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(f, ArchivioJson.Default.FotoArchivio)));
    }
}

[JsonSourceGenerationOptions(Converters = [typeof(DataSemplice)])]
[JsonSerializable(typeof(FotoArchivio))]
[JsonSerializable(typeof(DatiServer))]
[JsonSerializable(typeof(CntMovimentiTipologie))]
public sealed partial class ArchivioJson : JsonSerializerContext;

public sealed record EsitoUnione(int Nuovi, int Aggiornati, int Eliminati, int DoppioniTolti);

/// <summary>
/// Tutti i dati dell'app, in memoria. Niente database: la persistenza è un unico file cifrato
/// (vedi <see cref="CustodeArchivio"/>).
/// </summary>
public sealed class ArchivioDati
{
    /// <summary>ID riservati a ciascun telefono: 1 = 10.000.001…, 2 = 20.000.001… (0 = dati arrivati dal server).</summary>
    public const int IdPerDispositivo = 10_000_000;
    public const int MaxDispositivi = 200;
    /// <summary>Utente unico: l'archivio è condiviso in famiglia, senza utenze separate.</summary>
    public const int Utente = 1;

    public Guid ArchivioID { get; private set; } = Guid.NewGuid();
    public int Dispositivo { get; private set; }
    public Guid DispositivoGuid { get; private set; } = Guid.NewGuid();
    public DateTime Creato { get; private set; } = DateTime.UtcNow;
    public List<Partecipante> Partecipanti { get; private set; } = new();

    public readonly DatiTabella<CntMovimenti> Movimenti = new(ArchivioJson.Default.CntMovimenti);
    public readonly DatiTabella<CntConti> Conti = new(ArchivioJson.Default.CntConti);
    public readonly DatiTabella<CntCategorie> Categorie = new(ArchivioJson.Default.CntCategorie);
    public readonly DatiTabella<CntCategorieAlias> Alias = new(ArchivioJson.Default.CntCategorieAlias);
    public readonly DatiTabella<CntTag> Tag = new(ArchivioJson.Default.CntTag);
    public readonly DatiTabella<CntMovimentiTag> MovimentiTag = new(ArchivioJson.Default.CntMovimentiTag);
    public readonly DatiTabella<CntRegoleCategorizzazione> Regole = new(ArchivioJson.Default.CntRegoleCategorizzazione);
    public readonly DatiTabella<CntRegoleCategorizzazioneTag> RegoleTag = new(ArchivioJson.Default.CntRegoleCategorizzazioneTag);
    public readonly DatiTabella<CntSpeseRicorrenti> Ricorrenti = new(ArchivioJson.Default.CntSpeseRicorrenti);
    public readonly DatiTabella<CntContiSaldiStorico> Saldi = new(ArchivioJson.Default.CntContiSaldiStorico);
    public readonly DatiTabella<CntContiTipologie> TipologieConti = new(ArchivioJson.Default.CntContiTipologie);
    public readonly DatiTabella<CntBanche> Banche = new(ArchivioJson.Default.CntBanche);
    public readonly DatiTabella<AnaPersone> Persone = new(ArchivioJson.Default.AnaPersone);
    /// <summary>Elenco fisso, non salvato.</summary>
    public readonly DatiTabella<CntMovimentiTipologie> MovimentiTipologie = new(ArchivioJson.Default.CntMovimentiTipologie, idByte: true);

    /// <summary>True se ci sono modifiche non ancora scritte su disco.</summary>
    public bool DaSalvare { get; set; }

    private long _ultimo;

    public ArchivioDati()
    {
        byte i = 1;
        foreach (var n in new[] { "Spesa", "Giroconto", "Stipendio", "Entrata", "Rimborso", "Finanziamento", "Investimento" })
        {
            MovimentiTipologie.Righe[i] = new() { Dati = new() { TipoMovimentoID = i, TipoMovimento = n, IsAttiva = true } };
            i++;
        }
    }

    public long Adesso() => _ultimo = Math.Max(DateTime.UtcNow.Ticks, _ultimo + 1);

    public static ArchivioDati Nuovo()
    {
        var a = new ArchivioDati();
        a.Partecipa();
        DatiIniziali.Semina(a);
        a.DaSalvare = true;
        return a;
    }

    /// <summary>Assegna a questo telefono un numero mai usato in questo archivio.</summary>
    public void Partecipa()
    {
        var usati = Partecipanti.Select(p => p.Numero).ToHashSet();
        var liberi = Enumerable.Range(1, MaxDispositivi).Where(n => !usati.Contains(n)).ToArray();
        if (liberi.Length == 0) throw new InvalidOperationException("Troppi telefoni collegati a questo archivio.");
        // Casuale: due telefoni che partono dallo stesso file quasi certamente scelgono numeri diversi.
        Dispositivo = liberi[System.Security.Cryptography.RandomNumberGenerator.GetInt32(liberi.Length)];
        DispositivoGuid = Guid.NewGuid();
        Partecipanti.Add(new Partecipante(Dispositivo, DispositivoGuid));
        DaSalvare = true;
    }

    public FotoArchivio Fotografa() => new()
    {
        ArchivioID = ArchivioID, Dispositivo = Dispositivo, DispositivoGuid = DispositivoGuid, Creato = Creato,
        Partecipanti = Partecipanti.ToList(),
        Movimenti = Movimenti.Righe.Values.ToList(), Conti = Conti.Righe.Values.ToList(),
        Categorie = Categorie.Righe.Values.ToList(), Alias = Alias.Righe.Values.ToList(),
        Tag = Tag.Righe.Values.ToList(), MovimentiTag = MovimentiTag.Righe.Values.ToList(),
        Regole = Regole.Righe.Values.ToList(), RegoleTag = RegoleTag.Righe.Values.ToList(),
        Ricorrenti = Ricorrenti.Righe.Values.ToList(), Saldi = Saldi.Righe.Values.ToList(),
        TipologieConti = TipologieConti.Righe.Values.ToList(), Banche = Banche.Righe.Values.ToList(),
        Persone = Persone.Righe.Values.ToList()
    };

    public static ArchivioDati Da(FotoArchivio f)
    {
        if (f.Versione > 1) throw new InvalidOperationException("Il file è stato creato da una versione più recente dell'app: aggiorna l'app.");
        if (f.ArchivioID == Guid.Empty) throw new InvalidOperationException("Il file non contiene un archivio valido.");
        var a = new ArchivioDati
        {
            ArchivioID = f.ArchivioID, Dispositivo = f.Dispositivo, DispositivoGuid = f.DispositivoGuid,
            Creato = f.Creato, Partecipanti = f.Partecipanti
        };
        a.Movimenti.Carica(f.Movimenti); a.Conti.Carica(f.Conti); a.Categorie.Carica(f.Categorie); a.Alias.Carica(f.Alias);
        a.Tag.Carica(f.Tag); a.MovimentiTag.Carica(f.MovimentiTag); a.Regole.Carica(f.Regole); a.RegoleTag.Carica(f.RegoleTag);
        a.Ricorrenti.Carica(f.Ricorrenti); a.Saldi.Carica(f.Saldi); a.TipologieConti.Carica(f.TipologieConti);
        a.Banche.Carica(f.Banche); a.Persone.Carica(f.Persone);
        a._ultimo = a.UltimaModifica();
        return a;
    }

    private long UltimaModifica()
    {
        static long M<T>(DatiTabella<T> t) where T : class, IEntita<T> => t.Righe.Count == 0 ? 0 : t.Righe.Values.Max(r => r.Mod);
        return new[] { M(Movimenti), M(Conti), M(Categorie), M(Alias), M(Tag), M(MovimentiTag), M(Regole), M(RegoleTag),
                       M(Ricorrenti), M(Saldi), M(TipologieConti), M(Banche), M(Persone) }.Max();
    }

    // ───────────────────────────── Unione con l'altro telefono ─────────────────────────────

    /// <summary>
    /// Unisce i dati dell'altro telefono: per ogni record vince la modifica più recente e le eliminazioni
    /// si propagano. Unire A con B o B con A porta allo stesso risultato.
    /// </summary>
    public EsitoUnione Unisci(FotoArchivio f)
    {
        if (f.Versione > 1) throw new InvalidOperationException("Il file è stato creato da una versione più recente dell'app: aggiorna l'app.");
        if (f.ArchivioID != ArchivioID)
            throw new InvalidOperationException("Il file appartiene a un altro archivio. Per usarlo qui scegli «Ripristina un backup».");
        foreach (var p in f.Partecipanti)
        {
            var mio = Partecipanti.FirstOrDefault(x => x.Numero == p.Numero);
            if (mio is null) Partecipanti.Add(p);
            else if (mio.Guid != p.Guid)
                throw new InvalidOperationException("I due dispositivi usano lo stesso numero interno. Su uno dei due apri il file più recente con «Ripristina un backup» e riprova.");
        }

        var e = new[]
        {
            Movimenti.Unisci(f.Movimenti), Conti.Unisci(f.Conti), Categorie.Unisci(f.Categorie), Alias.Unisci(f.Alias),
            Tag.Unisci(f.Tag), MovimentiTag.Unisci(f.MovimentiTag), Regole.Unisci(f.Regole), RegoleTag.Unisci(f.RegoleTag),
            Ricorrenti.Unisci(f.Ricorrenti), Saldi.Unisci(f.Saldi), TipologieConti.Unisci(f.TipologieConti),
            Banche.Unisci(f.Banche), Persone.Unisci(f.Persone)
        };
        int doppioni = Riordina();
        _ultimo = Math.Max(_ultimo, UltimaModifica());
        DaSalvare = true;
        return new EsitoUnione(e.Sum(x => x.Nuovi), e.Sum(x => x.Aggiornati), e.Sum(x => x.Eliminati), doppioni);
    }

    /// <summary>
    /// Ripristina una copia di questo stesso archivio. Le differenze diventano modifiche nuove: se si rimettessero le
    /// date vecchie, alla prima sincronizzazione vincerebbero di nuovo i dati da cui si voleva tornare indietro.
    /// </summary>
    public void TornaA(FotoArchivio f)
    {
        if (f.Versione > 1) throw new InvalidOperationException("Il file è stato creato da una versione più recente dell'app: aggiorna l'app.");
        if (f.ArchivioID != ArchivioID) throw new InvalidOperationException("La copia appartiene a un altro archivio.");
        foreach (var p in f.Partecipanti) if (Partecipanti.All(x => x.Numero != p.Numero)) Partecipanti.Add(p);
        Movimenti.TornaA(f.Movimenti, Adesso); Conti.TornaA(f.Conti, Adesso); Categorie.TornaA(f.Categorie, Adesso); Alias.TornaA(f.Alias, Adesso);
        Tag.TornaA(f.Tag, Adesso); MovimentiTag.TornaA(f.MovimentiTag, Adesso); Regole.TornaA(f.Regole, Adesso); RegoleTag.TornaA(f.RegoleTag, Adesso);
        Ricorrenti.TornaA(f.Ricorrenti, Adesso); Saldi.TornaA(f.Saldi, Adesso); TipologieConti.TornaA(f.TipologieConti, Adesso);
        Banche.TornaA(f.Banche, Adesso); Persone.TornaA(f.Persone, Adesso);
        DaSalvare = true;
    }

    private static int Origine(long id) => (int)(id / IdPerDispositivo);

    /// <summary>Rimette in ordine i riferimenti dopo un'unione. Deterministico e ripetibile.</summary>
    private int Riordina()
    {
        // 0) Le due righe di un giroconto vivono o muoiono insieme: decide la modifica più recente. Se restasse una
        //    riga sola, il saldo totale cambierebbe senza motivo.
        foreach (var g in Movimenti.Righe.Values.Where(r => r.Dati.GirocontoID != null).GroupBy(r => r.Dati.GirocontoID).ToList())
        {
            if (!g.Any(r => r.Eliminato) || g.All(r => r.Eliminato)) continue;
            bool vivi = g.Where(r => !r.Eliminato).Max(r => r.Mod) >= g.Where(r => r.Eliminato).Max(r => r.Mod);
            foreach (var r in g.ToList()) if (vivi) Movimenti.Rianima(r.Dati.MovimentoID); else Movimenti.Seppellisci(r.Dati.MovimentoID);
        }

        // 1) Un record in uso non può puntare a qualcosa che l'altro telefono ha eliminato: lo si recupera.
        foreach (var m in Movimenti.Vive().ToList())
        {
            Conti.Rianima(m.ContoID);
            if (m.CategoriaID is { } c) Categorie.Rianima(c);
        }
        foreach (var r in Ricorrenti.Vive().ToList()) { Conti.Rianima(r.ContoID); if (r.CategoriaID is { } c) Categorie.Rianima(c); }
        foreach (var r in Regole.Vive().ToList())
        {
            if (r.CategoriaID is { } c) Categorie.Rianima(c);
            if (r.ContoPartenzaID is { } p) Conti.Rianima(p);
            if (r.ContoArrivoID is { } a) Conti.Rianima(a);
        }
        foreach (var a in Alias.Vive().ToList()) if (!Categorie.Esiste(a.CategoriaID)) Alias.Seppellisci(a.Chiave());
        for (int giro = 0; giro < 50; giro++)   // risale la gerarchia
        {
            var orfane = Categorie.Vive().Where(c => c.CategoriaPadreID is { } p && !Categorie.Esiste(p)).ToList();
            if (orfane.Count == 0) break;
            foreach (var c in orfane)
                if (Categorie.Righe.ContainsKey(c.CategoriaPadreID!.Value)) Categorie.Rianima(c.CategoriaPadreID.Value);
                else Categorie.Ritocca(c.CategoriaID, x => x.CategoriaPadreID = null);
        }
        foreach (var c in Conti.Vive().ToList()) { TipologieConti.Rianima(c.ContoTipologiaID); if (c.BancaID is { } b) Banche.Rianima(b); }

        // 2) Spostamenti incrociati di categorie possono creare un ciclo: si stacca la categoria con ID più alto.
        foreach (var c in Categorie.Vive().OrderByDescending(c => c.CategoriaID).ToList())
        {
            var visti = new HashSet<int> { c.CategoriaID };
            var p = c.CategoriaPadreID;
            while (p is { } id && Categorie.Righe.TryGetValue(id, out var r))
            {
                if (!visti.Add(id))
                {
                    if (id == c.CategoriaID) Categorie.Ritocca(c.CategoriaID, x => x.CategoriaPadreID = null);
                    break;
                }
                p = r.Dati.CategoriaPadreID;
            }
        }

        // 3) Stessa categoria / alias / tag creati su entrambi i telefoni: resta quello con ID più basso.
        for (int giro = 0; giro < 50; giro++)
        {
            var gruppi = Categorie.Vive().Where(c => c.DataFine == null)
                .GroupBy(c => (c.CategoriaPadreID, Nome: c.Categoria.Trim().ToUpperInvariant())).Where(g => g.Count() > 1).ToList();
            if (gruppi.Count == 0) break;
            foreach (var g in gruppi)
            {
                int tieni = g.Min(c => c.CategoriaID);
                foreach (var via in g.Select(c => c.CategoriaID).Where(i => i != tieni).ToList())
                {
                    foreach (var m in Movimenti.Vive().Where(m => m.CategoriaID == via).ToList()) Movimenti.Ritocca(m.MovimentoID, x => x.CategoriaID = tieni);
                    foreach (var r in Ricorrenti.Vive().Where(m => m.CategoriaID == via).ToList()) Ricorrenti.Ritocca(r.SpesaRicorrenteID, x => x.CategoriaID = tieni);
                    foreach (var r in Regole.Vive().Where(m => m.CategoriaID == via).ToList()) Regole.Ritocca(r.RegolaID, x => x.CategoriaID = tieni);
                    foreach (var a in Alias.Vive().Where(m => m.CategoriaID == via).ToList()) Alias.Ritocca(a.CategoriaAliasID, x => x.CategoriaID = tieni);
                    foreach (var f in Categorie.Vive().Where(m => m.CategoriaPadreID == via).ToList()) Categorie.Ritocca(f.CategoriaID, x => x.CategoriaPadreID = tieni);
                    Categorie.Seppellisci(via);
                }
            }
        }
        foreach (var g in Alias.Vive().GroupBy(a => a.Alias.Trim().ToUpperInvariant()).Where(g => g.Count() > 1).ToList())
            foreach (var a in g.OrderBy(a => a.CategoriaAliasID).Skip(1).ToList()) Alias.Seppellisci(a.CategoriaAliasID);
        foreach (var g in Tag.Vive().GroupBy(t => t.Tag.Trim().ToUpperInvariant()).Where(g => g.Count() > 1).ToList())
        {
            int tieni = g.Min(t => t.TagID);
            foreach (var via in g.Select(t => t.TagID).Where(i => i != tieni).ToList())
            {
                foreach (var mt in MovimentiTag.Vive().Where(x => x.TagID == via).ToList())
                {
                    var nuovo = new CntMovimentiTag { MovimentoID = mt.MovimentoID, TagID = tieni };
                    if (!MovimentiTag.Esiste(nuovo.Chiave()))
                        MovimentiTag.Righe[nuovo.Chiave()] = new() { Dati = nuovo, Mod = MovimentiTag.Righe[mt.Chiave()].Mod };
                }
                foreach (var rt in RegoleTag.Vive().Where(x => x.TagID == via).ToList())
                {
                    var nuovo = new CntRegoleCategorizzazioneTag { RegolaID = rt.RegolaID, TagID = tieni };
                    if (!RegoleTag.Esiste(nuovo.Chiave()))
                        RegoleTag.Righe[nuovo.Chiave()] = new() { Dati = nuovo, Mod = RegoleTag.Righe[rt.Chiave()].Mod };
                }
                Tag.Seppellisci(via);
            }
        }
        foreach (var g in Banche.Vive().GroupBy(b => b.Banca.Trim().ToUpperInvariant()).Where(g => g.Count() > 1).ToList())
        {
            int tieni = g.Min(b => b.BancaID);
            foreach (var via in g.Select(b => b.BancaID).Where(i => i != tieni).ToList())
            {
                foreach (var c in Conti.Vive().Where(c => c.BancaID == via).ToList()) Conti.Ritocca(c.ContoID, x => x.BancaID = tieni);
                Banche.Seppellisci(via);
            }
        }
        // Un saldo per conto e giorno: prima quello manuale, poi l'ID più basso.
        foreach (var g in Saldi.Vive().GroupBy(s => (s.ContoID, s.DataSaldo.Date)).Where(g => g.Count() > 1).ToList())
            foreach (var s in g.OrderBy(s => s.Origine).ThenBy(s => s.ContoSaldoStoricoID).Skip(1).ToList()) Saldi.Seppellisci(s.ContoSaldoStoricoID);

        foreach (var g in TipologieConti.Vive().Where(t => t.DataFine == null).GroupBy(t => (t.IsContoBancario, Nome: t.ContoTipologia.Trim().ToUpperInvariant())).Where(g => g.Count() > 1).ToList())
        {
            int tieni = g.Min(t => t.ContoTipologiaID);
            foreach (var via in g.Select(t => t.ContoTipologiaID).Where(i => i != tieni).ToList())
            {
                foreach (var c in Conti.Vive().Where(c => c.ContoTipologiaID == via).ToList()) Conti.Ritocca(c.ContoID, x => x.ContoTipologiaID = tieni);
                TipologieConti.Seppellisci(via);
            }
        }
        foreach (var id in RicorrentiDoppie(Ricorrenti.Vive(), r => Origine(r.SpesaRicorrenteID))) Ricorrenti.Seppellisci(id);

        // 4) Lo stesso file della banca importato su entrambi i telefoni: per ogni movimento identico restano
        //    tante copie quante ne ha al massimo UN telefono (due caffè uguali nello stesso file restano due).
        int doppioni = 0;
        foreach (var g in Movimenti.Vive().Where(m => m.Origine == 2)
                     .GroupBy(m => (m.ContoID, m.DataMovimento, m.Importo, m.Movimento, m.Note)).Where(g => g.Count() > 1).ToList())
        {
            var perTelefono = g.GroupBy(m => Origine(m.MovimentoID)).OrderBy(x => x.Key).ToList();
            if (perTelefono.Count < 2) continue;
            int max = perTelefono.Max(x => x.Count());
            var tenuti = perTelefono.First(x => x.Count() == max).OrderBy(m => m.MovimentoID).ToList();
            var via = g.Where(m => !tenuti.Contains(m)).OrderBy(m => m.MovimentoID).ToList();
            for (int i = 0; i < via.Count; i++)
            {
                var da = via[i]; var a = tenuti[i % tenuti.Count];
                // Vale quello che è stato corretto a mano; a parità, la modifica più recente.
                bool meglioDa = da.Ritoccato != a.Ritoccato ? da.Ritoccato : Movimenti.Righe[da.MovimentoID].Mod > Movimenti.Righe[a.MovimentoID].Mod;
                var (primo, secondo) = meglioDa ? (da, a) : (a, da);
                int? cat = primo.Ritoccato ? primo.CategoriaID : primo.CategoriaID ?? secondo.CategoriaID;
                string? descr = primo.Descrizione ?? secondo.Descrizione;
                bool ritoccato = a.Ritoccato || da.Ritoccato;
                if (a.CategoriaID != cat || a.Descrizione != descr || a.Ritoccato != ritoccato)
                    Movimenti.Ritocca(a.MovimentoID, x => { x.CategoriaID = cat; x.Descrizione = descr; x.Ritoccato = ritoccato; });
                foreach (var mt in MovimentiTag.Vive().Where(x => x.MovimentoID == da.MovimentoID).ToList())
                {
                    var nuovo = new CntMovimentiTag { MovimentoID = a.MovimentoID, TagID = mt.TagID };
                    if (!MovimentiTag.Righe.ContainsKey(nuovo.Chiave()))
                        MovimentiTag.Righe[nuovo.Chiave()] = new() { Dati = nuovo, Mod = MovimentiTag.Righe[mt.Chiave()].Mod };
                }
                Movimenti.Seppellisci(da.MovimentoID);
                doppioni++;
            }
        }
        PulisciCollegamenti();
        return doppioni;
    }

    /// <summary>
    /// Ricorrenti uguali rilevate da provenienze diverse (due telefoni, o due utenti del server): ID da togliere.
    /// Restano prima le confermate, poi le ignorate, poi l'ID più basso. Due uguali della stessa provenienza non si toccano.
    /// </summary>
    internal static List<int> RicorrentiDoppie(IEnumerable<CntSpeseRicorrenti> tutte, Func<CntSpeseRicorrenti, int> provenienza)
    {
        static int Grado(byte stato) => stato switch { 2 => 0, 3 => 1, _ => 2 };
        static string Testo(CntSpeseRicorrenti r) => Service.Proiezioni.TestoMovimento.Normalizza(string.IsNullOrWhiteSpace(r.ParolaChiave) ? r.Descrizione : r.ParolaChiave);
        var via = new List<int>();
        var tenute = new List<(CntSpeseRicorrenti R, string Testo, HashSet<int> Prov)>();
        foreach (var r in tutte.OrderBy(r => Grado(r.Stato)).ThenBy(r => r.SpesaRicorrenteID).ToList())
        {
            var t = Testo(r); var p = provenienza(r); var imp = Math.Abs(r.ImportoPrevisto);
            var k = tenute.FirstOrDefault(k => !k.Prov.Contains(p) && k.R.ContoID == r.ContoID && k.R.Frequenza == r.Frequenza
                && Math.Sign(k.R.ImportoPrevisto) == Math.Sign(r.ImportoPrevisto) && t.Length > 0 && k.Testo == t
                && Math.Abs(Math.Abs(k.R.ImportoPrevisto) - imp) <= Math.Max(imp * 0.15m, 2m));
            if (k.R is null) tenute.Add((r, t, [p])); else { k.Prov.Add(p); via.Add(r.SpesaRicorrenteID); }
        }
        return via;
    }

    /// <summary>Controlli di coerenza dopo la conversione dei dati del server.</summary>
    internal void RiordinaDopoImport() => Riordina();

    /// <summary>Toglie le associazioni ai tag di movimenti, regole o tag eliminati (come le cascate del database).</summary>
    internal void PulisciCollegamenti()
    {
        foreach (var x in MovimentiTag.Vive().Where(x => !Movimenti.Esiste(x.MovimentoID) || !Tag.Esiste(x.TagID)).ToList()) MovimentiTag.Seppellisci(x.Chiave());
        foreach (var x in RegoleTag.Vive().Where(x => !Regole.Esiste(x.RegolaID) || !Tag.Esiste(x.TagID)).ToList()) RegoleTag.Seppellisci(x.Chiave());
    }
}

/// <summary>Unità di lavoro di una singola operazione (sostituisce il DbContext dell'app con server).</summary>
public sealed class ContiInTascaDbContext
{
    private readonly ArchivioDati _a;
    private readonly ITabellaContesto[] _tutte;

    public Tabella<CntMovimenti> CntMovimenti { get; }
    public Tabella<CntConti> CntConti { get; }
    public Tabella<CntCategorie> CntCategorie { get; }
    public Tabella<CntCategorieAlias> CntCategorieAlias { get; }
    public Tabella<CntTag> CntTag { get; }
    public Tabella<CntMovimentiTag> CntMovimentiTag { get; }
    public Tabella<CntRegoleCategorizzazione> CntRegoleCategorizzazione { get; }
    public Tabella<CntRegoleCategorizzazioneTag> CntRegoleCategorizzazioneTag { get; }
    public Tabella<CntSpeseRicorrenti> CntSpeseRicorrenti { get; }
    public Tabella<CntContiSaldiStorico> CntContiSaldiStorico { get; }
    public Tabella<CntContiTipologie> CntContiTipologie { get; }
    public Tabella<CntBanche> CntBanche { get; }
    public Tabella<CntMovimentiTipologie> CntMovimentiTipologie { get; }
    public Tabella<AnaPersone> AnaPersone { get; }

    public ContiInTascaDbContext(ArchivioDati a)
    {
        _a = a;
        CntMovimenti = new(a, a.Movimenti); CntConti = new(a, a.Conti); CntCategorie = new(a, a.Categorie);
        CntCategorieAlias = new(a, a.Alias); CntTag = new(a, a.Tag); CntMovimentiTag = new(a, a.MovimentiTag);
        CntRegoleCategorizzazione = new(a, a.Regole); CntRegoleCategorizzazioneTag = new(a, a.RegoleTag);
        CntSpeseRicorrenti = new(a, a.Ricorrenti); CntContiSaldiStorico = new(a, a.Saldi);
        CntContiTipologie = new(a, a.TipologieConti); CntBanche = new(a, a.Banche);
        CntMovimentiTipologie = new(a, a.MovimentiTipologie); AnaPersone = new(a, a.Persone);
        _tutte = [CntMovimenti, CntConti, CntCategorie, CntCategorieAlias, CntTag, CntMovimentiTag, CntRegoleCategorizzazione,
                  CntRegoleCategorizzazioneTag, CntSpeseRicorrenti, CntContiSaldiStorico, CntContiTipologie, CntBanche, AnaPersone];
    }

    public Task SaveChangesAsync(CancellationToken ct = default)
    {
        bool cambiato = false;
        foreach (var t in _tutte) cambiato |= t.Applica();
        if (cambiato) { _a.PulisciCollegamenti(); _a.DaSalvare = true; }
        return Task.CompletedTask;
    }

    /// <summary>Scarta le modifiche non salvate.</summary>
    public void Annulla() { foreach (var t in _tutte) t.Dimentica(); }
}
