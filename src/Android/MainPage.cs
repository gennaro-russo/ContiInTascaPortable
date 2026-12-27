using ContiInTasca.App.Components;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Maui;

namespace ContiInTasca.Android;

public sealed class MainPage : ContentPage
{
    public MainPage()
    {
        SafeAreaEdges = SafeAreaEdges.All;
        var w = new BlazorWebView { HostPage = "wwwroot/index.html" };
        w.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Routes) });
        // L'app non apre siti: ogni collegamento esterno finisce nel browser.
        w.UrlLoading += (_, e) => { if (e.Url.Host != "0.0.0.1" && e.Url.Host != "0.0.0.0") e.UrlLoadingStrategy = UrlLoadingStrategy.OpenExternally; };
        Content = w;
        this.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#1F6B5C"), Color.FromArgb("#17211E"));
    }
}
