using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContiInTasca.Archivio;

/// <summary>
/// Le date dei movimenti sono date di calendario: si scrivono senza fuso orario. Altrimenti, aprendo l'app
/// all'estero, il 1° dicembre diventerebbe il 30 novembre.
/// </summary>
public sealed class DataSemplice : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var s = r.GetString() ?? throw new JsonException("Data mancante.");
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
            ? DateTime.SpecifyKind(d.DateTime, DateTimeKind.Unspecified) : throw new JsonException("Data non valida.");
    }

    public override void Write(Utf8JsonWriter w, DateTime v, JsonSerializerOptions o)
        => w.WriteStringValue(DateTime.SpecifyKind(v, DateTimeKind.Unspecified).ToString("O", CultureInfo.InvariantCulture));
}
