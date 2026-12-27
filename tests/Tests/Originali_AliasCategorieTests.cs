using ContiInTasca.Model.Entities;
using ContiInTasca.Service.Common;
using FluentAssertions;

namespace ContiInTasca.Service.Tests;

public class AliasCategorieTests
{
    [Fact]
    public async Task Vince_l_alias_piu_lungo_e_conta_solo_la_parola_intera()
    {
        var db = DbTest.Nuovo();
        db.CntCategorieAlias.AddRange([
            new CntCategorieAlias { CategoriaAliasID = 1, CategoriaID = 10, Alias = "eni" },
            new CntCategorieAlias { CategoriaAliasID = 2, CategoriaID = 20, Alias = "ENI STATION" },
            new CntCategorieAlias { CategoriaAliasID = 3, CategoriaID = 30, Alias = " x " }]);   // troppo corto: ignorato
        await db.SaveChangesAsync();

        var alias = await AliasCategorie.CaricaAsync(db);

        alias.Select(a => a.Chiave).Should().Equal("ENI STATION", "ENI");
        AliasCategorie.Risolvi("Pagamento ENI STATION Roma", alias).Should().Be(20);
        AliasCategorie.Risolvi("Rifornimento eni self", alias).Should().Be(10);
        AliasCategorie.Risolvi("TELEFONIA MOBILE BENI", alias).Should().BeNull();
        AliasCategorie.Risolvi(null, alias).Should().BeNull();
    }
}
