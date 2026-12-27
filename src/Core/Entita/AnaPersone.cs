namespace ContiInTasca.Model.Entities;

/// <summary>Intestatario dei conti: il nome serve a riconoscere i bonifici fra conti di famiglia.</summary>
public partial class AnaPersone
{
    public int PersonaID { get; set; }
    public string Nome { get; set; } = string.Empty;
    public string Cognome { get; set; } = string.Empty;
}
