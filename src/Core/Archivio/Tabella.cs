using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ContiInTasca.Model.Entities;

namespace ContiInTasca.Archivio;

/// <summary>Record dell'archivio con i dati che servono a unire due telefoni.</summary>
public sealed class Riga<T>
{
    public T Dati { get; set; } = default!;
    /// <summary>Momento dell'ultima modifica (tick UTC, sempre crescente sullo stesso telefono).</summary>
    public long Mod { get; set; }
    /// <summary>Lapide: il record è eliminato, ma si conserva per propagare l'eliminazione.</summary>
    public bool Eliminato { get; set; }
}

/// <summary>Contenuto condiviso di una tabella (vive quanto l'app).</summary>
public sealed class DatiTabella<T> where T : class, IEntita<T>
{
    public readonly Dictionary<long, Riga<T>> Righe = new();
    public readonly JsonTypeInfo<T> Json;
    private readonly bool _idByte;

    public DatiTabella(JsonTypeInfo<T> json, bool idByte = false) { Json = json; _idByte = idByte; }

    public IEnumerable<T> Vive() => Righe.Values.Where(r => !r.Eliminato).Select(r => r.Dati);
    public bool Esiste(long chiave) => Righe.TryGetValue(chiave, out var r) && !r.Eliminato;
    public string Testo(T e) => JsonSerializer.Serialize(e, Json);

    /// <summary>Prossimo ID libero nell'intervallo riservato a questo telefono (considera anche le lapidi).</summary>
    public int NuovoId(int dispositivo)
    {
        if (_idByte)
        {
            for (int i = 4; i <= 250; i++) if (!Righe.ContainsKey(i)) return i;
            throw new InvalidOperationException("Troppe tipologie.");
        }
        long da = (long)dispositivo * ArchivioDati.IdPerDispositivo, a = da + ArchivioDati.IdPerDispositivo, max = da;
        foreach (var k in Righe.Keys) if (k > max && k < a) max = k;
        if (max + 1 >= a) throw new InvalidOperationException("Identificativi esauriti su questo telefono.");
        return (int)(max + 1);
    }

    public void Carica(IEnumerable<Riga<T>>? righe)
    {
        Righe.Clear();
        foreach (var r in righe ?? []) Righe[r.Dati.Chiave()] = r;
    }

    /// <summary>Prende dall'altro archivio i record mancanti o più recenti. A parità di data vince un criterio fisso.</summary>
    public (int Nuovi, int Aggiornati, int Eliminati) Unisci(IEnumerable<Riga<T>>? altri)
    {
        int n = 0, agg = 0, el = 0;
        foreach (var a in altri ?? [])
        {
            var k = a.Dati.Chiave();
            if (!Righe.TryGetValue(k, out var mia))
            {
                Righe[k] = a;
                if (!a.Eliminato) n++;
                continue;
            }
            bool prendi = a.Mod > mia.Mod;
            if (a.Mod == mia.Mod)
                prendi = a.Eliminato != mia.Eliminato
                    ? a.Eliminato
                    : string.CompareOrdinal(Testo(a.Dati), Testo(mia.Dati)) > 0;
            if (!prendi) continue;
            if (a.Eliminato && !mia.Eliminato) el++;
            else if (!a.Eliminato && (mia.Eliminato || Testo(a.Dati) != Testo(mia.Dati))) agg++;
            Righe[k] = a;
        }
        return (n, agg, el);
    }

    /// <summary>Riporta la tabella al contenuto di una copia, ma come modifiche fatte adesso: così vincono anche sugli altri dispositivi.</summary>
    public void TornaA(IEnumerable<Riga<T>> copia, Func<long> adesso)
    {
        var allora = new HashSet<long>();
        foreach (var c in copia.Where(c => !c.Eliminato))
        {
            var k = c.Dati.Chiave(); allora.Add(k);
            if (!Righe.TryGetValue(k, out var mia) || mia.Eliminato || Testo(mia.Dati) != Testo(c.Dati))
                Righe[k] = new() { Dati = c.Dati.Copia(), Mod = adesso() };
        }
        foreach (var (k, r) in Righe)
            if (!r.Eliminato && !allora.Contains(k)) { r.Eliminato = true; r.Mod = adesso(); }
    }

    public void Seppellisci(long chiave)
    {
        if (Righe.TryGetValue(chiave, out var r) && !r.Eliminato) { r.Eliminato = true; r.Mod++; }
    }

    public void Rianima(long chiave)
    {
        if (Righe.TryGetValue(chiave, out var r) && r.Eliminato) { r.Eliminato = false; r.Mod++; }
    }

    /// <summary>Modifica automatica (dopo un'unione): stesso risultato su entrambi i telefoni.</summary>
    public void Ritocca(long chiave, Action<T> modifica)
    {
        if (!Righe.TryGetValue(chiave, out var r)) return;
        modifica(r.Dati); r.Mod++;
    }
}

internal interface ITabellaContesto
{
    /// <summary>Applica le modifiche in sospeso. Ritorna true se qualcosa è cambiato.</summary>
    bool Applica();
    void Dimentica();
}

/// <summary>
/// Tabella vista da un'operazione. I record letti sono COPIE: le modifiche entrano nell'archivio solo
/// con SaveChangesAsync, così un'operazione interrotta da un errore non lascia dati a metà.
/// </summary>
public sealed class Tabella<T> : IEnumerable<T>, ITabellaContesto where T : class, IEntita<T>
{
    private readonly ArchivioDati _arch;
    private readonly DatiTabella<T> _dati;
    private readonly Dictionary<long, (T Copia, T Originale)> _seguiti = new();
    private readonly List<T> _nuovi = new();
    private readonly HashSet<long> _rimossi = new();

    internal Tabella(ArchivioDati arch, DatiTabella<T> dati) { _arch = arch; _dati = dati; }

    /// <summary>Lettura diretta, senza copie: i record non vanno modificati.</summary>
    public IEnumerable<T> AsNoTracking() => _dati.Vive();

    private T Segui(T originale)
    {
        var k = originale.Chiave();
        if (_seguiti.TryGetValue(k, out var s)) return s.Copia;
        var c = originale.Copia();
        _seguiti[k] = (c, originale);
        return c;
    }

    public IEnumerator<T> GetEnumerator() => _dati.Vive().Select(Segui).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public IEnumerable<T> Where(Func<T, bool> filtro) => _dati.Vive().Where(filtro).Select(Segui);
    public Task<T?> FirstOrDefaultAsync(Func<T, bool> filtro, CancellationToken ct = default)
        => Task.FromResult(_dati.Vive().FirstOrDefault(filtro) is { } x ? Segui(x) : null);
    public Task<bool> AnyAsync(Func<T, bool> filtro, CancellationToken ct = default) => Task.FromResult(_dati.Vive().Any(filtro));

    public void Add(T e) => _nuovi.Add(e);
    public void AddRange(IEnumerable<T> e) => _nuovi.AddRange(e);
    public void Remove(T e) => _rimossi.Add(e.Chiave());
    public void RemoveRange(IEnumerable<T> e) { foreach (var x in e.ToList()) Remove(x); }

    void ITabellaContesto.Dimentica() { _seguiti.Clear(); _nuovi.Clear(); _rimossi.Clear(); }

    bool ITabellaContesto.Applica()
    {
        bool cambiato = false;
        foreach (var k in _rimossi)
        {
            if (!_dati.Righe.TryGetValue(k, out var r) || r.Eliminato) continue;
            r.Eliminato = true; r.Mod = _arch.Adesso(); cambiato = true;
        }
        foreach (var (k, (copia, orig)) in _seguiti)
        {
            if (_rimossi.Contains(k) || !_dati.Righe.TryGetValue(k, out var r)) continue;
            if (_dati.Testo(copia) == _dati.Testo(orig)) continue;
            r.Dati = copia.Copia(); r.Mod = _arch.Adesso(); cambiato = true;
        }
        foreach (var e in _nuovi)
        {
            if (e.Chiave() == 0) e.ImpostaId(_dati.NuovoId(_arch.Dispositivo));
            // Adesso() è sempre maggiore della lapide eventualmente presente.
            _dati.Righe[e.Chiave()] = new Riga<T> { Dati = e.Copia(), Mod = _arch.Adesso() };
            cambiato = true;
        }
        // I nuovi restano "seguiti": il codice può modificarli dopo il salvataggio.
        foreach (var e in _nuovi) _seguiti[e.Chiave()] = (e, e.Copia());
        foreach (var k in _seguiti.Keys.ToList())
        {
            if (_rimossi.Contains(k)) _seguiti.Remove(k);
            else _seguiti[k] = (_seguiti[k].Copia, _seguiti[k].Copia.Copia());
        }
        _nuovi.Clear(); _rimossi.Clear();
        return cambiato;
    }
}
