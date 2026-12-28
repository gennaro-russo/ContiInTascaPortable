using Android.App;
using Android.App.Job;
using Android.Content;
using ContiInTasca.App.Services;

namespace ContiInTasca.Android;

/// <summary>
/// Uscendo dall'app Android può fermarla in qualsiasi momento. Questo lavoro garantisce che le ultime modifiche partano,
/// anche se il telefono è senza rete: in quel caso aspetta che torni.
/// </summary>
[Service(Name = "com.gennaro.contiintasca.portable.InvioInUscita", Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class InvioInUscita : JobService
{
    private const int Id = 7302;

    public static void Programma(Context c)
    {
        try
        {
            var j = new JobInfo.Builder(Id, new ComponentName(c, Java.Lang.Class.FromType(typeof(InvioInUscita))))
                .SetRequiredNetworkType(NetworkType.Any)!.SetBackoffCriteria(60_000, BackoffPolicy.Exponential)!.Build()!;
            ((JobScheduler)c.GetSystemService(JobSchedulerService)!).Schedule(j);
        }
        catch (Exception ex) { CrashLogger.Scrivi("Invio in uscita", ex); }
    }

    public override bool OnStartJob(JobParameters? p)
    {
        if (IPlatformApplication.Current?.Services.GetService<Sincronizzatore>() is not { } s) return false;
        _ = Task.Run(async () =>
        {
            var ok = true;
            try { ok = await s.InSecondoPianoAsync(); }
            catch (Exception ex) { CrashLogger.Scrivi("Invio in uscita", ex); }
            JobFinished(p, !ok);
        });
        return true;
    }

    /// <summary>Android ha interrotto il lavoro: si riprova più tardi.</summary>
    public override bool OnStopJob(JobParameters? p) => true;
}
