using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetMap.Shared;

/// <summary>Formato JSON usado em todo o sistema: camelCase e enums como texto ("Down", "Printer").</summary>
public static class JsonDefaults
{
    public static JsonSerializerOptions Options { get; } = Create();

    public static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }
}
