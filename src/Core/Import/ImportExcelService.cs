using System.Text.RegularExpressions;

using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Common;
using ContiInTasca.Service.ImportExcel.Parsers;
using ContiInTasca.Service.Regole;
using ContiInTasca.Shared.ImportExcel;
using ContiInTasca.Archivio;
using Microsoft.Extensions.Logging;

namespace ContiInTasca.Service.ImportExcel;

public interface IImportExcelService
{
    Task<RisultatoImportDto> ImportaAsync(int contoId, FormatoFileImport formato, Stream file, int? scopeUtenteId, CancellationToken ct = default);

    /// <summary>
    /// Validazione/anteprima (dry-run): esegue parse, verifica IBAN, dedup e conteggi SENZA scrivere
    /// nulla su DB (niente movimenti, niente categorie auto-create, niente saldi). Usata per abilitare
    /// l'import solo se il file è valido e per mostrare l'elenco errori.
    /// </summary>
    Task<RisultatoImportDto> ValidaAsync(int contoId, FormatoFileImport formato, Stream file, int? scopeUtenteId, CancellationToken ct = default);

    /// <summary>
    /// Restituisce info aggregate (data min/max, conteggio) dei movimenti già importati per i conti
    /// visibili all'utente, utili nella UI Import Excel.
    /// </summary>
    Task<IReadOnlyList<InfoImportContoDto>> InfoContiAsync(int? scopeUtenteId, CancellationToken ct = default);
}

/// <summary>
/// Orchestratore import Excel: verifica IBAN del file vs conto (§5.2.1.4), risolve la categoria via
/// alias (§5.2.1.6/§5.2.2.4.2 con auto-creazione), dedup su (ContoID, Data, Importo, Causale) e
/// inserisce su CntMovimenti come Spese (TipoMovimentoID=1 — segno mantenuto come da file).
/// </summary>
public sealed class ImportExcelService : IImportExcelService
{
    private const byte TipoMovimentoSpesa = 1;

    private readonly ContiInTascaDbContext _db;
    private readonly IntesaA19Parser _intesa;
    private readonly IngA1Parser _ing;
    private readonly UnicreditXlsParser _unicredit;
    private readonly ILogger<ImportExcelService> _logger;
    private readonly IRegoleCategorizzazioneService _regole;

    public ImportExcelService(ContiInTascaDbContext db, IntesaA19Parser intesa, IngA1Parser ing, UnicreditXlsParser unicredit,
        ILogger<ImportExcelService> logger, IRegoleCategorizzazioneService regole)
    {
        _db = db; _intesa = intesa; _ing = ing; _unicredit = unicredit; _logger = logger; _regole = regole;
    }

    public Task<RisultatoImportDto> ImportaAsync(int contoId, FormatoFileImport formato, Stream file, int? scopeUtenteId, CancellationToken ct = default)
        => EseguiAsync(contoId, formato, file, scopeUtenteId, soloValidazione: false, ct);

    public Task<RisultatoImportDto> ValidaAsync(int contoId, FormatoFileImport formato, Stream file, int? scopeUtenteId, CancellationToken ct = default)
        => EseguiAsync(contoId, formato, file, scopeUtenteId, soloValidazione: true, ct);

    /// <summary>
    /// Logica condivisa import/validazione. Con <paramref name="soloValidazione"/>=true NON scrive su
    /// DB: non crea categorie, non aggiunge movimenti, non aggiorna i saldi, non chiama SaveChanges.
    /// </summary>
    private async Task<RisultatoImportDto> EseguiAsync(int contoId, FormatoFileImport formato, Stream file, int? scopeUtenteId, bool soloValidazione, CancellationToken ct = default)
    {
        var conto = await _db.CntConti.AsNoTracking().FirstOrDefaultAsync(c => c.ContoID == contoId, ct)
            ?? throw new InvalidOperationException("Conto non trovato.");
        if (!await ScopeQueries.ContoVisibileAsync(_db, contoId, scopeUtenteId, ct))
            throw new InvalidOperationException("Conto non visibile all'utente corrente.");

        // Parse
        IExcelParser parser = formato switch
        {
            FormatoFileImport.IntesaSanpaolo_A19 => _intesa,
            FormatoFileImport.IngDirect_A1       => _ing,
            FormatoFileImport.Unicredit_XLS      => _unicredit,
            _ => throw new InvalidOperationException("Formato non supportato.")
        };
        RisultatoParse parse;
        try
        {
            parse = await parser.ParsaAsync(file, ct);
        }
        catch (Exception ex) when (ex is not InvalidOperationException && ex is not OperationCanceledException)
        {
            // Errore "tecnico" nel parsing del file (es. ClosedXML su .xlsx malformato): logga e
            // rilancia come InvalidOperationException con messaggio leggibile per la UI.
            _logger.LogError(ex, "Errore parsing file import: contoId={ContoId}, formato={Formato}, parser={Parser}",
                contoId, formato, parser.GetType().Name);
            throw new InvalidOperationException($"Impossibile leggere il file ({formato}): {ex.GetBaseException().Message}", ex);
        }
        var righe = parse.Righe;
        _logger.LogInformation("Parsing completato: contoId={ContoId}, formato={Formato}, righe={Righe}, saldoIniz={SaldoIniz}, saldoFin={SaldoFin}",
            contoId, formato, righe.Count, parse.SaldoIniziale, parse.SaldoFinale);

        // Verifica IBAN file vs conto (solo Intesa popola IbanFile in modo affidabile)
        var ibanCoda = righe.FirstOrDefault(r => !string.IsNullOrEmpty(r.IbanFile))?.IbanFile;
        if (!string.IsNullOrEmpty(ibanCoda) && !string.IsNullOrEmpty(conto.IBAN))
        {
            var ibanConto = new string(conto.IBAN.Where(char.IsLetterOrDigit).ToArray());
            if (!ibanConto.EndsWith(ibanCoda, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Il file appartiene a un conto diverso (coda IBAN file '{ibanCoda}' non corrisponde al conto).");
        }

        // Regole di categorizzazione = alias usati come PAROLE CHIAVE cercate DENTRO la descrizione
        // (match "contiene"), ordinate dalla più lunga (più specifica) alla più corta.
        // NIENTE auto-creazione di categorie dalla descrizione intera (era la causa della dispersione).
        var regoleOrdinate = await AliasCategorie.CaricaAsync(_db, ct);

        // Dettaglio: SOLO righe in errore (la UI mostra solo quelle). Restituire tutte le righe
        // inserite/duplicate gonfia il JSON di risposta e, su molti file, satura la memoria del client.
        var dettaglio = new List<RigaImportDto>();
        var nonMappati = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int inseriti = 0, duplicati = 0, errori = 0, nonCategorizzate = 0;
        decimal totale = 0;
        var nuovi = new List<CntMovimenti>();

        // Movimenti già in archivio per giorno, importo e causale. La causale da sola non basta: ING scrive
        // «Pagamento carta» per tutto, e due spese da 10 € nello stesso giorno sembrerebbero la stessa.
        var archivio = _db.CntMovimenti.AsNoTracking().Where(m => m.ContoID == contoId)
            .GroupBy(m => Chiave(m.DataMovimento, m.Importo, m.Movimento)).ToDictionary(g => g.Key, g => g.ToList());
        // Copie con le stesse note: vanno riservate alle righe del file che combaciano davvero.
        var esatte = righe.Where(r => string.IsNullOrEmpty(r.Errore))
            .GroupBy(r => (Chiave(r.DataMovimento, r.Importo, Tronca(r.Causale, 100)), TestoBancario.Squash(r.Note))).ToDictionary(g => g.Key, g => g.Count());

        var perImporto = archivio.Values.SelectMany(l => l).ToLookup(m => m.Importo);
        var usati = new HashSet<int>();
        var possibili = new List<PossibileDoppioneDto>();

        foreach (var r in righe)
        {
            ct.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(r.Errore))
            {
                errori++;
                dettaglio.Add(new RigaImportDto(r.RigaFile, r.DataMovimento, r.DataContabile, r.Importo, r.Causale, r.Categoria, r.Note, false, false, r.Errore));
                continue;
            }

            // Categoria via match "contiene" (longest-first). Se nessuna regola → resta non categorizzata
            // e il merchant estratto viene proposto all'utente per creare la regola.
            int? categoriaId = AliasCategorie.Risolvi($"{r.Causale} {r.Note} {r.Categoria}", regoleOrdinate);
            if (categoriaId is null)
            {
                var merchant = EstraiMerchant(r);
                if (!string.IsNullOrWhiteSpace(merchant))
                    nonMappati[merchant] = nonMappati.GetValueOrDefault(merchant) + 1;
            }

            // Già presente? Si abbina una copia dell'archivio per volta: vedi TrovaCopia.
            var causale = Tronca(r.Causale, 100);
            var esiste = TrovaCopia(archivio, esatte, usati, r, causale) || TrovaCopiaAltroTesto(perImporto, esatte, usati, possibili, r, causale);
            if (esiste)
            {
                duplicati++;   // conteggio soltanto (non aggiunto al dettaglio)
                continue;
            }

            if (!soloValidazione)
            {
                nuovi.Add(new CntMovimenti
                {
                    Movimento     = causale,
                    DataMovimento = r.DataMovimento,
                    DataContabile = r.DataContabile,
                    Importo       = r.Importo,
                    TipoMovimentoID = TipoMovimentoSpesa,
                    CategoriaID   = categoriaId,
                    ContoID       = contoId,
                    Note          = r.Note,
                    Origine       = 2
                });
            }
            inseriti++; totale += r.Importo;   // conteggio soltanto (non aggiunto al dettaglio)
            if (categoriaId is null) nonCategorizzate++;
        }

        // ── Acquisizione automatica saldi (ING: iniziale+finale, UniCredit: finale) ──────────
        // Data iniziale = prima data presente nel file; data finale = ultima data presente.
        // Si usa la Data Contabile delle righe valide (coerente col periodo dichiarato dal file).
        decimal? saldoIniz = null, saldoFin = null;
        DateTime? dataIniz = null, dataFin = null;
        var dateValide = righe.Where(r => string.IsNullOrEmpty(r.Errore))
                              .Select(r => r.DataContabile.Date)
                              .ToList();
        if (dateValide.Count > 0)
        {
            if (parse.SaldoIniziale is { } si)
            {
                dataIniz = dateValide.Min();
                saldoIniz = si;
                if (!soloValidazione) await UpsertSaldoAutoAsync(contoId, dataIniz.Value, si, ct);
            }
            if (parse.SaldoFinale is { } sf)
            {
                dataFin = dateValide.Max();
                saldoFin = sf;
                if (!soloValidazione) await UpsertSaldoAutoAsync(contoId, dataFin.Value, sf, ct);
            }
        }

        if (!soloValidazione)
        {
            _db.CntMovimenti.AddRange(nuovi);
            await _db.SaveChangesAsync(ct);
            // Applica le regole (es. bonifici/giroconti fra conti propri) al periodo dei movimenti appena importati.
            try
            {
                if (nuovi.Count > 0)
                    await _regole.ApplicaAiMovimentiAsync(scopeUtenteId, nuovi.Select(m => m.MovimentoID).ToList(), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // L'import è già salvato: scarta le modifiche a metà delle regole, così nulla le salva per errore.
                _db.Annulla();
                _logger.LogWarning(ex, "Applicazione regole categorizzazione dopo import non riuscita.");
            }
        }

        var merchantNonMappati = nonMappati
            .OrderByDescending(kv => kv.Value)
            .Take(50)
            .Select(kv => new MerchantNonMappatoDto(kv.Key, kv.Value))
            .ToList();

        return new RisultatoImportDto(contoId, conto.Conto, formato, righe.Count, inseriti, duplicati, errori, totale, dettaglio,
            saldoIniz, dataIniz, saldoFin, dataFin, nonCategorizzate, merchantNonMappati, parse.RigheInAttesa, possibili);
    }

    // ── Categorizzazione ────────────────────────────────────────────────────────

    private static readonly Regex _rxPrefissoImporto =
        new(@"^.*?\bDI\s+EUR\b\s*[\d.,]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _rxData =
        new(@"\bDEL\b\s*\d{1,2}/\d{1,2}/\d{2,4}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _rxCarta =
        new(@"\bCARTA\b\s*\*?\s*\d*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _rxRumore =
        new(@"\b(PAGAMENTO|POS|GOOGLE\s*PAY|APPLE\s*PAY|SAMSUNG\s*PAY|MASTERCARD|MAESTRO|VISA|V\s*PAY|NFC|CONTACTLESS|OPERAZIONE|ADDEBITO|ACQUISTO|ORE\s*\d{1,2}[:.]?\d{0,2})\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _rxSpazi = new(@"\s{2,}", RegexOptions.Compiled);

    /// <summary>
    /// Estrae un nome "merchant" leggibile dalla descrizione (es. "EUROSPIN CARPEGNA ROMA"), togliendo
    /// il boilerplate dei pagamenti carta. Usato per proporre all'utente la regola di categoria.
    /// Per ING la Categoria del parser ("presso X") è già il merchant: si usa quella.
    /// </summary>
    private static string EstraiMerchant(RigaImportRaw r)
    {
        var s = !string.IsNullOrWhiteSpace(r.Categoria) ? r.Categoria!
              : (r.Causale ?? "");
        s = s.Trim();
        if (s.Length == 0) return "";

        var up = s.ToUpperInvariant();
        up = _rxPrefissoImporto.Replace(up, " ");   // togli "...DI EUR 48,90"
        up = _rxData.Replace(up, " ");
        up = _rxCarta.Replace(up, " ");
        up = _rxRumore.Replace(up, " ");
        up = _rxSpazi.Replace(up, " ").Trim();
        if (up.Length == 0) up = s.ToUpperInvariant().Trim();
        return up.Length > 60 ? up[..60].Trim() : up;
    }

    /// <summary>Saldo auto-acquisito dal file (Origine=Import): stesso valore per contabile e disponibile.</summary>
    private Task UpsertSaldoAutoAsync(int contoId, DateTime data, decimal saldo, CancellationToken ct)
        => SaldiAutomatici.UpsertAsync(_db, contoId, data, saldo, saldo, ct);

    public async Task<IReadOnlyList<InfoImportContoDto>> InfoContiAsync(int? scopeUtenteId, CancellationToken ct = default)
    {
        var contiVisibili = ScopeQueries.ContiVisibili(_db, scopeUtenteId)
            ?? _db.CntConti.AsNoTracking().Select(c => c.ContoID);

        var conti = await (from c in _db.CntConti.AsNoTracking()
                           where contiVisibili.Contains(c.ContoID) && c.DataFine == null
                           join b in _db.CntBanche on c.BancaID equals b.BancaID into bj
                           from b in bj.DefaultIfEmpty()
                           select new { c.ContoID, c.Conto, Banca = b != null ? b.Banca : null })
                          .ToListAsync(ct);

        var risultati = new List<InfoImportContoDto>(conti.Count);
        foreach (var conto in conti)
        {
            var info = await _db.CntMovimenti.AsNoTracking()
                .Where(m => m.ContoID == conto.ContoID)
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Min = g.Min(m => (DateTime?)m.DataMovimento),
                    Max = g.Max(m => (DateTime?)m.DataMovimento),
                    Num = g.Count()
                })
                .FirstOrDefaultAsync(ct);

            risultati.Add(new InfoImportContoDto(
                conto.ContoID, conto.Conto, conto.Banca,
                info?.Min, info?.Max, info?.Num ?? 0));
        }
        return risultati;
    }

    private static (DateTime, decimal, string) Chiave(DateTime d, decimal i, string causale) => (d.Date, i, causale.Trim().ToUpperInvariant());

    /// <summary>
    /// Cerca (e consuma) una copia già in archivio: prima con le stesse note, poi, solo fra i dati arrivati dal server
    /// o senza note, una copia dal testo diverso che nessun'altra riga del file rivendica.
    /// </summary>
    private static bool TrovaCopia(Dictionary<(DateTime, decimal, string), List<CntMovimenti>> archivio,
        Dictionary<((DateTime, decimal, string), string), int> esatte, HashSet<int> usati, RigaImportRaw r, string causale)
    {
        var k = Chiave(r.DataMovimento, r.Importo, causale);
        if (!archivio.TryGetValue(k, out var tutte)) return false;
        var copie = tutte.Where(m => !usati.Contains(m.MovimentoID)).ToList();
        var note = TestoBancario.Squash(r.Note);
        var trovata = copie.FirstOrDefault(m => TestoBancario.Squash(m.Note) == note)
                      ?? copie.FirstOrDefault(m => (m.Origine == 0 || string.IsNullOrWhiteSpace(m.Note)) && !esatte.ContainsKey((k, TestoBancario.Squash(m.Note))));
        return trovata is not null && usati.Add(trovata.MovimentoID);
    }

    /// <summary>
    /// ING descrive lo stesso movimento in modo diverso a seconda del file scaricato (e chi l'ha scritto a mano, in un altro ancora).
    /// Si considera la stessa spesa solo con stesso giorno, stesso importo e almeno una parola della controparte in comune;
    /// se combaciano solo giorno e importo si importa, ma lo si segnala.
    /// </summary>
    private static bool TrovaCopiaAltroTesto(ILookup<decimal, CntMovimenti> perImporto,
        Dictionary<((DateTime, decimal, string), string), int> esatte, HashSet<int> usati, List<PossibileDoppioneDto> possibili, RigaImportRaw r, string causale)
    {
        if (!r.TestoVariabile) return false;
        var candidati = perImporto[r.Importo].Where(m => !usati.Contains(m.MovimentoID)
            && (m.DataMovimento.Date == r.DataMovimento.Date || m.DataContabile.Date == r.DataContabile.Date)
            && !string.Equals(m.Movimento.Trim(), causale.Trim(), StringComparison.OrdinalIgnoreCase)
            && !esatte.ContainsKey((Chiave(m.DataMovimento, m.Importo, m.Movimento), TestoBancario.Squash(m.Note)))).ToList();
        if (candidati.Count == 0) return false;

        var parole = ParoleControparte(r.Categoria);
        var prelievo = Prelievo($"{r.Causale} {r.Note}");
        var migliore = candidati
            .Select(m => (m, Punti: prelievo && Prelievo($"{m.Movimento} {m.Note}") ? 1
                : TestoBancario.Tokenizza($"{m.Movimento} {m.Note}").Distinct().Count(parole.Contains)))
            .MaxBy(x => x.Punti);
        if (migliore.Punti > 0) return usati.Add(migliore.m.MovimentoID);

        possibili.Add(new(r.DataMovimento, r.Importo, r.Categoria ?? causale, migliore.m.Movimento));
        return false;
    }

    private static bool Prelievo(string s) => s.Contains("PRELIEVO", StringComparison.OrdinalIgnoreCase) || s.Contains("PRELEVAMENTO", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parole che identificano la controparte. L'ultima è di solito la città, comune a negozi diversi: si scarta.</summary>
    private static HashSet<string> ParoleControparte(string? controparte)
    {
        var p = TestoBancario.Tokenizza(controparte).Where(t => t.Length > 0).ToList();
        if (p.Count > 1) p.RemoveAt(p.Count - 1);
        return p.Where(t => t.Length >= 3 && t != "ROMA" && t != "VIA" && TestoBancario.Significativo(t, ammettiCifre: false)).ToHashSet();
    }

    private static string Tronca(string s, int max) => s.Length > max ? s[..max] : s;
}
