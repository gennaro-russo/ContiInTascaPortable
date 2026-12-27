using ContiInTasca.Archivio;
using ContiInTasca.Model.Entities;

namespace ContiInTasca.Service.Tests;

/// <summary>Stesso aiuto dei test originali, su un archivio vuoto in memoria.</summary>
internal static class DbTest
{
    public static ContiInTascaDbContext Nuovo() { var a = new ArchivioDati(); a.Partecipa(); return new(a); }
    public static void Intestatario(ContiInTascaDbContext db, int utenteId, int personaId, int contoId, string nome = "Mario", string cognome = "Rossi")
    {
        if (!db.CntConti.AsNoTracking().Any(c => c.ContoID == contoId))
            db.CntConti.Add(new CntConti { ContoID = contoId, Conto = $"Conto {contoId}", Valuta = "EUR", DataInizio = new DateTime(2020, 1, 1) });
        db.AnaPersone.Add(new AnaPersone { PersonaID = personaId, Nome = nome, Cognome = cognome });
        db.SaveChangesAsync();
    }
    public static CntMovimenti Movimento(int id, int contoId, decimal importo, DateTime data, string causale, string? note = null) =>
        new() { MovimentoID = id, ContoID = contoId, Importo = importo, Movimento = causale, Note = note, DataMovimento = data, DataContabile = data, TipoMovimentoID = 1 };
    public static Task<T> SingleAsync<T>(this IEnumerable<T> q, Func<T, bool> f) => Task.FromResult(q.Single(f));
}
