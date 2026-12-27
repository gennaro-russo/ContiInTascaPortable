
using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Tags;
using ContiInTasca.Shared.Proiezioni;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Proiezioni;

public interface IProiezioniService
{
    Task<ProiezioneDto> CalcolaAsync(RichiestaProiezioneRequest req, int utenteId, int? scope, CancellationToken ct = default);
}

/// <summary>
/// Proiezione a N mesi (default 12) del saldo dei conti e delle entrate/uscite per categoria.
///
/// Modello per ciascun conto e mese futuro:
///   variazione = Σ ricorrenti CONFERMATE che scadono nel mese
///              + Σ medie mensili per categoria dei movimenti storici NON coperti da ricorrenti.
/// Così una spesa ricorrente (es. affitto) non viene contata due volte.
/// - Saldo di partenza = saldo calcolato del conto (somma di tutti i movimenti, come in Movimenti).
/// - Medie = somma dei movimenti non coperti negli ultimi MesiStorico mesi COMPLETI / mesi effettivi
///   (dal primo movimento del conto nella finestra, così un conto recente non viene sottostimato).
/// - Mese corrente: solo la parte residua (media × giorni rimanenti / giorni del mese) e le ricorrenti
///   con scadenza da oggi in poi.
/// - Giroconti: inclusi nel saldo del singolo conto, esclusi dal confronto entrate/uscite e dalla
///   tabella per categoria (fra conti propri si compensano).
/// </summary>
public sealed class ProiezioniService : IProiezioniService
{
    private const string NomeSenzaCategoria = "(Senza categoria)";
    private readonly ContiInTascaDbContext _db;
    public ProiezioniService(ContiInTascaDbContext db) => _db = db;

    public async Task<ProiezioneDto> CalcolaAsync(RichiestaProiezioneRequest req, int utenteId, int? scope, CancellationToken ct = default)
    {
        int mesiFut = Math.Clamp(req.Mesi, 1, 24);
        int mesiSto = Math.Clamp(req.MesiStorico, 1, 36);
        var oggi = DateTime.Today;
        var meseCorrente = new DateTime(oggi.Year, oggi.Month, 1);
        var inizioStorico = meseCorrente.AddMonths(-mesiSto);
        var mesiStorici = Enumerable.Range(0, mesiSto).Select(i => inizioStorico.AddMonths(i)).ToList();
        var mesiPrevisti = Enumerable.Range(0, mesiFut).Select(i => meseCorrente.AddMonths(i)).ToList();
        double giorniMese = DateTime.DaysInMonth(oggi.Year, oggi.Month);
        decimal frazioneCorrente = (decimal)((giorniMese - oggi.Day + 1) / giorniMese);

        // ---- Conti inclusi
        var contiQ = _db.CntConti.AsNoTracking().Where(c => c.DataFine == null);
        var cs = Common.ScopeQueries.ContiVisibili(_db, scope);
        if (cs != null) contiQ = contiQ.Where(c => cs.Contains(c.ContoID));
        if (req.ContiID is { Count: > 0 } sel) contiQ = contiQ.Where(c => sel.Contains(c.ContoID));
        var conti = await contiQ.OrderBy(c => c.Conto).Select(c => new { c.ContoID, c.Conto }).ToListAsync(ct);
        var contiIds = conti.Select(c => c.ContoID).ToList();

        // ---- Saldo attuale per conto (somma di tutti i movimenti) e movimenti dal mese corrente in poi
        var saldi = await _db.CntMovimenti.AsNoTracking()
            .Where(m => contiIds.Contains(m.ContoID))
            .GroupBy(m => m.ContoID)
            .Select(g => new { ContoID = g.Key, Saldo = g.Sum(x => x.Importo) })
            .ToDictionaryAsync(x => x.ContoID, x => x.Saldo, ct);

        // ---- Storico (dalla finestra fino a oggi) in forma analizzabile
        var movs = contiIds.Count == 0
            ? new List<RicorrentiService.MovAnalisi>()
            : await RicorrentiService.CaricaMovimentiAsync(_db, scope, contiIds, inizioStorico, ct);
        var storico = movs.Where(m => m.Data < meseCorrente).ToList();

        // ---- Ricorrenti confermate dei conti inclusi
        var ricorrenti = await _db.CntSpeseRicorrenti.AsNoTracking()
            .Where(r => r.UtenteID == utenteId && r.Stato == (byte)StatoRicorrente.Confermata && contiIds.Contains(r.ContoID))
            .ToListAsync(ct);
        var daConfermare = await _db.CntSpeseRicorrenti.AsNoTracking()
            .CountAsync(r => r.UtenteID == utenteId && r.Stato == (byte)StatoRicorrente.Proposta, ct);

        // ---- Categorie: radice di ogni categoria (la tabella previsionale è per macro-categoria)
        var cat = await _db.CntCategorie.AsNoTracking()
            .Select(c => new { c.CategoriaID, c.Categoria, c.CategoriaPadreID }).ToListAsync(ct);
        var catById = cat.ToDictionary(c => c.CategoriaID);
        int? Radice(int? id)
        {
            if (id is null) return null;
            var c = id.Value;
            for (int guard = 0; guard < 64 && catById.TryGetValue(c, out var x) && x.CategoriaPadreID is int p; guard++) c = p;
            return c;
        }
        string NomeCat(int? id) => id is { } i && catById.TryGetValue(i, out var c) ? c.Categoria : NomeSenzaCategoria;

        // ---- Medie mensili per (conto, radice categoria, giroconto) dei movimenti NON coperti da ricorrenti
        var medie = new Dictionary<(int Conto, int? Radice, bool Giro), decimal>();
        foreach (var gConto in storico.GroupBy(m => m.ContoID))
        {
            var primo = gConto.Min(m => m.Data);
            var primoMese = new DateTime(primo.Year, primo.Month, 1);
            int mesiEff = Math.Clamp((meseCorrente.Year - primoMese.Year) * 12 + meseCorrente.Month - primoMese.Month, 1, mesiSto);
            foreach (var g in gConto.Where(m => !ricorrenti.Any(r => RicorrentiService.Copre(r, m)))
                                    .GroupBy(m => (Radice(m.CategoriaID), m.Giroconto)))
                medie[(gConto.Key, g.Key.Item1, g.Key.Giroconto)] = g.Sum(m => m.Importo) / mesiEff;
        }

        // ---- Ricorrenti per mese: importo che cade nel mese k (mese corrente: solo da oggi in poi)
        decimal RicorrenteNelMese(CntSpeseRicorrenti r, int k)
        {
            var mese = mesiPrevisti[k];
            if (!RicorrentiService.ScadeNelMese(r, mese)) return 0m;
            if (k == 0)
            {
                if (RicorrentiService.Occorrenza(r, mese) < oggi) return 0m;
                // Già addebitata questo mese (es. in anticipo)? Allora non va riproiettata.
                if (movs.Any(m => m.Data >= meseCorrente && RicorrentiService.Copre(r, m))) return 0m;
            }
            return r.ImportoPrevisto;
        }
        decimal Fraz(int k) => k == 0 ? frazioneCorrente : 1m;

        // ---- Saldi per conto: storico (fine mese) e previsto
        var serie = new List<SerieSaldoContoDto>();
        foreach (var c in conti)
        {
            var saldoAttuale = saldi.GetValueOrDefault(c.ContoID);
            var movConto = movs.Where(m => m.ContoID == c.ContoID).ToList();
            // Saldo a fine mese storico = saldo attuale − movimenti successivi a quel mese.
            var sto = mesiStorici.Select(ms =>
            {
                var fine = ms.AddMonths(1);
                return saldoAttuale - movConto.Where(m => m.Data >= fine).Sum(m => m.Importo);
            }).ToList();

            var mediaConto = medie.Where(kv => kv.Key.Conto == c.ContoID).Sum(kv => kv.Value);
            var ricConto = ricorrenti.Where(r => r.ContoID == c.ContoID).ToList();
            var prev = new List<decimal>(mesiFut);
            var saldo = saldoAttuale;
            for (int k = 0; k < mesiFut; k++)
            {
                saldo += mediaConto * Fraz(k) + ricConto.Sum(r => RicorrenteNelMese(r, k));
                prev.Add(Math.Round(saldo, 2));
            }
            serie.Add(new SerieSaldoContoDto(c.ContoID, c.Conto, saldoAttuale, sto.Select(x => Math.Round(x, 2)).ToList(), prev));
        }

        // ---- Previsione per macro-categoria (esclusi giroconti)
        // Le ricorrenti SENZA categoria hanno una riga propria (col loro nome), per non confondersi
        // con la media dei movimenti non categorizzati.
        var chiaviCat = medie.Keys.Where(k => !k.Giro).Select(k => k.Radice)
            .Concat(ricorrenti.Where(r => r.CategoriaID != null).Select(r => Radice(r.CategoriaID))).Distinct().ToList();
        var righeCategoria = chiaviCat.Select(rad =>
            {
                var media = medie.Where(kv => !kv.Key.Giro && kv.Key.Radice == rad).Sum(kv => kv.Value);
                var ricCat = ricorrenti.Where(r => r.CategoriaID != null && Radice(r.CategoriaID) == rad).ToList();
                var ricMensile = ricCat.Sum(r => r.ImportoPrevisto / Math.Max((byte)1, r.Frequenza));
                var previsto = Enumerable.Range(0, mesiFut)
                    .Select(k => Math.Round(media * Fraz(k) + ricCat.Sum(r => RicorrenteNelMese(r, k)), 2)).ToList();
                return new ProiezioneCategoriaDto(rad, NomeCat(rad), Math.Round(media, 2), Math.Round(ricMensile, 2), previsto);
            })
            .Concat(ricorrenti.Where(r => r.CategoriaID == null).Select(r => new ProiezioneCategoriaDto(
                null, "↻ " + r.Descrizione, 0m,
                Math.Round(r.ImportoPrevisto / Math.Max((byte)1, r.Frequenza), 2),
                Enumerable.Range(0, mesiFut).Select(k => RicorrenteNelMese(r, k)).ToList())));
        var perCategoria = righeCategoria
            .Where(p => p.Previsto.Any(v => v != 0))
            .OrderBy(p => p.MediaMensile + p.RicorrentiMensile)   // uscite più pesanti in alto
            .ToList();

        // ---- Confronto storico vs previsto (esclusi giroconti)
        var confronto = new List<ConfrontoMeseDto>();
        foreach (var ms in mesiStorici)
        {
            var nel = storico.Where(m => !m.Giroconto && m.Data >= ms && m.Data < ms.AddMonths(1)).ToList();
            confronto.Add(new ConfrontoMeseDto(ms, nel.Where(m => m.Importo > 0).Sum(m => m.Importo),
                Math.Abs(nel.Where(m => m.Importo < 0).Sum(m => m.Importo)), false));
        }
        var ricNoGiro = ricorrenti; // le ricorrenti rilevate escludono i giroconti
        var medieNoGiro = medie.Where(kv => !kv.Key.Giro).ToList();
        for (int k = 0; k < mesiFut; k++)
        {
            decimal ent = 0, usc = 0;
            // Le medie per categoria hanno segno netto: positive → entrate, negative → uscite.
            foreach (var kv in medieNoGiro)
            {
                var v = kv.Value * Fraz(k);
                if (v >= 0) ent += v; else usc -= v;
            }
            foreach (var r in ricNoGiro)
            {
                var v = RicorrenteNelMese(r, k);
                if (v >= 0) ent += v; else usc -= v;
            }
            // Mese corrente: si somma quanto già avvenuto da inizio mese, così il confronto è sul mese intero.
            if (k == 0)
            {
                var gia = movs.Where(m => !m.Giroconto && m.Data >= meseCorrente).ToList();
                ent += gia.Where(m => m.Importo > 0).Sum(m => m.Importo);
                usc += Math.Abs(gia.Where(m => m.Importo < 0).Sum(m => m.Importo));
            }
            confronto.Add(new ConfrontoMeseDto(mesiPrevisti[k], Math.Round(ent, 2), Math.Round(usc, 2), true));
        }

        return new ProiezioneDto(DateTime.Now, mesiStorici, mesiPrevisti, serie, perCategoria, confronto,
            ricorrenti.Count, daConfermare);
    }
}
