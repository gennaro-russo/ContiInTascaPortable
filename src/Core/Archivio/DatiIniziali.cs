using ContiInTasca.Model.Entities;

namespace ContiInTasca.Archivio;

/// <summary>Categorie, parole chiave e tipologie di partenza (dal seed di ContiInTasca).</summary>
public static class DatiIniziali
{
    private static readonly string[] Macro = ["Prelievi contante", "Commissioni e Spese bancarie", "Entrate", "Abbigliamento", "Acquisti", "Automobili", "Banca", "Bar", "Utenze e Casa", "Extra", "Farmacia", "Edicola", "Mutuo", "Prelievi e Versamenti", "Regali", "Salute e Farmacia", "Spesa", "Tabacchi", "Trasporti", "Tasse", "Varie"];
    private static readonly (string Nome, string Padre)[] Sotto = [
        ("Eurospin", "Spesa"),
        ("Esselunga", "Spesa"),
        ("Conad", "Spesa"),
        ("Lidl", "Spesa"),
        ("Carrefour", "Spesa"),
        ("Pam", "Spesa"),
        ("Crai", "Spesa"),
        ("Todis", "Spesa"),
        ("Ipercoop", "Spesa"),
        ("Ristorazione", "Extra"),
        ("McDonald's", "Ristorazione"),
        ("Burger King", "Ristorazione"),
        ("KFC", "Ristorazione"),
        ("Old Wild West", "Ristorazione"),
        ("Roadhouse", "Ristorazione"),
        ("Autogrill", "Ristorazione"),
        ("Starbucks", "Ristorazione"),
        ("Just Eat", "Ristorazione"),
        ("Glovo", "Ristorazione"),
        ("Deliveroo", "Ristorazione"),
        ("Carburanti", "Automobili"),
        ("Eni", "Carburanti"),
        ("Q8", "Carburanti"),
        ("Tamoil", "Carburanti"),
        ("Esso", "Carburanti"),
        ("Trenitalia", "Trasporti"),
        ("Italo", "Trasporti"),
        ("Telepass", "Automobili"),
        ("Autostrade", "Automobili"),
        ("FlixBus", "Trasporti"),
        ("Uber", "Trasporti"),
        ("Free Now", "Trasporti"),
        ("Assicurazione", "Automobili"),
        ("Bollo", "Automobili"),
        ("Enel", "Utenze e Casa"),
        ("Plenitude", "Utenze e Casa"),
        ("Acea", "Utenze e Casa"),
        ("TIM", "Utenze e Casa"),
        ("Vodafone", "Utenze e Casa"),
        ("WindTre", "Utenze e Casa"),
        ("Iliad", "Utenze e Casa"),
        ("Fastweb", "Utenze e Casa"),
        ("Amazon", "Acquisti"),
        ("Zalando", "Acquisti"),
        ("eBay", "Acquisti"),
        ("IKEA", "Acquisti"),
        ("Decathlon", "Acquisti"),
        ("MediaWorld", "Acquisti"),
        ("Unieuro", "Acquisti"),
        ("Euronics", "Acquisti"),
        ("Leroy Merlin", "Acquisti"),
        ("Zara", "Acquisti"),
        ("Abbonamenti", "Extra"),
        ("Netflix", "Abbonamenti"),
        ("Spotify", "Abbonamenti"),
        ("Disney Plus", "Abbonamenti"),
        ("DAZN", "Abbonamenti"),
        ("Sky", "Abbonamenti"),
        ("Parafarmacia", "Salute e Farmacia"),
        ("Prelievo ATM", "Prelievi contante"),
        ("Canone conto", "Commissioni e Spese bancarie"),
        ("Imposta di bollo", "Commissioni e Spese bancarie"),
        ("Commissioni", "Commissioni e Spese bancarie"),
        ("Stipendio", "Entrate")];
    private static readonly (string Categoria, string Alias)[] Chiavi = [
        ("Eurospin", "EUROSPIN"),
        ("Esselunga", "ESSELUNGA"),
        ("Conad", "CONAD"),
        ("Lidl", "LIDL"),
        ("Carrefour", "CARREFOUR"),
        ("Pam", "PAM"),
        ("Crai", "CRAI"),
        ("Todis", "TODIS"),
        ("Ipercoop", "IPERCOOP"),
        ("McDonald's", "MCDONALD"),
        ("Burger King", "BURGER KING"),
        ("KFC", "KFC"),
        ("Old Wild West", "OLD WILD WEST"),
        ("Roadhouse", "ROADHOUSE"),
        ("Autogrill", "AUTOGRILL"),
        ("Starbucks", "STARBUCKS"),
        ("Just Eat", "JUST EAT"),
        ("Glovo", "GLOVO"),
        ("Deliveroo", "DELIVEROO"),
        ("Eni", "ENI"),
        ("Q8", "Q8"),
        ("Tamoil", "TAMOIL"),
        ("Esso", "ESSO"),
        ("Trenitalia", "TRENITALIA"),
        ("Italo", "ITALO"),
        ("Telepass", "TELEPASS"),
        ("Autostrade", "AUTOSTRADE"),
        ("FlixBus", "FLIXBUS"),
        ("Uber", "UBER"),
        ("Free Now", "FREE NOW"),
        ("Enel", "ENEL"),
        ("Plenitude", "PLENITUDE"),
        ("Acea", "ACEA"),
        ("TIM", "TIM"),
        ("Vodafone", "VODAFONE"),
        ("WindTre", "WINDTRE"),
        ("WindTre", "WIND TRE"),
        ("Iliad", "ILIAD"),
        ("Fastweb", "FASTWEB"),
        ("Amazon", "AMAZON"),
        ("Zalando", "ZALANDO"),
        ("eBay", "EBAY"),
        ("IKEA", "IKEA"),
        ("Decathlon", "DECATHLON"),
        ("MediaWorld", "MEDIAWORLD"),
        ("MediaWorld", "MEDIA WORLD"),
        ("Unieuro", "UNIEURO"),
        ("Euronics", "EURONICS"),
        ("Leroy Merlin", "LEROY MERLIN"),
        ("Zara", "ZARA"),
        ("Netflix", "NETFLIX"),
        ("Spotify", "SPOTIFY"),
        ("Disney Plus", "DISNEY"),
        ("DAZN", "DAZN"),
        ("Sky", "SKY"),
        ("Farmacia", "FARMACIA"),
        ("Parafarmacia", "PARAFARMACIA"),
        ("Prelievo ATM", "PRELIEVO"),
        ("Prelievo ATM", "PRELEVAMENTO"),
        ("Canone conto", "CANONE"),
        ("Imposta di bollo", "IMPOSTA DI BOLLO"),
        ("Commissioni", "COMMISSIONI"),
        ("Stipendio", "STIPENDIO"),
        ("Stipendio", "EMOLUMENTI")];

    public static void SeminaTipologie(ArchivioDati a)
    {
        var inizio = new DateTime(2000, 1, 1);
        Metti(a, a.TipologieConti, new() { ContoTipologiaID = 1, ContoTipologia = "Conto Corrente", IsContoBancario = true, DataInizio = inizio, ContoBancarioTipologiaID = 1 });
        Metti(a, a.TipologieConti, new() { ContoTipologiaID = 2, ContoTipologia = "Portafogli", DataInizio = inizio });
        Metti(a, a.TipologieConti, new() { ContoTipologiaID = 3, ContoTipologia = "Cassetto", DataInizio = inizio });
    }

    public static void Semina(ArchivioDati a)
    {
        SeminaTipologie(a);
        var perNome = new Dictionary<string, int>();
        int id = 1;
        void Categoria(string nome, int? padre)
        {
            Metti(a, a.Categorie, new() { CategoriaID = id, Categoria = nome, CategoriaPadreID = padre, DataInizio = DateTime.Today });
            perNome[nome] = id++;
        }
        foreach (var m in Macro) Categoria(m, null);
        var restano = Sotto.ToList();
        while (restano.Count > 0)
        {
            var ora = restano.Where(s => perNome.ContainsKey(s.Padre)).ToList();
            if (ora.Count == 0) break;
            foreach (var s in ora) { Categoria(s.Nome, perNome[s.Padre]); restano.Remove(s); }
        }
        int al = 1;
        foreach (var (cat, alias) in Chiavi)
            Metti(a, a.Alias, new() { CategoriaAliasID = al++, CategoriaID = perNome[cat], Alias = alias });
        int b = 1;
        foreach (var n in new[] { "Intesa Sanpaolo", "ING", "UniCredit" }) Metti(a, a.Banche, new() { BancaID = b++, Banca = n });
    }

    private static void Metti<T>(ArchivioDati a, DatiTabella<T> t, T e) where T : class, IEntita<T>
        => t.Righe[e.Chiave()] = new Riga<T> { Dati = e, Mod = a.Adesso() };
}
