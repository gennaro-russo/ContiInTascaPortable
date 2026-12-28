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
    public async Task La_password_non_resta_in_chiaro_nelle_preferenze()
    {
        var (tel, st, _, _, _, _) = await Coppia();
        string.Join("|", tel.Piatt.P.Values).Should().NotContain(Pwd).And.NotContain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Pwd)));
        st.Scollega(); st.Collegato.Should().BeNull(); tel.Piatt.P["sincro_pwd"].Should().BeEmpty();
    }
}
