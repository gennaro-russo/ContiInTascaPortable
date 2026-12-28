using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ContiInTasca.App.Services;
using ContiInTasca.Archivio;
using Windows.Security.Credentials.UI;

namespace ContiInTasca.Windows;

/// <summary>Protezione dati di Windows (DPAPI): la chiave si apre solo con questo utente su questo PC.</summary>
public sealed class ProtettoreWindows : IProtettoreChiave
{
    private static readonly byte[] Contesto = Encoding.UTF8.GetBytes("ContiInTasca Portable");
    public byte[] Proteggi(byte[] chiave) => ProtectedData.Protect(chiave, Contesto, DataProtectionScope.CurrentUser);
    public byte[] Apri(byte[] protetta) => ProtectedData.Unprotect(protetta, Contesto, DataProtectionScope.CurrentUser);
}

public sealed class Piattaforma : IPiattaforma
{
    private static readonly string FilePreferenze = Path.Combine(Program.Cartella, "preferenze.json");
    private readonly object _blocco = new();
    private readonly Dictionary<string, string> _pref = CaricaPreferenze();
    private readonly Lazy<bool> _hello = new(() =>
    {
        try { return Task.Run(async () => await UserConsentVerifier.CheckAvailabilityAsync()).GetAwaiter().GetResult() == UserConsentVerifierAvailability.Available; }
        catch (Exception ex) { CrashLogger.Scrivi("Hello", ex); return false; }
    });

    public string Versione { get { var v = typeof(Piattaforma).Assembly.GetName().Version!; return $"{v.Major}.{v.Minor}.{v.Build} ({v.Revision}) per Windows"; } }
    public bool Computer => true;

    private static Dictionary<string, string> CaricaPreferenze()
    {
        try { return File.Exists(FilePreferenze) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePreferenze)) ?? [] : []; }
        catch (Exception ex) when (ex is JsonException or IOException) { CrashLogger.Scrivi("Preferenze", ex); return []; }
    }

    public string? Leggi(string k) { lock (_blocco) return _pref.GetValueOrDefault(k); }
    public void Scrivi(string k, string v)
    {
        lock (_blocco)
        {
            _pref[k] = v;
            File.WriteAllText(FilePreferenze + ".tmp", JsonSerializer.Serialize(_pref));
            File.Move(FilePreferenze + ".tmp", FilePreferenze, true);
        }
    }

    private static Task<R> SuFinestra<R>(Func<Finestra, R> op)
    {
        var f = Finestra.Attuale!; var t = new TaskCompletionSource<R>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Fuori dal messaggio di WebView2 in corso: una finestra di dialogo aperta lì dentro bloccherebbe la pagina.
        f.BeginInvoke(() => { try { t.SetResult(op(f)); } catch (Exception ex) { t.SetException(ex); } });
        return t.Task;
    }

    private static string Filtro(string nome) => Path.GetExtension(nome).ToLowerInvariant() switch
    { ".cit" => "File di ContiInTasca (*.cit)|*.cit", ".xlsx" => "Excel (*.xlsx)|*.xlsx", ".txt" => "Testo (*.txt)|*.txt", _ => "Tutti i file (*.*)|*.*" };

    public async Task<bool> CondividiAsync(string nome, byte[] dati, string titolo)
    {
        var dove = await SuFinestra(f =>
        {
            using var d = new SaveFileDialog { FileName = nome, Title = titolo, Filter = Filtro(nome) };
            return d.ShowDialog(f) == DialogResult.OK ? d.FileName : null;
        });
        if (dove is null) return false;
        await ScriviSincroAsync(dove, dati);
        return true;
    }

    public void PulisciTemporanei() { }

    // ── File di sincronizzazione: una normale cartella (OneDrive, Google Drive per computer, rete di casa). ──
#if AUTOPROVA
    public Task<FileSincro?> ScegliSincroAsync(bool nuovo, string nomeProposto) => Task.FromResult<FileSincro?>(new(Environment.GetEnvironmentVariable("CIT_PROVA_FILE")!, "prova.cit"));
#else
    public Task<FileSincro?> ScegliSincroAsync(bool nuovo, string nomeProposto) => SuFinestra<FileSincro?>(f =>
    {
        using var d = new FolderBrowserDialog { Description = "Scegli la cartella di OneDrive o Drive per ContiInTasca", UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } od && Directory.Exists(od)) d.InitialDirectory = od;
        return d.ShowDialog(f) == DialogResult.OK ? new FileSincro(Path.Combine(d.SelectedPath, nomeProposto), d.SelectedPath) : null;
    });
#endif

    public string CartellaCopie(string id) => Path.Combine(Path.GetDirectoryName(id)!, "Copie automatiche");

    public Task<byte[]> LeggiSincroAsync(string id) => SuFile(() =>
    {
        // Se il file non c'è ma la cartella sì, è nuovo. Se manca la cartella (disco o cloud scollegato) è un errore.
        if (File.Exists(id)) return File.ReadAllBytes(id);
        return Directory.Exists(Path.GetDirectoryName(id)) ? [] : throw new DirectoryNotFoundException();
    });

    public Task ScriviSincroAsync(string id, byte[] dati) => SuFile(() =>
    {
        // Prima un file .tmp (OneDrive li ignora), poi la sostituzione: il cloud non vede mai un file a metà.
        var tmp = id + ".tmp";
        try { File.WriteAllBytes(tmp, dati); File.Move(tmp, id, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
        return true;
    });

    private static Task<R> SuFile<R>(Func<R> op) => Task.Run(async () =>
    {
        for (int prova = 0; ; prova++)
        {
            try { return op(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // OneDrive e l'antivirus tengono occupato il file per qualche istante.
                if (prova < 4 && ex is not DirectoryNotFoundException) { await Task.Delay(400 * (prova + 1)); continue; }
                throw new InvalidOperationException("Non riesco a usare il file: controlla che la cartella esista e che OneDrive o Drive siano attivi.", ex);
            }
        }
    });

    // ── Blocco: Windows Hello (PIN, volto, impronta) ──
    public bool BloccoDisponibile => _hello.Value;
    public async Task<bool> AutenticaAsync(string motivo)
    {
        try
        {
            var richiesta = await SuFinestra(f => UserConsentVerifierInterop.RequestVerificationForWindowAsync(f.Handle, motivo));
            return await richiesta == UserConsentVerificationResult.Verified;
        }
        catch (Exception ex) { CrashLogger.Scrivi("Autentica", ex); return false; }
    }

    public bool PuoAggiornare => true;
    public string CartellaAggiornamenti => Path.Combine(Program.Cartella, "aggiornamento");
    public Task InstallaAsync(string zip) => Aggiornatore.InstallaAsync(zip);
}
