using System.Globalization;
using ContiInTasca.App.Services;
using ContiInTasca.Archivio;
using ContiInTasca.Model.Entities;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("it-IT");
var b = WebApplication.CreateBuilder(args);
b.Services.AddRazorComponents().AddInteractiveServerComponents().AddHubOptions(o => o.MaximumReceiveMessageSize = 40_000_000);
var cart = Path.Combine(Path.GetTempPath(), "cit-anteprima"); if (Directory.Exists(cart)) Directory.Delete(cart, true);
var custode = new CustodeArchivio(cart, new Finto());
if (!args.Contains("--vuoto")) await custode.SostituisciAsync(DatiFinti.Crea);
b.Services.AddSingleton(custode).AddSingleton<IProtettoreChiave, Finto>().AddSingleton<IPiattaforma>(new PiattaformaFinta(args.Contains("--pc"))).AddSingleton(new BuildInstallata(1));
b.Services.AddContiInTasca();
var app = b.Build();
app.UseAntiforgery(); app.MapStaticAssets();
app.MapRazorComponents<Preview.App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(typeof(ContiInTasca.App.Components.Routes).Assembly);
app.Run();

sealed class Finto : IProtettoreChiave { public byte[] Proteggi(byte[] c) => c; public byte[] Apri(byte[] c) => c; }
sealed class PiattaformaFinta(bool pc) : IPiattaforma
{
    private readonly Dictionary<string, string> _p = new();
    public string Versione => "1.0.0 (anteprima)";
    public string? Leggi(string k) => _p.GetValueOrDefault(k);
    public void Scrivi(string k, string v) => _p[k] = v;
    public bool Computer => pc;
    public Task<FileSincro?> ScegliSincroAsync(bool nuovo, string n) => Task.FromResult<FileSincro?>(new("/tmp/cit-sincro.cit", n));
    public Task<byte[]> LeggiSincroAsync(string id) => Task.FromResult(File.Exists(id) ? File.ReadAllBytes(id) : []);
    public string CartellaCopie(string id) => "/tmp/cit-copie";
    public Task ScriviSincroAsync(string id, byte[] d) { File.WriteAllBytes(id, d); return Task.CompletedTask; }
    public Task<bool> CondividiAsync(string n, byte[] d, string t) { Directory.CreateDirectory("/tmp/cit-condivisi"); File.WriteAllBytes("/tmp/cit-condivisi/" + n, d); return Task.FromResult(true); }
    public void PulisciTemporanei() { }
    public bool BloccoDisponibile => true;
    public Task<bool> AutenticaAsync(string m) => Task.FromResult(true);
    public bool PuoAggiornare => true;
    public Task InstallaAsync(string a) => Task.CompletedTask;
    public string CartellaAggiornamenti => "/tmp/cit-agg";
}

static class DatiFinti
{
    public static ArchivioDati Crea()
    {
        var a = ArchivioDati.Nuovo(); var db = new ContiInTascaDbContext(a); var r = new Random(7);
        db.CntConti.AddRange([ new() { ContoID = 1, Conto = "Conto famiglia", ContoTipologiaID = 1, BancaID = 2, Valuta = "EUR", IBAN = "IT60X0542811101000000123456", DataInizio = new(2020, 1, 1) },
            new() { ContoID = 2, Conto = "Conto stipendio", ContoTipologiaID = 1, BancaID = 1, Valuta = "EUR", DataInizio = new(2020, 1, 1) },
            new() { ContoID = 3, Conto = "Contanti", ContoTipologiaID = 2, Valuta = "EUR", DataInizio = new(2020, 1, 1) } ]);
        if (Environment.GetCommandLineArgs().Contains("--tanti")) for (int k = 4; k <= 7; k++) db.CntConti.Add(new() { ContoID = k, Conto = new[] { "Carta prepagata", "Libretto di Cristoforo", "Fondo vacanze", "Conto deposito" }[k - 4], ContoTipologiaID = 1, Valuta = "EUR", DataInizio = new(2020, 1, 1) });
        int Cat(string n) => a.Categorie.Vive().First(c => c.Categoria == n).CategoriaID;
        var oggi = DateTime.Today;
        void M(DateTime d, decimal i, string causale, string? note, string? cat, int conto = 1)
        { if (d <= oggi) db.CntMovimenti.Add(new() { Movimento = causale, Note = note, Importo = i, DataMovimento = d, DataContabile = d, ContoID = conto, TipoMovimentoID = 1, Origine = 2, CategoriaID = cat is null ? null : Cat(cat) }); }
        for (int k = 13; k >= 0; k--)
        {
            var m = new DateTime(oggi.Year, oggi.Month, 1).AddMonths(-k);
            M(m.AddDays(26), 2150, "Stipendio", "Accredito emolumenti", "Stipendio", 2);
            M(m.AddDays(4), -742.30m, "Rata mutuo", null, "Mutuo", 2);
            M(m.AddDays(9), -12.99m, "Pagamento carta", "presso NETFLIX.COM", "Netflix");
            M(m.AddDays(14), -Math.Round(60m + r.Next(60), 2), "Addebito diretto", "CREDITORE: ENEL ENERGIA", "Enel");
            for (int s = 0; s < 6; s++) M(m.AddDays(r.Next(28)), -Math.Round(25m + (decimal)r.NextDouble() * 90, 2), "Pagamento POS", $"Operazione presso {(s % 2 == 0 ? "EUROSPIN" : "CONAD")} ROMA", s % 2 == 0 ? "Eurospin" : "Conad");
            M(m.AddDays(r.Next(28)), -Math.Round(45m + r.Next(20), 2), "Pagamento POS", "presso ENI STATION 5521", "Eni");
            M(m.AddDays(r.Next(28)), -Math.Round(20m + r.Next(50), 2), "Pagamento POS", "presso PIZZERIA DA GIGI ROMA", null);
            M(m.AddDays(r.Next(28)), -20, "Mercato", null, "Spesa", 3);
        }
        db.CntTag.Add(new() { TagID = 1, Tag = "Vacanze", Colore = "#1E88E5", Visibilita = 2, UtenteID = 1 });
        db.SaveChangesAsync().Wait();
        foreach (var x in a.Movimenti.Vive().Where(x => x.Note?.Contains("PIZZERIA") == true).Take(5)) db.CntMovimentiTag.Add(new() { MovimentoID = x.MovimentoID, TagID = 1 });
        db.SaveChangesAsync().Wait();
        return a;
    }
}
