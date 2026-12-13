using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace NCoreUtils.Google;

#if NET8_0_OR_GREATER

[JsonPolymorphic(
    TypeDiscriminatorPropertyName = "@type",
    UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
    IgnoreUnrecognizedTypeDiscriminators = false)]
[JsonDerivedType(typeof(GoogleRpcBadRequest), typeDiscriminator: "type.googleapis.com/google.rpc.BadRequest")]
[JsonDerivedType(typeof(GoogleRpcPreconditionFailure), typeDiscriminator: "type.googleapis.com/google.rpc.PreconditionFailure")]
[JsonDerivedType(typeof(GoogleRpcResourceInfo), typeDiscriminator: "type.googleapis.com/google.rpc.ResourceInfo")]
[JsonDerivedType(typeof(GoogleMonitoringCreateTimeSeriesSummary), typeDiscriminator: "type.googleapis.com/google.monitoring.v3.CreateTimeSeriesSummary")]
public class GoogleRpcErrorDetails { }

public class GoogleRpcErrorUnrecognizedDetails(JsonElement raw)
    : GoogleRpcErrorDetails
{
    public JsonElement Raw { get; } = raw;
}

public class GoogleRpcPreconditionViolation
{
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("subject")]
    public string? Subject { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

public class GoogleRpcPreconditionFailure : GoogleRpcErrorDetails
{
    [JsonPropertyName("violations")]
    public IReadOnlyList<GoogleRpcPreconditionViolation>? Violations { get; set; }
}

public class GoogleRpcBadRequestFieldViolation
{
    [JsonPropertyName("field")]
    public string? Field { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

public class GoogleRpcBadRequest : GoogleRpcErrorDetails
{
    [JsonPropertyName("fieldViolations")]
    public IReadOnlyList<GoogleRpcBadRequestFieldViolation>? FieldViolations { get; set; }
}

public class GoogleRpcResourceInfo : GoogleRpcErrorDetails
{
    [JsonPropertyName("resourceName")]
    public string? ResourceName { get; set; }
}

public class GoogleRpcStatus
  {
      [JsonPropertyName("code")]
      public int Code { get; set; }

      [JsonPropertyName("message")]
      public string? Message { get; set; }
  }

  public class GoogleMonitoringCreateTimeSeriesError
  {
      [JsonPropertyName("status")]
      public GoogleRpcStatus? Status { get; set; }

      [JsonPropertyName("pointCount")]
      public int PointCount { get; set; }
  }

  public class GoogleMonitoringCreateTimeSeriesSummary : GoogleRpcErrorDetails
  {
      [JsonPropertyName("totalPointCount")]
      public int TotalPointCount { get; set; }

      [JsonPropertyName("successPointCount")]
      public int SuccessPointCount { get; set; }

      [JsonPropertyName("errors")]
      public IReadOnlyList<GoogleMonitoringCreateTimeSeriesError>? Errors { get; set; }
  }

public sealed class GoogleErrorDataDetailsConverter : JsonConverter<IReadOnlyList<GoogleRpcErrorDetails>?>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Expect(in Utf8JsonReader reader, JsonTokenType expectedTokenType)
    {
        if (reader.TokenType != expectedTokenType)
        {
            throw new JsonException($"Expected {expectedTokenType} found {reader.TokenType} while deserializing Google error data details.");
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReadOrThrow(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            throw new JsonException($"Unexpected end of JSON stream while deserializing Google error data details.");
        }
    }

    private static JsonTypeInfo<GoogleRpcErrorDetails> GetTypeInfo(JsonSerializerOptions options)
        => options.TryGetTypeInfo(typeof(GoogleRpcErrorDetails), out var typeInfo)
            ? (typeInfo as JsonTypeInfo<GoogleRpcErrorDetails>) ?? throw new InvalidOperationException("Invalid JSON type info found for GoogleRpcErrorDetails.")
            : throw new InvalidOperationException("No JSON type info found for GoogleRpcErrorDetails.");

    private static bool IsSupportedDetails(GoogleRpcErrorDetails item)
        => item is GoogleRpcBadRequest or GoogleRpcPreconditionFailure or GoogleRpcResourceInfo or GoogleMonitoringCreateTimeSeriesSummary;

    public override IReadOnlyList<GoogleRpcErrorDetails>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return default;
        }
        Expect(in reader, JsonTokenType.StartArray);
        ReadOrThrow(ref reader);
        var detailsTypeInfo = GetTypeInfo(options);
        var items = new List<GoogleRpcErrorDetails>();
        while (reader.TokenType != JsonTokenType.EndArray)
        {
            // read item as JsonDocument
            using var rawItem = JsonDocument.ParseValue(ref reader);
            try
            {
                if (JsonSerializer.Deserialize(rawItem, detailsTypeInfo) is GoogleRpcErrorDetails item)
                {
                    items.Add(item.GetType() == typeof(GoogleRpcErrorDetails)
                        ? new GoogleRpcErrorUnrecognizedDetails(rawItem.RootElement.Clone())
                        : item);
                }
            }
            catch (JsonException)
            {
                items.Add(new GoogleRpcErrorUnrecognizedDetails(rawItem.RootElement.Clone()));
            }
            ReadOrThrow(ref reader);
        }
        return items;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<GoogleRpcErrorDetails>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            JsonTypeInfo<GoogleRpcErrorDetails>? detailsTypeInfo = default;
            writer.WriteStartArray();
            foreach (var item in value)
            {
                if (IsSupportedDetails(item))
                {
                    detailsTypeInfo ??= GetTypeInfo(options);
                    JsonSerializer.Serialize(writer, item, detailsTypeInfo);
                }
                else if (item is GoogleRpcErrorUnrecognizedDetails details)
                {
                    details.Raw.WriteTo(writer);
                }
                else
                {
                    if (options.TryGetTypeInfo(item.GetType(), out var typeInfo))
                    {
                        JsonSerializer.Serialize(writer, item, typeInfo);
                    }
                }
            }
            writer.WriteEndArray();
        }
    }
}

#endif

public class GoogleErrorData
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Status { get; set; }

#if NET8_0_OR_GREATER

    [JsonPropertyName("details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonConverter(typeof(GoogleErrorDataDetailsConverter))]
    public IReadOnlyList<GoogleRpcErrorDetails>? Details { get; set; }

#endif

    [JsonPropertyName("errors")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<GoogleErrorDetails>? Errors { get; set; }
}