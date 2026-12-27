// Generato: chiave, copia e assegnazione dell'ID per ogni entità dell'archivio.
#nullable enable
namespace ContiInTasca.Model.Entities;

public interface IEntita<T>
{
    /// <summary>Chiave univoca nella tabella (0 = record nuovo senza ID).</summary>
    long Chiave();
    void ImpostaId(int id);
    T Copia();
}

public partial class CntMovimenti : IEntita<CntMovimenti>
{
    public long Chiave() => MovimentoID;
    public void ImpostaId(int id) => MovimentoID = id;
    public CntMovimenti Copia() => (CntMovimenti)MemberwiseClone();
}

public partial class CntConti : IEntita<CntConti>
{
    public long Chiave() => ContoID;
    public void ImpostaId(int id) => ContoID = id;
    public CntConti Copia() => (CntConti)MemberwiseClone();
}

public partial class CntCategorie : IEntita<CntCategorie>
{
    public long Chiave() => CategoriaID;
    public void ImpostaId(int id) => CategoriaID = id;
    public CntCategorie Copia() => (CntCategorie)MemberwiseClone();
}

public partial class CntCategorieAlias : IEntita<CntCategorieAlias>
{
    public long Chiave() => CategoriaAliasID;
    public void ImpostaId(int id) => CategoriaAliasID = id;
    public CntCategorieAlias Copia() => (CntCategorieAlias)MemberwiseClone();
}

public partial class CntTag : IEntita<CntTag>
{
    public long Chiave() => TagID;
    public void ImpostaId(int id) => TagID = id;
    public CntTag Copia() => (CntTag)MemberwiseClone();
}

public partial class CntRegoleCategorizzazione : IEntita<CntRegoleCategorizzazione>
{
    public long Chiave() => RegolaID;
    public void ImpostaId(int id) => RegolaID = id;
    public CntRegoleCategorizzazione Copia() => (CntRegoleCategorizzazione)MemberwiseClone();
}

public partial class CntSpeseRicorrenti : IEntita<CntSpeseRicorrenti>
{
    public long Chiave() => SpesaRicorrenteID;
    public void ImpostaId(int id) => SpesaRicorrenteID = id;
    public CntSpeseRicorrenti Copia() => (CntSpeseRicorrenti)MemberwiseClone();
}

public partial class CntContiSaldiStorico : IEntita<CntContiSaldiStorico>
{
    public long Chiave() => ContoSaldoStoricoID;
    public void ImpostaId(int id) => ContoSaldoStoricoID = id;
    public CntContiSaldiStorico Copia() => (CntContiSaldiStorico)MemberwiseClone();
}

public partial class CntContiTipologie : IEntita<CntContiTipologie>
{
    public long Chiave() => ContoTipologiaID;
    public void ImpostaId(int id) => ContoTipologiaID = id;
    public CntContiTipologie Copia() => (CntContiTipologie)MemberwiseClone();
}

public partial class CntBanche : IEntita<CntBanche>
{
    public long Chiave() => BancaID;
    public void ImpostaId(int id) => BancaID = id;
    public CntBanche Copia() => (CntBanche)MemberwiseClone();
}

public partial class CntMovimentiTipologie : IEntita<CntMovimentiTipologie>
{
    public long Chiave() => TipoMovimentoID;
    public void ImpostaId(int id) => TipoMovimentoID = (byte)id;
    public CntMovimentiTipologie Copia() => (CntMovimentiTipologie)MemberwiseClone();
}

public partial class AnaPersone : IEntita<AnaPersone>
{
    public long Chiave() => PersonaID;
    public void ImpostaId(int id) => PersonaID = id;
    public AnaPersone Copia() => (AnaPersone)MemberwiseClone();
}

public partial class CntMovimentiTag : IEntita<CntMovimentiTag>
{
    public long Chiave() => ((long)MovimentoID << 32) | (uint)TagID;
    public void ImpostaId(int id) { }
    public CntMovimentiTag Copia() => (CntMovimentiTag)MemberwiseClone();
}

public partial class CntRegoleCategorizzazioneTag : IEntita<CntRegoleCategorizzazioneTag>
{
    public long Chiave() => ((long)RegolaID << 32) | (uint)TagID;
    public void ImpostaId(int id) { }
    public CntRegoleCategorizzazioneTag Copia() => (CntRegoleCategorizzazioneTag)MemberwiseClone();
}
