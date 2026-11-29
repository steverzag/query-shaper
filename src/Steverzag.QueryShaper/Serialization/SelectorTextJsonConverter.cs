using System.Text.Json;
using System.Text.Json.Serialization;

namespace Steverzag.QueryShaper.Serialization
{
	internal sealed class SelectorTextJsonConverter : JsonConverter<string>
	{
		public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			if (reader.TokenType is not JsonTokenType.String)
			{
				throw new JsonException($"A selector must be a string, not {JsonText.Describe(reader.TokenType)}.");
			}

			return reader.GetString()!;
		}

		public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
			=> writer.WriteStringValue(value);
	}
}
