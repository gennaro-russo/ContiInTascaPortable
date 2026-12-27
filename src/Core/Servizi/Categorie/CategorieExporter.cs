using ClosedXML.Excel;

using ContiInTasca.Model.Entities;
using ContiInTasca.Archivio;

namespace ContiInTasca.Service.Categorie;

public interface ICategorieExporter
{
    /// <summary>Esporta tutte le categorie in Excel ordinate per gerarchia (req. §4.0.2).</summary>
    Task<byte[]> EsportaXlsxAsync(CancellationToken ct = default);
}

public sealed class CategorieExporter : ICategorieExporter
{
    private readonly ContiInTascaDbContext _db;
    public CategorieExporter(ContiInTascaDbContext db) => _db = db;

    public async Task<byte[]> EsportaXlsxAsync(CancellationToken ct = default)
    {
        var raw = await _db.CntCategorie.AsNoTracking().ToListAsync(ct);
        var byId = raw.ToDictionary(c => c.CategoriaID, c => c);

        // costruisco l'albero in memoria
        var children = raw.Where(c => c.CategoriaPadreID is not null)
                          .GroupBy(c => c.CategoriaPadreID!.Value)
                          .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Categoria).ToList());
        var radici = raw.Where(c => c.CategoriaPadreID is null).OrderBy(c => c.Categoria).ToList();

        var righe = new List<(int Livello, CntCategorie Cat, string Percorso)>();
        void Visita(CntCategorie c, int livello, string percorso)
        {
            var p = string.IsNullOrEmpty(percorso) ? c.Categoria : $"{percorso} > {c.Categoria}";
            righe.Add((livello, c, p));
            if (children.TryGetValue(c.CategoriaID, out var figli))
                foreach (var f in figli) Visita(f, livello + 1, p);
        }
        foreach (var r in radici) Visita(r, 0, "");

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Categorie");
        // Header
        ws.Cell(1, 1).Value = "CategoriaID";
        ws.Cell(1, 2).Value = "Livello";
        ws.Cell(1, 3).Value = "Categoria";
        ws.Cell(1, 4).Value = "Percorso gerarchico";
        ws.Cell(1, 5).Value = "Padre";
        ws.Cell(1, 6).Value = "Data inizio";
        ws.Cell(1, 7).Value = "Data fine";
        ws.Cell(1, 8).Value = "Attiva";
        ws.Range(1, 1, 1, 8).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);

        int r2 = 2;
        foreach (var (liv, cat, perc) in righe)
        {
            ws.Cell(r2, 1).Value = cat.CategoriaID;
            ws.Cell(r2, 2).Value = liv;
            ws.Cell(r2, 3).Value = new string(' ', liv * 2) + cat.Categoria;
            ws.Cell(r2, 4).Value = perc;
            ws.Cell(r2, 5).Value = cat.CategoriaPadreID is null
                ? string.Empty
                : (byId.TryGetValue(cat.CategoriaPadreID!.Value, out var p) ? p.Categoria : string.Empty);
            ws.Cell(r2, 6).Value = cat.DataInizio;
            ws.Cell(r2, 6).Style.DateFormat.Format = "dd/mm/yyyy";
            if (cat.DataFine.HasValue)
            {
                ws.Cell(r2, 7).Value = cat.DataFine.Value;
                ws.Cell(r2, 7).Style.DateFormat.Format = "dd/mm/yyyy";
            }
            // se null lasciamo la cella vuota (default)
            ws.Cell(r2, 8).Value = (cat.DataFine == null || cat.DataFine > DateTime.Now) ? "Sì" : "No";
            r2++;
        }
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
