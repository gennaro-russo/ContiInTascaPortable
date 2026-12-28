using ContiInTasca.App.Services;
using ContiInTasca.Archivio;
using ContiInTasca.Shared.Movimenti;
using FluentAssertions;
using Xunit;

namespace ContiInTasca.Tests;

/// <summary>Telefono e PC che usano lo stesso file nel cloud.</summary>
public class SincroTests
{
    private const string Pwd = ArchivioTests.Pwd;
    private static Sincronizzatore S(Telefono t, Nuvola n, double secondi = 3600) { t.Piatt.Nuvola = n; return new(t.C, t.Piatt, t.Prot, t.G, TimeSpan.FromSeconds(secondi)); }
    private static async Task<int> Spesa(Telefono t, int conto, decimal imp, string causale) =>
        (await t.Mov.InserisciSpesaAsync(new InserimentoSpesaRequest { Movimento = causale, ContoID = conto, Importo = imp, DataMovimento = new DateTime(2026, 12, 1), CategoriaID = await t.Vedi(a => a.Categorie.Vive().First().CategoriaID) }))!.Value;
    private static Task<List<string>> Causali(Telefono t) => t.Vedi(a => a.Movimenti.Vive().Select(m => m.Movimento).Order().ToList());

    private static async Task<(Telefono Tel, Sincronizzatore ST, Telefono Pc, Sincronizzatore SP, Nuvola N, int Conto)> Coppia()
    {
        var n = new Nuvola(); var tel = new Telefono(); await tel.G.NuovoAsync(); var conto = await tel.ContoAsync(); await Spesa(tel, conto, 10, "uno");
        var st = S(tel, n); (await st.CollegaAsync(true, Pwd)).Should().BeTrue();
        var pc = new Telefono(); var sp = S(pc, n); (await sp.CollegaAsync(false, Pwd)).Should().BeTrue();   // PC ancora vuoto
        return (tel, st, pc, sp, n, conto);
    }

    [Fact]
    public async Task Il_pc_vuoto_prende_i_dati_e_poi_si_va_nei_due_sensi()
    {
        var (tel, st, pc, sp, _, conto) = await Coppia();
        (await Causali(pc)).Should().Equal("uno");
        await Spesa(pc, conto, 20, "dal pc"); await sp.SincronizzaAsync();
        await Spesa(tel, conto, 30, "dal telefono"); await st.SincronizzaAsync(); await sp.SincronizzaAsync();
        (await Causali(tel)).Should().Equal("dal pc", "dal telefono", "uno");
        (await tel.Impronta()).Should().Be(await pc.Impronta());
        (await tel.Vedi(a => a.Dispositivo)).Should().NotBe(await pc.Vedi(a => a.Dispositivo));
    }

    [Fact]
    public async Task Eliminazione_si_propaga_e_a_dati_uguali_non_si_riscrive()
    {
        var (tel, st, pc, sp, _, _) = await Coppia();
        await st.SincronizzaAsync();
        await tel.Mov.EliminaAsync(await tel.Vedi(a => a.Movimenti.Vive().Single().MovimentoID));
        await st.SincronizzaAsync(); await sp.SincronizzaAsync();
        (await Causali(pc)).Should().BeEmpty();
        int a = tel.Piatt.Scritture, b = pc.Piatt.Scritture;
        await st.SincronizzaAsync(); await sp.SincronizzaAsync(); await st.SincronizzaAsync();
        (tel.Piatt.Scritture, pc.Piatt.Scritture).Should().Be((a, b));
    }

    [Fact]
    public async Task Se_uno_sovrascrive_l_altro_nulla_si_perde()
    {
        var (tel, st, pc, sp, n, conto) = await Coppia();
        await st.SincronizzaAsync(); var prima = n.File;
        await Spesa(pc, conto, 20, "dal pc"); await sp.SincronizzaAsync();
        n.File = prima;                                    // il telefono vede ancora la copia vecchia…
        await Spesa(tel, conto, 30, "dal telefono"); await st.SincronizzaAsync();   // …e scrive sopra a quella del PC
        await sp.SincronizzaAsync(); await st.SincronizzaAsync();
        (await Causali(tel)).Should().Equal("dal pc", "dal telefono", "uno");
        (await Causali(pc)).Should().Equal("dal pc", "dal telefono", "uno");
    }

    [Fact]
    public async Task Senza_rete_le_modifiche_restano_e_partono_dopo()
    {
        var (tel, st, pc, sp, n, conto) = await Coppia();
        n.SenzaRete = true; await Spesa(tel, conto, 30, "in metro"); await st.SincronizzaAsync();
        st.Errore.Should().NotBeNull(); st.DaInviare.Should().BeTrue();
        n.SenzaRete = false; await st.PrimaDiUscireAsync(); st.Errore.Should().BeNull();
        await sp.SincronizzaAsync(); (await Causali(pc)).Should().Contain("in metro");
    }

    [Fact]
    public async Task File_rovinato_non_viene_sovrascritto_da_solo()
    {
        var (tel, st, _, _, n, _) = await Coppia();
        n.File = n.File[..^50]; var rotto = n.File.ToArray();
        await st.SincronizzaAsync();
        (st.Illeggibile, st.Errore is not null).Should().Be((true, true)); n.File.Should().Equal(rotto);
        (await Causali(tel)).Should().Equal("uno");
        await st.SincronizzaAsync(riscrivi: true);
        (st.Illeggibile, st.Errore).Should().Be((false, null)); Cifratura.ApriFile(n.File, Pwd).Movimenti.Should().HaveCount(1);
    }

    [Fact]
    public async Task Password_errata_o_archivio_diverso_non_toccano_nulla()
    {
        var (_, _, _, _, n, _) = await Coppia(); var prima = n.File.ToArray();
        var altro = new Telefono(); var sa = S(altro, n);
        await FluentActions.Awaiting(() => sa.CollegaAsync(false, "password sbagliata qui")).Should().ThrowAsync<InvalidOperationException>();
        sa.Collegato.Should().BeNull(); altro.C.Stato.Should().Be(StatoArchivio.Assente);
        await altro.G.NuovoAsync();
        await FluentActions.Awaiting(() => sa.CollegaAsync(true, Pwd)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*altro archivio*");
        n.File.Should().Equal(prima);
        (await sa.CollegaAsync(true, Pwd, () => Task.FromResult(false))).Should().BeFalse(); n.File.Should().Equal(prima); (await Causali(altro)).Should().BeEmpty();
        (await sa.CollegaAsync(true, Pwd, () => Task.FromResult(true))).Should().BeTrue(); (await Causali(altro)).Should().Equal("uno");
    }

    [Fact]
    public async Task Una_modifica_parte_da_sola_dopo_l_attesa_e_poi_si_ferma()
    {
        var n = new Nuvola(); var t = new Telefono(); await t.G.NuovoAsync(); var conto = await t.ContoAsync();
        var s = S(t, n, 0.1); await s.CollegaAsync(true, Pwd); await Task.Delay(1500); int prima = t.Piatt.Scritture;
        await Spesa(t, conto, 5, "automatica"); await Task.Delay(3000);
        Cifratura.ApriFile(n.File, Pwd).Movimenti.Should().Contain(m => m.Dati.Movimento == "automatica");
        t.Piatt.Scritture.Should().Be(prima + 1);
    }

    [Fact]
    public async Task Tornando_a_una_copia_vale_anche_per_l_altro_dispositivo()
    {
        var (tel, st, pc, sp, _, conto) = await Coppia();
        var copia = st.Copie().Should().ContainSingle().Subject; copia.Giorno.Should().Be(DateTime.Today);
        await tel.Mov.EliminaAsync(await tel.Vedi(a => a.Movimenti.Vive().Single().MovimentoID));   // errore…
        await Spesa(pc, conto, 9, "dopo la copia"); await st.SincronizzaAsync(); await sp.SincronizzaAsync();
        (await Causali(pc)).Should().Equal("dopo la copia");
        await st.RipristinaCopiaAsync(copia); await sp.SincronizzaAsync(); await st.SincronizzaAsync();
        (await Causali(tel)).Should().Equal("uno"); (await Causali(pc)).Should().Equal("uno");
        (await tel.Impronta()).Should().Be(await pc.Impronta());
        await Spesa(pc, conto, 4, "si continua"); await sp.SincronizzaAsync(); await st.SincronizzaAsync();
        (await Causali(tel)).Should().Equal("si continua", "uno");
    }

    [Fact]
    public async Task Le_copie_vecchie_si_sfoltiscono_e_gli_altri_file_non_si_toccano()
    {
        var n = new Nuvola(); var t = new Telefono(); await t.G.NuovoAsync(); Directory.CreateDirectory(t.Piatt.Copie);
        for (int i = 1; i <= 500; i++) File.WriteAllText(Path.Combine(t.Piatt.Copie, $"ContiInTasca-copia-{DateTime.Today.AddDays(-i):yyyy-MM-dd}.cit"), "x");
        var altri = new[] { "mio.cit", "ContiInTasca-copia-vacanze.cit", "ContiInTasca-2026-01-01-1000.cit" };
        foreach (var a in altri) File.WriteAllText(Path.Combine(t.Piatt.Copie, a), "x");
        var s = S(t, n); await s.CollegaAsync(true, Pwd);
        var c = s.Copie(); c.Count.Should().BeInRange(24, 26); c.Take(14).Select(x => x.Giorno).Should().Equal(Enumerable.Range(0, 14).Select(i => DateTime.Today.AddDays(-i)));
        c[^1].Giorno.Should().BeAfter(DateTime.Today.AddMonths(-13));
        foreach (var a in altri) File.Exists(Path.Combine(t.Piatt.Copie, a)).Should().BeTrue();
    }

    [Fact]
    public async Task Invio_in_secondo_piano_funziona_ad_app_chiusa()
    {
        var (tel, _, pc, sp, n, conto) = await Coppia();
        await Spesa(tel, conto, 7, "uscendo"); tel.Riapri();   // app chiusa prima dell'invio
        tel.C.Stato.Should().Be(StatoArchivio.Assente);
        (await S(tel, n).InSecondoPianoAsync()).Should().BeTrue();
        await sp.SincronizzaAsync(); (await Causali(pc)).Should().Contain("uscendo");
    }

    [Fact]
    public async Task La_password_non_resta_in_chiaro_nelle_preferenze()
    {
        var (tel, st, _, _, _, _) = await Coppia();
        string.Join("|", tel.Piatt.P.Values).Should().NotContain(Pwd).And.NotContain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Pwd)));
        st.Scollega(); st.Collegato.Should().BeNull(); tel.Piatt.P["sincro_pwd"].Should().BeEmpty();
    }
}
