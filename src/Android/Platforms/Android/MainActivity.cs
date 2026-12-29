using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Views;
using ContiInTasca.App.Services;

namespace ContiInTasca.Android;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask, WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
// «Condividi» da WhatsApp, Drive o dall'app della banca. Il contenuto si apre solo dopo lo sblocco.
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = ["application/octet-stream", "application/vnd.ms-excel", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"], Label = "ContiInTasca")]
public class MainActivity : MauiAppCompatActivity
{
    private const long Massimo = 60L * 1024 * 1024;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // Niente screenshot, registrazioni dello schermo o anteprima fra le app recenti.
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        IconeDiSistema(Resources?.Configuration);
        if (savedInstanceState is null) Ricevi(Intent);
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        IconeDiSistema(newConfig);
    }

    /// <summary>Barre lilla nel tema chiaro: ora e batteria devono essere scure. Nel tema scuro il contrario.</summary>
    private void IconeDiSistema(global::Android.Content.Res.Configuration? c)
    {
        if (Window is null || c is null) return;
        bool scuro = (c.UiMode & global::Android.Content.Res.UiMode.NightMask) == global::Android.Content.Res.UiMode.NightYes;
        var k = AndroidX.Core.View.WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (k is null) return;
        k.AppearanceLightStatusBars = !scuro; k.AppearanceLightNavigationBars = !scuro;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (!Piattaforma.Risultato(requestCode, resultCode, data)) base.OnActivityResult(requestCode, resultCode, data);
    }

    protected override void OnNewIntent(Intent? intent) { base.OnNewIntent(intent); Ricevi(intent); }

    private void Ricevi(Intent? i)
    {
        if (i?.Action != Intent.ActionSend) return;
#pragma warning disable CA1422, CS0618
        var uri = i.GetParcelableExtra(Intent.ExtraStream) as global::Android.Net.Uri;
#pragma warning restore CA1422, CS0618
        // Solo contenuti offerti da altre app: un percorso file:// potrebbe puntare ai file interni di questa.
        if (uri is null || uri.Scheme != "content" || uri.Authority == Piattaforma.Autorita) return;
        _ = Task.Run(() =>
        {
            try
            {
                var nome = "file";
                using (var c = ContentResolver!.Query(uri, [IOpenableColumns.DisplayName], null, null, null))
                    if (c is not null && c.MoveToFirst()) nome = Path.GetFileName(c.GetString(0) ?? "file");
                using var s = ContentResolver.OpenInputStream(uri);
                if (s is null) return;
                using var ms = new MemoryStream();
                var buf = new byte[81920]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { if (ms.Length + n > Massimo) return; ms.Write(buf, 0, n); }
                IPlatformApplication.Current?.Services.GetService<PostaInArrivo>()?.Metti(nome, ms.ToArray());
            }
            catch (Exception ex) { CrashLogger.Scrivi("Ricevi", ex); }
        });
    }
}
