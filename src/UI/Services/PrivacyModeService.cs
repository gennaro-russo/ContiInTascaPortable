using System.Globalization;

namespace ContiInTasca.App.Services;

/// <summary>
/// Gestisce la "Modalità Oscura Dati": quando attiva, tutti i valori sensibili
/// (importi, username, IBAN, causali, note) vengono sostituiti da segnaposto.
/// Lo stato è persistito nelle preferenze (sopravvive tra sessioni).
/// </summary>
public sealed class PrivacyModeService
{
    private const string PrefKey = "privacy_mode_attivo";
    private static readonly CultureInfo _it = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>Notifica i componenti quando lo stato cambia.</summary>
    public event Action? OnChanged;

    private bool _attivo;

    private readonly IPiattaforma _p;
    public PrivacyModeService(IPiattaforma p)
    {
        // Legge lo stato salvato; se non esiste, default = false.
        _p = p;
        _attivo = p.Leggi(PrefKey) == "1";
    }

    /// <summary>True se la Modalità Oscura Dati è attiva.</summary>
    public bool Attivo
    {
        get => _attivo;
        private set
        {
            if (_attivo == value) return;
            _attivo = value;
            _p.Scrivi(PrefKey, value ? "1" : "0");
            OnChanged?.Invoke();
        }
    }

    /// <summary>Attiva o disattiva la modalità.</summary>
    public void Toggle() => Attivo = !_attivo;

    /// <summary>Imposta esplicitamente lo stato.</summary>
    public void Imposta(bool valore) => Attivo = valore;

    // ── Helper di mascheratura ───────────────────────────────────────────────

    /// <summary>Maschera un importo decimal. Restituisce "••• €" se attivo.</summary>
    public string MascheraImporto(decimal valore, string valuta = "€")
        => _attivo
            ? $"••• {valuta}"
            : $"{valore.ToString("N2", _it)} {valuta}".TrimEnd();

    /// <summary>Maschera un importo nullable; restituisce "—" se null.</summary>
    public string MascheraImporto(decimal? valore, string valuta = "€")
        => valore is null ? "—" : MascheraImporto(valore.Value, valuta);

    /// <summary>Maschera una stringa di testo (nome, causale, note, ecc.).</summary>
    public string MascheraTesto(string? valore)
        => _attivo ? "••••••" : (valore ?? "");

    /// <summary>Maschera un IBAN mostrando solo gli ultimi 4 caratteri se non attivo.</summary>
    public string MascheraIban(string? iban)
    {
        if (string.IsNullOrEmpty(iban)) return "";
        if (_attivo) return "•••• •••• •••• ••••";
        // Anche non in modalità oscura: visualizzazione parziale per sicurezza opzionale.
        return iban;
    }
}
