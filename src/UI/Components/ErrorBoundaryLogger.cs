using ContiInTasca.App.Services;
using Microsoft.AspNetCore.Components.Web;

namespace ContiInTasca.App.Components;

/// <summary>
/// ErrorBoundary che TRACCIA su file (CrashLogger) ogni eccezione non gestita di un componente
/// Blazor. Senza questo, un'eccezione nel ciclo di vita / negli event handler di una pagina
/// (es. rendering di un grafico troppo grande) terminava la schermata SENZA lasciare alcuna traccia
/// nei log, perché non passa né da AppDomain.UnhandledException né da NLog (lato API).
/// </summary>
public sealed class ErrorBoundaryLogger : ErrorBoundary
{
    protected override Task OnErrorAsync(Exception exception)
    {
        CrashLogger.Scrivi("Blazor.ErrorBoundary", exception);
        return base.OnErrorAsync(exception);
    }
}
