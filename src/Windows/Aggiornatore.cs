using System.Diagnostics;
using System.IO.Compression;
using ContiInTasca.Aggiornamento;
using ContiInTasca.App.Services;

namespace ContiInTasca.Windows;

/// <summary>
/// Sostituisce i file del programma con quelli dello zip (già verificato con l'impronta) e lo riavvia.
/// Un exe in esecuzione non si può sovrascrivere, ma si può rinominare.
/// </summary>
internal static class Aggiornatore
{
    private const string Exe = "ContiInTascaPortable.exe", Vecchio = ".vecchio";
    private static string Qui => AppContext.BaseDirectory;

    public static async Task InstallaAsync(string zip)
    {
        var nuovo = Path.Combine(Program.Cartella, "aggiornamento", "file");
        try
        {
            await Task.Run(() =>
            {
                if (Directory.Exists(nuovo)) Directory.Delete(nuovo, true);
                ZipFile.ExtractToDirectory(zip, nuovo);
                if (!File.Exists(Path.Combine(nuovo, Exe)) || !File.Exists(Path.Combine(nuovo, "wwwroot", "index.html")))
                    throw new AggiornamentoException("L'aggiornamento scaricato non è completo.");
                Sostituisci(nuovo, Qui);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLogger.Scrivi("Aggiorna", ex);
            throw new AggiornamentoException("Non riesco a scrivere nella cartella del programma. Spostala in una cartella tua, per esempio Documenti, e riprova.");
        }
        Process.Start(new ProcessStartInfo(Path.Combine(Qui, Exe), "--dopo-aggiornamento") { UseShellExecute = false, WorkingDirectory = Qui });
        Finestra.Attuale?.BeginInvoke(() => Finestra.Attuale.Close());
    }

    /// <summary>Se qualcosa va storto a metà, rimette i file di prima.</summary>
    internal static void Sostituisci(string da, string a)
    {
        var fatti = new List<string>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(da, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(a, Path.GetRelativePath(da, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (File.Exists(dest)) File.Move(dest, dest + Vecchio, true);
                fatti.Add(dest);
                File.Copy(f, dest);
            }
        }
        catch
        {
            foreach (var d in fatti)
            {
                if (File.Exists(d)) File.Delete(d);
                if (File.Exists(d + Vecchio)) File.Move(d + Vecchio, d);
            }
            throw;
        }
    }

    public static void Pulisci()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Qui, "*" + Vecchio, SearchOption.AllDirectories).ToList()) File.Delete(f);
            var agg = Path.Combine(Program.Cartella, "aggiornamento");
            if (Directory.Exists(agg)) Directory.Delete(agg, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* si riprova alla prossima apertura */ }
    }
}
