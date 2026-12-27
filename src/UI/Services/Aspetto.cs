using MudBlazor;

namespace ContiInTasca.App.Services;

public static class Aspetto
{
    public static readonly MudTheme Tema = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#1F6B5C", Secondary = "#B4552D", AppbarBackground = "#1F6B5C", Background = "#F4F6F4", Surface = "#FFFFFF",
            Success = "#1E7D4F", Error = "#B3372B", Warning = "#8F5E00", Info = "#2F6690", TextPrimary = "#1C2622", TextSecondary = "#56635D",
            LinesDefault = "#DCE2DE", TableLines = "#DCE2DE"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#6FC4B0", PrimaryContrastText = "#0F1A17", Secondary = "#E59A74", AppbarBackground = "#17211E", Background = "#101715", Surface = "#1A2421",
            DrawerBackground = "#17211E", Success = "#72CB9A", Error = "#F0958A", Warning = "#E3B45C", Info = "#8CBCE0",
            TextPrimary = "#E6ECE9", TextSecondary = "#A3B1AB", LinesDefault = "#2D3A35", TableLines = "#2D3A35"
        },
        LayoutProperties = new LayoutProperties { DefaultBorderRadius = "10px" }
    };

    /// <summary>Colori dei grafici, leggibili su chiaro e su scuro.</summary>
    public static readonly string[] Grafici =
        ["#2A9D8F", "#D9773F", "#5B7FC7", "#C2A12E", "#B0588F", "#6A9E45", "#8B6CC9", "#C9524A", "#3E9FC0", "#8A7A66"];
    public const string Entrate = "#2A9D8F", Uscite = "#D9773F";
}
