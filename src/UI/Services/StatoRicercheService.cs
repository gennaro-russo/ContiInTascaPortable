namespace ContiInTasca.App.Services;

/// <summary>
/// Conserva lo stato dei filtri di ricerca tra una navigazione e l'altra (singleton in memoria).
/// Cambiando schermata e tornando indietro, la ricerca NON viene persa; si azzera solo con Reset
/// (o svuotando i singoli campi con la X).
/// </summary>
public sealed class StatoRicercheService
{
    public MovimentiStato Movimenti { get; } = new();
    public CategorieStato Categorie { get; } = new();
    public AndamentoStato Andamento { get; } = new();

    public sealed class MovimentiStato
    {
        public bool Valorizzato { get; set; }
        public string? RicercaVeloce { get; set; }
        public bool FiltriAvanzatiAperti { get; set; }
        public string? Causale { get; set; }
        public string? Note { get; set; }
        public string? Descrizione { get; set; }
        public decimal? ImportoDa { get; set; }
        public decimal? ImportoA { get; set; }
        public DateTime? DataMovDa { get; set; }
        public DateTime? DataMovA { get; set; }
        public DateTime? DataContDa { get; set; }
        public DateTime? DataContA { get; set; }
        public int? CategoriaId { get; set; }   // 0 = (Nessuna categoria)
        public List<int>? ContiIds { get; set; }
        public List<int>? TagIds { get; set; }
        public bool TagTutti { get; set; }
        public bool SenzaTag { get; set; }

        public void Reset()
        {
            Valorizzato = false;
            RicercaVeloce = null; FiltriAvanzatiAperti = false;
            Causale = null; Note = null; Descrizione = null;
            ImportoDa = ImportoA = null;
            DataMovDa = DataMovA = DataContDa = DataContA = null;
            CategoriaId = null;
            ContiIds = null;
            TagIds = null; TagTutti = false; SenzaTag = false;
        }
    }

    public sealed class CategorieStato
    {
        public bool Valorizzato { get; set; }
        public string? Ricerca { get; set; }
        public bool IncludiDisattivate { get; set; }
    }

    public sealed class AndamentoStato
    {
        public bool Valorizzato { get; set; }
        public DateTime? DataDa { get; set; }
        public DateTime? DataA { get; set; }
        public int? CategoriaId { get; set; }
        public List<int>? ContiIds { get; set; }
        public List<int>? TagIds { get; set; }
    }
}
