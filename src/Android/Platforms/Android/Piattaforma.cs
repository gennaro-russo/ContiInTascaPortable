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
    public string? Leggi(string k) => Preferences.Default.Get<string?>(k, null);
    public void Scrivi(string k, string v) => Preferences.Default.Set(k, v);

    public async Task CondividiAsync(string nome, byte[] dati, string titolo)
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
