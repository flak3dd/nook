using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nook.Core.Models;

/// <summary>
/// Reads and writes timestamps using Swift Foundation.Date's reference epoch (2001-01-01T00:00:00Z)
/// while also accepting ISO-8601 strings so .nookbackup and vault.nook files work seamlessly across macOS and Windows.
/// </summary>
public sealed class AppleEpochDateJsonConverter : JsonConverter<DateTimeOffset>
{
    public const double AppleReferenceEpochUnixSeconds = 978_307_200.0;

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var appleSeconds))
        {
            var unixSeconds = appleSeconds + AppleReferenceEpochUnixSeconds;
            var ticks = (long)Math.Round(unixSeconds * TimeSpan.TicksPerSecond);
            return new DateTimeOffset(DateTimeOffset.UnixEpoch.Ticks + ticks, TimeSpan.Zero);
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            if (!string.IsNullOrWhiteSpace(raw) && DateTimeOffset.TryParse(raw, out var parsed))
            {
                return parsed;
            }
        }

        return DateTimeOffset.UtcNow;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        var unixSeconds = (value.ToUniversalTime() - DateTimeOffset.UnixEpoch).TotalSeconds;
        writer.WriteNumberValue(unixSeconds - AppleReferenceEpochUnixSeconds);
    }
}

public sealed class NullableAppleEpochDateJsonConverter : JsonConverter<DateTimeOffset?>
{
    private static readonly AppleEpochDateJsonConverter Inner = new();

    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }
        return Inner.Read(ref reader, typeof(DateTimeOffset), options);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        Inner.Write(writer, value.Value, options);
    }
}
