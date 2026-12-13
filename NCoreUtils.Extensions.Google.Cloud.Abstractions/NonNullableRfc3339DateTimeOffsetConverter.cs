using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

public class NonNullableRfc3339DateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private static readonly string[] _formats =
    [
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ssK",
        // Fall back patterns
        DateTimeFormatInfo.InvariantInfo.UniversalSortableDateTimePattern,
        DateTimeFormatInfo.InvariantInfo.SortableDateTimePattern
    ];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAsciiDigit(byte b, out uint value)
    {
        value = unchecked((uint)b - (byte)'0');
        return value <= 9u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseNonFractional(ReadOnlySpan<byte> input, out (int Year, int Month, int Day, int Hour, int Minute, int Second) value)
    {
        if (input.Length >= 19
            && IsAsciiDigit(input[0], out var y0)
            && IsAsciiDigit(input[1], out var y1)
            && IsAsciiDigit(input[2], out var y2)
            && IsAsciiDigit(input[3], out var y3)
            && unchecked((byte)'-') == input[4]
            && IsAsciiDigit(input[5], out var m0)
            && IsAsciiDigit(input[6], out var m1)
            && unchecked((byte)'-') == input[7]
            && IsAsciiDigit(input[8], out var d0)
            && IsAsciiDigit(input[9], out var d1)
            && unchecked((byte)'T') == input[10]
            && IsAsciiDigit(input[11], out var h0)
            && IsAsciiDigit(input[12], out var h1)
            && unchecked((byte)':') == input[13]
            && IsAsciiDigit(input[14], out var min0)
            && IsAsciiDigit(input[15], out var min1)
            && unchecked((byte)':') == input[16]
            && IsAsciiDigit(input[17], out var s0)
            && IsAsciiDigit(input[18], out var s1))
        {
            var year = unchecked((int)(y0 * 1000u + y1 * 100u + y2 * 10 + y3));
            var month = unchecked((int)(m0 * 10u + m1));
            var day = unchecked((int)(d0 * 10u + d1));
            var hour = unchecked((int)(h0 * 10u + h1));
            var minute = unchecked((int)(min0 * 10u + min1));
            var second = unchecked((int)(s0 * 10u + s1));
            value = (year, month, day, hour, minute, second);
            return true;
        }
        value = default;
        return false;
    }

    private static ReadOnlySpan<int> TickMultipliers =>
    [
        10000000, // 0 digits (unused)
        1000000,
        100000,
        10000,
        1000,
        100,
        10,
        1
    ];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseOffset(ReadOnlySpan<byte> input, out TimeSpan offset)
    {
        // Z | z | (+|-)HH:MM
        if (input.Length == 1 && (input[0] == (byte)'Z' || input[0] == (byte)'z'))
        {
            offset = TimeSpan.Zero;
            return true;
        }
        if (input.Length == 6
            && (input[0] == (byte)'+' || input[0] == (byte)'-')
            && IsAsciiDigit(input[1], out var h0)
            && IsAsciiDigit(input[2], out var h1)
            && input[3] == (byte)':'
            && IsAsciiDigit(input[4], out var m0)
            && IsAsciiDigit(input[5], out var m1))
        {
            var hours = unchecked((int)(h0 * 10u + h1));
            var minutes = unchecked((int)(m0 * 10u + m1));
            if (hours <= 14 && minutes <= 59)
            {
                offset = new TimeSpan(hours, minutes, 0);
                if (input[0] == (byte)'-')
                {
                    offset = offset.Negate();
                }
                return true;
            }
        }
        offset = default;
        return false;
    }

#if NET6_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.NoInlining)]
#endif
    private static bool TryParseFastPath(ReadOnlySpan<byte> input, out DateTimeOffset value)
    {
        // Handles RFC 3339 timestamps as emitted by Google APIs, e.g.:
        //   2014-10-02T15:01:23Z
        //   2014-10-02T15:01:23.045123456Z
        //   2014-10-02T15:01:23+05:30
        // Fractional digits beyond tick precision (7 digits) are truncated.
        if (TryParseNonFractional(input, out var dateTime))
        {
            var rest = input[19 .. ];
            var fractionTicks = 0L;
            if (rest.Length > 0 && rest[0] == (byte)'.')
            {
                rest = rest[1 .. ];
                var num = 0;
                var frac = 0;
                while (num < rest.Length && IsAsciiDigit(rest[num], out var f))
                {
                    if (num < 7)
                    {
                        frac = frac * 10 + unchecked((int)f);
                    }
                    ++num;
                }
                if (num == 0)
                {
                    value = default;
                    return false;
                }
                fractionTicks = num >= 7 ? frac : (long)frac * TickMultipliers[num];
                rest = rest[num .. ];
            }
            if (TryParseOffset(rest, out var offset))
            {
                var (year, month, day, hour, minute, second) = dateTime;
                try
                {
                    value = new DateTimeOffset(year, month, day, hour, minute, second, offset).AddTicks(fractionTicks);
                    return true;
                }
                catch (ArgumentOutOfRangeException)
                {
                    // invalid component values --> let the fallback path report the error
                }
            }
        }
        value = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseFastPath(ReadOnlySequence<byte> input, out DateTimeOffset value)
    {
        if (input.Length > 128)
        {
            value = default;
            return false;
        }
        Span<byte> buffer = stackalloc byte[unchecked((int)input.Length)];
        input.CopyTo(buffer);
        return TryParseFastPath(buffer, out value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseFastPath(in Utf8JsonReader reader, out DateTimeOffset value)
    {
        if (reader.HasValueSequence)
        {
            return TryParseFastPath(reader.ValueSequence, out value);
        }
        return TryParseFastPath(reader.ValueSpan, out value);
    }

    public static DateTimeOffset Read(ref Utf8JsonReader reader)
        => reader.TokenType switch
        {
            JsonTokenType.String => TryParseFastPath(in reader, out var result)
                ? result
                : DateTimeOffset.ParseExact(reader.GetString() ?? string.Empty, _formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces),
            var tokenType => throw new JsonException($"Unable to convert sequence starting with {tokenType} to DateTimeOffset.")
        };

    public static void Write(Utf8JsonWriter writer, DateTimeOffset value)
        => writer.WriteStringValue(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffK", CultureInfo.InvariantCulture));

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => Read(ref reader);

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        => Write(writer, value);
}