using MudBlazor;

namespace ContiInTasca.App.Services;

/// <summary>
/// Unico punto in cui sono definiti i colori. Identità «la tasca»: blu della C, arancione della moneta, lilla dello sfondo.
/// Le altre regole sono in wwwroot/css/app.css, che usa questi stessi valori come variabili.
/// </summary>
public static class Aspetto
{
    private static readonly string[] Testo = ["Onest", "Roboto", "Segoe UI", "sans-serif"], Titoli = ["Rethink Sans", "Onest", "sans-serif"];

    public static readonly MudTheme Tema = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#2A17C9", PrimaryContrastText = "#FFFFFF", Secondary = "#A34A00", AppbarBackground = "#DDD4FF", AppbarText = "#170C5E",
            Background = "#F6F4FF", Surface = "#FFFFFF", DrawerBackground = "#FFFFFF", DrawerText = "#170C5E", DrawerIcon = "#5C5490",
            Success = "#0B7A5E", Error = "#C2263F", Warning = "#8A4B00", Info = "#3A2BC4", TextPrimary = "#170C5E", TextSecondary = "#5C5490",
            ActionDefault = "#5C5490", TextDisabled = "#7C73A8", ActionDisabled = "#7C73A8", ActionDisabledBackground = "#E9E4F8", LinesDefault = "#E3DDFB", LinesInputs = "#A9A0D6", TableLines = "#E3DDFB", Divider = "#E3DDFB"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#B0A4FF", PrimaryContrastText = "#120A45", Secondary = "#FFA24D", AppbarBackground = "#251A70", AppbarText = "#FFFFFF",
            Background = "#0F0A33", Surface = "#1B1350", DrawerBackground = "#17104A", DrawerText = "#EFEBFF", DrawerIcon = "#B3A9E8",
            Success = "#5FD9B0", Error = "#FF9A9F", Warning = "#FFC267", Info = "#B0A4FF", TextPrimary = "#EFEBFF", TextSecondary = "#B3A9E8",
            ActionDefault = "#B3A9E8", TextDisabled = "#9489CC", ActionDisabled = "#9489CC", ActionDisabledBackground = "#2A2160", LinesDefault = "#332876", LinesInputs = "#6F63B8", TableLines = "#332876", Divider = "#332876"
        },
        LayoutProperties = new LayoutProperties { DefaultBorderRadius = "14px" },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = Testo, FontSize = ".95rem", LetterSpacing = "normal" },
            Body1 = new Body1Typography { FontFamily = Testo, FontSize = ".97rem", LetterSpacing = "normal" },
            Body2 = new Body2Typography { FontFamily = Testo, FontSize = ".9rem", LetterSpacing = "normal", LineHeight = "1.5" },
            Caption = new CaptionTypography { FontFamily = Testo, FontSize = ".8rem", LetterSpacing = "normal" },
            H4 = new H4Typography { FontFamily = Titoli, FontWeight = "700", FontSize = "1.7rem", LetterSpacing = "-.02em", LineHeight = "1.2" },
            H5 = new H5Typography { FontFamily = Titoli, FontWeight = "700", LetterSpacing = "-.02em" },
            H6 = new H6Typography { FontFamily = Titoli, FontWeight = "700", FontSize = "1.16rem", LetterSpacing = "-.01em", LineHeight = "1.35" },
            Button = new ButtonTypography { FontFamily = Testo, FontWeight = "600", FontSize = ".94rem", LetterSpacing = "normal", TextTransform = "none" }
        }
    };

    /// <summary>Colori dei grafici, distinguibili fra loro e leggibili su chiaro e su scuro. Il blu cambia col tema (app.css).</summary>
    public static readonly string[] Grafici =
        ["var(--cit-blu)", "#FF8A1F", "#14A38B", "#E5487F", "#F2B93B", "#3E9BE8", "#A98BFF", "#C2571A", "#7A86A8", "#8A4FD0"];
    public const string Entrate = "var(--cit-blu)", Uscite = "#FF8A1F";

    /// <summary>Tinte dei conti: lo stesso conto ha lo stesso numero nella tasca (classi c0–c7) e nei grafici.</summary>
    public const int TinteConti = 8;
    public static readonly string[] LineeConti =
        ["#FF8A1F", "#14A38B", "#7A86A8", "var(--cit-blu)", "#D9A514", "#3E9BE8", "#A9713F", "#E5487F"];

    /// <summary>Numero della tinta di un conto: la posizione in ordine di creazione, che non cambia con filtri e ordinamenti.</summary>
    public static int TintaConto(int contoId, IEnumerable<int> tutti) => tutti.Count(x => x < contoId) % TinteConti;

    /// <summary>Colore fisso per un nome (categoria): lo stesso in ogni elenco e a ogni apertura.</summary>
    public static string PerNome(string? nome)
    {
        if (string.IsNullOrEmpty(nome)) return "#7A86A8";
        uint h = 2166136261;
        foreach (var c in nome) h = (h ^ c) * 16777619;
        return Grafici[h % (uint)(Grafici.Length - 2)];
    }
}
