using System.Text;

namespace ContiInTasca.App.Services;

/// <summary>
/// Registro degli errori, solo sul telefono. Scrive tipo di errore e punto del codice, MAI il testo
/// dell'eccezione o altri dati: potrebbero contenere causali, importi o nomi.
/// </summary>
public static class CrashLogger
{
    public static string? Cartella { get; set; }
    private static readonly object _blocco = new();
    private static string? Percorso => Cartella is null ? null : Path.Combine(Cartella, "errori.log");

    public static void Init(string cartella)
    {
        Cartella = cartella;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Scrivi("App", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Scrivi("Task", e.Exception); e.SetObserved(); };
    }

    public static void Scrivi(string sorgente, Exception? ex, string? _ = null)
    {
        if (Percorso is not { } f) return;
        var sb = new StringBuilder($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {sorgente}\n");
        for (var e = ex; e is not null; e = e.InnerException) sb.Append(e.GetType().FullName).Append('\n').Append(e.StackTrace).Append('\n');
        try
        {
            lock (_blocco)
            {
                if (File.Exists(f) && new FileInfo(f).Length > 300_000) File.Delete(f);
                File.AppendAllText(f, sb.ToString());
            }
        }
        catch { /* il registro non deve mai far cadere l'app */ }
    }

    public static string Leggi() => Percorso is { } f && File.Exists(f) ? File.ReadAllText(f) : "";
}
