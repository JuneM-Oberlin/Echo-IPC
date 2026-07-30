using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Echo.Wire;

internal sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
	public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		return reader.GetDateTimeOffset().ToUniversalTime();
	}

	public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
	{
		writer.WriteStringValue(value);
	}
}
