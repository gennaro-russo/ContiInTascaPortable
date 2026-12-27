#if AUTOPROVA
using System.Diagnostics;
using ContiInTasca.App.Services;
using ContiInTasca.App.Services.Api;
using ContiInTasca.Archivio;
using ContiInTasca.Shared.ImportExcel;

namespace ContiInTasca.Android;

/// <summary>Solo per l'emulatore: prova dentro Android le parti che non passano dalla WebView. Mai nell'APK distribuito.</summary>
public static class Autoprova
{
    private static void Log(string s) => global::Android.Util.Log.Info("AUTOPROVA", s);

    public static async Task EseguiAsync()
    {
        async Task Passo(string nome, Func<Task<string>> f)
        {
            var sw = Stopwatch.StartNew();
            try { Log($"OK {nome}: {await f()} [{sw.ElapsedMilliseconds} ms]"); }
            catch (Exception e) { Log($"ERRORE {nome}: {e}"); }
        }
        var cart = Path.Combine(FileSystem.CacheDirectory, "autoprova"); if (Directory.Exists(cart)) Directory.Delete(cart, true);
        var p = new Piattaforma(); CustodeArchivio c = new(cart, new ProtettoreKeystore()); var g = new GestoreFile(c, p); int conto = 0;
        byte[] file = [], xlsx = [];
        await Passo("versione", () => Task.FromResult($"{p.Versione}, blocco disponibile={p.BloccoDisponibile}"));
        await Passo("keystore", () => { var k = new ProtettoreKeystore(); byte[] a = [1, 2, 3]; return Task.FromResult(k.Apri(k.Proteggi(a)).SequenceEqual(a) ? "andata e ritorno" : throw new Exception("diverso")); });
        await Passo("nuovo archivio", async () => { await g.NuovoAsync(); conto = (await new ContiApi(c).CreaAsync(new() { Conto = "ING", ContoTipologiaID = 1, BancaID = 2, IBAN = "IT60X0542811101000000123456", DataInizio = DateTime.Today }))!.Value; return "conto " + conto; });
        await Passo("spesa e riapertura", async () =>
        {
            var cat = (await new CategorieApi(c).ListaAsync("Spesa", false))[0].CategoriaID;
            await new MovimentiApi(c).InserisciSpesaAsync(new() { Movimento = "Caffè", ContoID = conto, CategoriaID = cat, Importo = -1.2m, DataMovimento = DateTime.Today });
            c = new(cart, new ProtettoreKeystore()); g = new(c, p); await c.CaricaAsync();
            return $"{c.Stato}, {(await new MovimentiApi(c).RicercaAsync(new()))[0].Movimento}, {1234.5m:N2}";
        });
        await Passo("esporta xlsx", async () => { xlsx = (await new MovimentiApi(c).ExportExcelAsync(new()))!; return xlsx.Length + " byte"; });
        await Passo("import ING (ClosedXML)", async () =>
        {
            await using var s = await FileSystem.OpenAppPackageFileAsync("ing.xlsx"); using var ms = new MemoryStream(); await s.CopyToAsync(ms);
            var r = await new ImportExcelApi(c).ImportaAsync(conto, FormatoFileImport.IngDirect_A1, new MemoryStream(ms.ToArray()), "x");
            return $"{r!.RigheInserite} inserite, saldo finale {r.SaldoFinale}";
        });
        await Passo("lettura UniCredit (ExcelDataReader)", async () => { var r = await new ContiInTasca.Service.ImportExcel.Parsers.UnicreditXlsParser().ParsaAsync(new MemoryStream(xlsx)); return r.Righe.Count + " righe"; });
        await Passo("backup con password", async () => { var b = await c.EseguiAsync(a => Task.FromResult(Cifratura.CifraFile(a.Fotografa(), "quattro parole a caso"))); file = b; return b.Length + " byte"; });
        await Passo("unione", async () => (await g.UnisciAsync(file, "quattro parole a caso")).ToString());
        await Passo("ripristino", async () => { await g.RipristinaAsync(file, "quattro parole a caso"); return (await new MovimentiApi(c).RicercaAsync(new())).Count + " movimenti"; });
        await Passo("analisi", async () => { await new DashboardApi(c).GetAsync(); await new AndamentoApi(c).GetAsync(DateTime.Today.AddYears(-1), DateTime.Today); var x = await new ProiezioniApi(c).ProiezioneAsync(new()); return x.Errore ?? "ok"; });
        Log("FINE");
    }
}
#endif
