using System.Text.Json;
using System.Text.Json.Serialization;

namespace Steverzag.QueryShaper.Serialization
{
	internal sealed class QueryVariableJsonConverter : JsonConverter<QueryVariable>
	{
		public override QueryVariable? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			if (reader.TokenType is JsonTokenType.String)
			{
				return new QueryVariable(reader.GetString()!);
			}
			if (reader.TokenType is not JsonTokenType.StartObject)
			{
				throw new JsonException($"A variable must be a selector string or an object, not {JsonText.Describe(reader.TokenType)}.");
			}

			VariableShape shape;
			try
			{
				shape = JsonSerializer.Deserialize<VariableShape>(ref reader, options)!;
			}
			catch (JsonException ex)
			{
				throw JsonText.Relocate(ex, "variable");
			}

			if (shape.Selector is null)
			{
				throw new JsonException($"A variable needs '{JsonText.Name(options, nameof(VariableShape.Selector))}'.");
			}

			return new QueryVariable(shape.Selector, shape.Over);
		}

		public override void Write(Utf8JsonWriter writer, QueryVariable value, JsonSerializerOptions options)
		{
			if (value.Over == VariableRows.Filtered)
			{
				writer.WriteStringValue(value.Selector);
				return;
			}
			JsonSerializer.Serialize(writer, new VariableShape { Selector = value.Selector, Over = value.Over }, options);
		}

		private sealed class VariableShape
		{
			[JsonConverter(typeof(SelectorTextJsonConverter))]
			public string? Selector { get; set; }

			[JsonConverter(typeof(NameOnlyEnumConverter<VariableRows>))]
			public VariableRows Over { get; set; }
		}
	}
}
