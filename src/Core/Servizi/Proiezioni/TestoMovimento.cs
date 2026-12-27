using ContiInTasca.Service.Common;

namespace ContiInTasca.Service.Proiezioni;

/// <summary>
/// Normalizzazione dei testi bancari per riconoscere le occorrenze di una spesa ricorrente:
/// maiuscolo, solo lettere/cifre, token "boilerplate" e token con cifre rimossi
/// (primitive condivise in <see cref="TestoBancario"/>).
/// </summary>
public static class TestoMovimento
{
    /// <summary>Token significativi di un testo, nell'ordine.</summary>
    public static IEnumerable<string> Token(string? s) =>
        TestoBancario.Tokenizza(s).Where(t => TestoBancario.Significativo(t, ammettiCifre: false));

    /// <summary>Testo normalizzato (token significativi separati da spazio) — base del confronto "contiene".</summary>
    public static string Normalizza(string? s) => string.Join(' ', Token(s));

    /// <summary>Testo completo di un movimento normalizzato (causale + note + descrizione).</summary>
    public static string NormalizzaMovimento(string causale, string? note, string? descrizione) =>
        Normalizza($"{causale} {note} {descrizione}");

    /// <summary>
    /// Chiave "merchant" del movimento: primi 2 token significativi della descrizione utente,
    /// altrimenti delle note, altrimenti della causale.
    /// </summary>
    public static string Chiave(string causale, string? note, string? descrizione)
    {
        foreach (var s in new[] { descrizione, note, causale })
        {
            var t = Token(s).Take(2).ToList();
            if (t.Count > 0) return string.Join(' ', t);
        }
        return string.Empty;
    }

    /// <summary>True se il testo normalizzato contiene la parola chiave (anch'essa normalizzata).</summary>
    public static bool Contiene(string testoNormalizzato, string? parolaChiave)
    {
        var k = Normalizza(parolaChiave);
        return k.Length > 0 && (" " + testoNormalizzato + " ").Contains(" " + k + " ", StringComparison.Ordinal);
    }
}
