using Android.App;
using Android.Content;
using Android.Provider;
using Android.Security.Keystore;
using AndroidX.Biometric;
using AndroidX.Core.Content;
using AndroidX.Fragment.App;
using ContiInTasca.Aggiornamento;
using ContiInTasca.App.Services;
using ContiInTasca.Archivio;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace ContiInTasca.Android;

/// <summary>Chiave AES-256 creata dentro Android Keystore: non è leggibile nemmeno dall'app, e si perde disinstallando.</summary>
public sealed class ProtettoreKeystore : IProtettoreChiave
{
    private const string Alias = "contiintasca_archivio", Deposito = "AndroidKeyStore", Trasf = "AES/GCM/NoPadding";

    private static IKey? Esistente()
    {
        var ks = KeyStore.GetInstance(Deposito)!; ks.Load(null);
        return ks.GetKey(Alias, null);
    }

    private static IKey Crea()
    {
        var g = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Deposito)!;
        g.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!.SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!.SetKeySize(256)!.Build());
        return g.GenerateKey()!;
    }

    public byte[] Proteggi(byte[] chiave)
    {
        var c = Cipher.GetInstance(Trasf)!; c.Init(CipherMode.EncryptMode, Esistente() ?? Crea());
        var iv = c.GetIV()!; var ct = c.DoFinal(chiave)!;
        return [(byte)iv.Length, .. iv, .. ct];
    }

    public byte[] Apri(byte[] p)
    {
        // Se la chiave non c'è più non se ne crea una nuova: l'archivio va dichiarato illeggibile.
        var k = Esistente() ?? throw new InvalidOperationException("Chiave del telefono non trovata.");
        int n = p[0]; var c = Cipher.GetInstance(Trasf)!;
        c.Init(CipherMode.DecryptMode, k, new GCMParameterSpec(128, p, 1, n));
        return c.DoFinal(p, 1 + n, p.Length - 1 - n)!;
    }
}

public sealed class Piattaforma : IPiattaforma
{
    public const string Autorita = "com.gennaro.contiintasca.portable.file";
    private const int Ammessi = BiometricManager.Authenticators.BiometricWeak | BiometricManager.Authenticators.DeviceCredential;
    private static Context Ctx => global::Android.App.Application.Context;
    private static string Condivisi => Path.Combine(Ctx.CacheDir!.AbsolutePath, "condivisi");

    public string Versione => $"{AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";
    public bool Computer => false;
    public string? Leggi(string k) => Preferences.Default.Get<string?>(k, null);
    public void Scrivi(string k, string v) => Preferences.Default.Set(k, v);

    // ── File di sincronizzazione: selettore di Android, con permesso che resta dopo il riavvio. Nessun accesso a Google o Microsoft. ──
    private const int RichiestaFile = 7301;
    private static TaskCompletionSource<global::Android.Net.Uri?>? _scelta;

    public async Task<FileSincro?> ScegliSincroAsync(bool nuovo, string nomeProposto)
    {
        _scelta?.TrySetResult(null);
        var t = _scelta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var i = new Intent(nuovo ? Intent.ActionCreateDocument : Intent.ActionOpenDocument);
            i.AddCategory(Intent.CategoryOpenable); i.SetType(nuovo ? "application/octet-stream" : "*/*");
            if (nuovo) i.PutExtra(Intent.ExtraTitle, nomeProposto);
            i.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
            Platform.CurrentActivity!.StartActivityForResult(i, RichiestaFile);
        });
        if (await t.Task is not { } uri) return null;
        try { Ctx.ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission); }
        catch (Java.Lang.SecurityException) { throw new InvalidOperationException("Questa cartella non permette all'app di aggiornare il file. Scegline un'altra, per esempio Drive o OneDrive."); }
        var nome = "file";
        const string flags = "flags";   // DocumentsContract.Document.COLUMN_FLAGS
        using (var c = Ctx.ContentResolver!.Query(uri, [IOpenableColumns.DisplayName, flags], null, null, null))
            if (c is not null && c.MoveToFirst())
            {
                if (c.GetColumnIndex(IOpenableColumns.DisplayName) is >= 0 and var n) nome = c.GetString(n) ?? nome;
                // Meglio saperlo subito che scoprire più tardi che le modifiche non partono.
                if (c.GetColumnIndex(flags) is >= 0 and var i && !c.IsNull(i) && (c.GetInt(i) & (int)global::Android.Provider.DocumentContractFlags.SupportsWrite) == 0)
                    throw new InvalidOperationException("L'app del cloud concede questo file in sola lettura, quindi non può essere sincronizzato da qui.");
            }
        return new(uri.ToString()!, nome);
    }

    public string CartellaCopie(string id) => Path.Combine(FileSystem.AppDataDirectory, "copie");

    internal static bool Risultato(int richiesta, Result esito, Intent? dati)
    {
        if (richiesta != RichiestaFile) return false;
        _scelta?.TrySetResult(esito == Result.Ok ? dati?.Data : null);
        return true;
    }

    public Task<byte[]> LeggiSincroAsync(string id) => SuFile(() =>
    {
        using var s = Ctx.ContentResolver!.OpenInputStream(global::Android.Net.Uri.Parse(id)!) ?? throw new IOException();
        using var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
    });

    public Task ScriviSincroAsync(string id, byte[] dati) => SuFile(() =>
    {
        // «wt» svuota il file prima di scrivere: senza, un file più corto lascerebbe in coda i byte vecchi.
        using var s = Ctx.ContentResolver!.OpenOutputStream(global::Android.Net.Uri.Parse(id)!, "wt") ?? throw new IOException();
        s.Write(dati, 0, dati.Length); s.Flush(); return true;
    });

    private static Task<R> SuFile<R>(Func<R> op) => Task.Run(() =>
    {
        try { return op(); }
        catch (Java.Lang.SecurityException) { throw new InvalidOperationException("Android non permette più di usare il file: ricollegalo."); }
        catch (Java.IO.FileNotFoundException) { throw new InvalidOperationException("Il file non è raggiungibile. Controlla la connessione, o se è stato spostato o cancellato."); }
        catch (Exception ex) when (ex is IOException or Java.IO.IOException or UnauthorizedAccessException or Java.Lang.IllegalStateException)
        { throw new InvalidOperationException("Non riesco a usare il file adesso. Controlla la connessione."); }
    });

    public async Task<bool> CondividiAsync(string nome, byte[] dati, string titolo)
    {
        PulisciTemporanei();
        Directory.CreateDirectory(Condivisi);
        var f = Path.Combine(Condivisi, nome);
        await File.WriteAllBytesAsync(f, dati);
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(Ctx, Autorita, new Java.IO.File(f))!;
            var i = new Intent(Intent.ActionSend);
            i.SetType(Path.GetExtension(nome) switch { ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".txt" => "text/plain", _ => "application/octet-stream" });
            i.PutExtra(Intent.ExtraStream, uri); i.PutExtra(Intent.ExtraSubject, nome);
            i.ClipData = ClipData.NewRawUri(nome, uri);
            i.AddFlags(ActivityFlags.GrantReadUriPermission);
            Platform.CurrentActivity!.StartActivity(Intent.CreateChooser(i, titolo));
        });
        return true;
    }

    public void PulisciTemporanei()
    {
        try { if (Directory.Exists(Condivisi)) foreach (var f in Directory.GetFiles(Condivisi)) if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalMinutes > 10) File.Delete(f); }
        catch { /* si riprova alla prossima apertura */ }
    }

    public bool BloccoDisponibile => BiometricManager.From(Ctx).CanAuthenticate(Ammessi) == BiometricManager.BiometricSuccess;

    public Task<bool> AutenticaAsync(string motivo)
    {
        var esito = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (Platform.CurrentActivity is not FragmentActivity a) { esito.TrySetResult(false); return; }
                var p = new BiometricPrompt(a, ContextCompat.GetMainExecutor(a)!, new Ascolto(esito));
                p.Authenticate(new BiometricPrompt.PromptInfo.Builder().SetTitle("ContiInTasca")!.SetSubtitle(motivo)!.SetAllowedAuthenticators(Ammessi)!.SetConfirmationRequired(false)!.Build()!);
            }
            catch (Exception ex) { CrashLogger.Scrivi("Autentica", ex); esito.TrySetResult(false); }
        });
        return esito.Task;
    }

    private sealed class Ascolto(TaskCompletionSource<bool> t) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult r) => t.TrySetResult(true);
        public override void OnAuthenticationError(int codice, Java.Lang.ICharSequence testo) => t.TrySetResult(false);
    }

    public bool PuoAggiornare => true;
    public string CartellaAggiornamenti => Path.Combine(Ctx.CacheDir!.AbsolutePath, "aggiornamento");

    public Task InstallaAsync(string apk) => MainThread.InvokeOnMainThreadAsync(() =>
    {
        var a = Platform.CurrentActivity!;
        if (!Ctx.PackageManager!.CanRequestPackageInstalls())
        {
            a.StartActivity(new Intent(Settings.ActionManageUnknownAppSources, global::Android.Net.Uri.Parse("package:" + Ctx.PackageName)));
            throw new AggiornamentoException("Consenti a ContiInTasca di installare gli aggiornamenti, poi torna qui e ripeti.");
        }
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(Ctx, Autorita, new Java.IO.File(apk))!;
        a.StartActivity(new Intent(Intent.ActionView).SetDataAndType(uri, "application/vnd.android.package-archive")!.AddFlags(ActivityFlags.GrantReadUriPermission));
    });
}
