using System.Net;
using System.Security.Cryptography;
using ContiInTasca.Aggiornamento;
using FluentAssertions;

namespace ContiInTasca.Tests;

public class AggiornamentoTests
{
    private sealed class H(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(f(r)); }
    private const string U = "https://raw.githubusercontent.com/x/latest.json";
    private static readonly byte[] Apk = [1, 2, 3, 4];
    private static string J(int build, string url = "https://raw.githubusercontent.com/x/a.apk", string? sha = null) =>
        $$"""{"versione":"1.1.0","build":{{build}},"note":"n","url":"{{url}}","sha256":"{{sha ?? Convert.ToHexString(SHA256.HashData(Apk))}}","dimensione":4}""";
    private static ClientAggiornamento C(Func<HttpRequestMessage, HttpResponseMessage> f) => new(new HttpClient(new H(f)), U);
    private static HttpResponseMessage T(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s) };

    [Fact] public async Task Mancante() => await C(_ => new(HttpStatusCode.NotFound)).Invoking(c => c.CercaAsync(1)).Should().ThrowAsync<AggiornamentoException>().WithMessage("Nessun aggiornamento*");
    [Fact] public async Task Json_rotto() => await C(_ => T("{")).Invoking(c => c.CercaAsync(1)).Should().ThrowAsync<AggiornamentoException>();
    [Fact] public async Task Senza_rete() => await C(_ => throw new HttpRequestException()).Invoking(c => c.CercaAsync(1)).Should().ThrowAsync<AggiornamentoException>().WithMessage("*connessione*");
    [Fact] public async Task Stessa_versione() => (await C(_ => T(J(1))).CercaAsync(1)).Should().BeNull();
    [Fact] public async Task Altro_sito() => await C(_ => T(J(2, "https://altro.example/a.apk"))).Invoking(c => c.CercaAsync(1)).Should().ThrowAsync<AggiornamentoException>();
    [Fact] public async Task Nuova_e_verifica()
    {
        var d = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var c = C(r => r.RequestUri!.AbsolutePath.EndsWith("apk") ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(Apk) } : T(J(2)));
        var m = await c.CercaAsync(1); File.ReadAllBytes(await c.ScaricaAsync(m!, d)).Should().Equal(Apk);
        await c.Invoking(x => x.ScaricaAsync(m! with { Sha256 = new string('0', 64) }, d + "b")).Should().ThrowAsync<AggiornamentoException>().WithMessage("*alterato*");
        Directory.GetFiles(d + "b").Should().BeEmpty();
    }
}
