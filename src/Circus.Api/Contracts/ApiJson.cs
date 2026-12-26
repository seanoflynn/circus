using System.Text.Json;
using System.Text.Json.Serialization;

namespace Circus.Api.Contracts;

public static class ApiJson
{
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions());

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;

        // A misspelt optional field would otherwise be ignored, and the order placed without it.
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;

        options.RespectNullableAnnotations = true;

        // A client should not have to write a message's type before the rest of it.
        options.AllowOutOfOrderMetadataProperties = true;

        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    internal static string Name<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
