using ContiInTasca.Service.Common;
using ContiInTasca.Service.Proiezioni;
using FluentAssertions;

namespace ContiInTasca.Service.Tests;

public class TestoBancarioTests
{
    [Theory]
    [InlineData("Pagamento ENI Station", "ENI", true)]
    [InlineData("TELEFONIA MOBILE", "ENI", false)]
    [InlineData("eni", "ENI", true)]
    [InlineData("PRESSO ENI-123", "ENI", true)]
    [InlineData("ENIGMA", "ENI", false)]
    public void ContieneParolaIntera_richiede_la_parola_intera(string testo, string parola, bool atteso) =>
        TestoBancario.ContieneParolaIntera(testo, parola).Should().Be(atteso);

    [Fact]
    public void Squash_tiene_solo_lettere_e_cifre_in_maiuscolo() =>
        TestoBancario.Squash("Mc Donald's 38").Should().Be("MCDONALDS38");

    [Fact]
    public void Significativo_distingue_la_politica_sulle_cifre()
    {
        TestoBancario.Significativo("NETFLIX2", ammettiCifre: true).Should().BeTrue();
        TestoBancario.Significativo("NETFLIX2", ammettiCifre: false).Should().BeFalse();
        TestoBancario.Significativo("12345", ammettiCifre: true).Should().BeFalse();
        TestoBancario.Significativo("XXXXXXXX5076", ammettiCifre: true).Should().BeFalse();
        TestoBancario.Significativo("BOLLO", ammettiCifre: true).Should().BeFalse();
    }

    [Fact]
    public void TestoMovimento_usa_le_stesse_stopword() =>
        TestoMovimento.Normalizza("Pagamento POS NETFLIX COM del 05 OTT canone").Should().Be("NETFLIX COM");
}
