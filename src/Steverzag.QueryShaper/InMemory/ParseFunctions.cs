using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal static class ParseFunctions
	{
		internal const string ParseInt = "ParseInt";
		internal const string ParseLong = "ParseLong";
		internal const string ParseDecimal = "ParseDecimal";
		internal const string ParseDouble = "ParseDouble";
		internal const string ParseDate = "ParseDate";
		internal const string Format = "Format";

		internal static readonly string[] Names = [ParseInt, ParseLong, ParseDecimal, ParseDouble, ParseDate, Format];

		private static readonly ArgumentConstraint Text = ArgumentConstraint.String;

		private static readonly ArgumentConstraint Formattable = ArgumentConstraint.Family("a number or a date",
			type => ArgumentConstraint.Numeric.Accepts(type) || ArgumentConstraint.DateLike.Accepts(type));

		internal static IEnumerable<(string Name, IReadOnlyList<FunctionSignature> Signatures)> Tables()
		{
			yield return (ParseInt, NumberTable<int>(ParseInt, nameof(ToInt)));
			yield return (ParseLong, NumberTable<long>(ParseLong, nameof(ToLong)));
			yield return (ParseDecimal, NumberTable<decimal>(ParseDecimal, nameof(ToDecimal)));
			yield return (ParseDouble, NumberTable<double>(ParseDouble, nameof(ToDouble)));
			yield return (ParseDate, DateTable());
			yield return (Format, FormatTable());
		}

		private static IReadOnlyList<FunctionSignature> NumberTable<T>(string name, string method) where T : struct =>
		[
			new([], (_, _) => typeof(T?), _ => target => Call(method, target!, CultureInfo.InvariantCulture)) { Target = Text },
			new([ArgumentConstraint.StringLiteral], (_, _) => typeof(T?),
				arguments =>
				{
					var culture = Culture(name, arguments[0]);
					return target => Call(method, target!, culture);
				}) { Target = Text },
		];

		private static IReadOnlyList<FunctionSignature> DateTable() =>
		[
			new([], (_, _) => typeof(DateOnly?), _ => target => Call(nameof(ToDate), target!, CultureInfo.InvariantCulture)) { Target = Text },
			new([ArgumentConstraint.StringLiteral], (_, _) => typeof(DateOnly?),
				arguments =>
				{
					var format = DateFormat(arguments[0]);
					return target => Call(nameof(ToDateExact), target!, format, CultureInfo.InvariantCulture);
				}) { Target = Text },
			new([ArgumentConstraint.StringLiteral, ArgumentConstraint.StringLiteral], (_, _) => typeof(DateOnly?),
				arguments =>
				{
					var format = DateFormat(arguments[0]);
					var culture = Culture(ParseDate, arguments[1]);
					return target => Call(nameof(ToDateExact), target!, format, culture);
				}) { Target = Text },
		];

		private static IReadOnlyList<FunctionSignature> FormatTable() =>
		[
			new([ArgumentConstraint.StringLiteral], (_, _) => typeof(string),
				arguments =>
				{
					var format = LiteralText(arguments[0]);
					return target => FormatCall(target!, format, CultureInfo.InvariantCulture);
				}) { Target = Formattable },
			new([ArgumentConstraint.StringLiteral, ArgumentConstraint.StringLiteral], (_, _) => typeof(string),
				arguments =>
				{
					var format = LiteralText(arguments[0]);
					var culture = Culture(Format, arguments[1]);
					return target => FormatCall(target!, format, culture);
				}) { Target = Formattable },
		];

		private static Expression Call(string method, Expression target, params object[] constants)
			=> Expression.Call(typeof(ParseFunctions).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!,
				[target, .. constants.Select(constant => Expression.Constant(constant))]);

		private static Expression FormatCall(Expression target, string format, CultureInfo culture)
		{
			var type = Nullable.GetUnderlyingType(target.Type) ?? target.Type;
			try
			{
				_ = ((IFormattable)Activator.CreateInstance(type)!).ToString(format, culture);
			}
			catch (FormatException)
			{
				throw new InMemoryColumnException($"'{format}' isn't a format for {TypeDisplay.Name(type)} values.");
			}
			return Expression.Call(typeof(ParseFunctions).GetMethod(nameof(FormatValue), BindingFlags.NonPublic | BindingFlags.Static)!,
				Expression.Convert(target, typeof(object)), Expression.Constant(format), Expression.Constant(culture));
		}

		private static string DateFormat(PropertySelector argument)
		{
			var format = LiteralText(argument);
			if (string.IsNullOrWhiteSpace(format))
			{
				throw new ArgumentException($"{ParseDate} needs a format, such as \"yyyy-MM-dd\", or none at all.");
			}
			try
			{
				_ = DateTime.UnixEpoch.ToString(format, CultureInfo.InvariantCulture);
			}
			catch (FormatException)
			{
				throw new ArgumentException($"'{format}' isn't a format for {ParseDate}. Use one such as \"yyyy-MM-dd\".");
			}
			return format;
		}

		private static CultureInfo Culture(string name, PropertySelector argument)
		{
			var text = LiteralText(argument);
			try
			{
				return CultureInfo.GetCultureInfo(text, predefinedOnly: true);
			}
			catch (CultureNotFoundException)
			{
				throw new ArgumentException($"{name} doesn't know the culture '{text}'. Use a name such as \"en-US\" or \"es-ES\".");
			}
		}

		private static string LiteralText(PropertySelector argument) => SelectorExpressions.ResolveArgument(null, argument) switch
		{
			ConstantExpression { Value: string text } => text,
			MemberExpression { Expression: ConstantExpression holder, Member: FieldInfo field } => (string)field.GetValue(holder.Value)!,
			MemberExpression { Expression: ConstantExpression holder, Member: PropertyInfo property } => (string)property.GetValue(holder.Value)!,
			_ => throw new ArgumentException("The argument must be a quoted string."),
		};

		private static string? Trimmed(string text)
		{
			var trimmed = text.Trim();
			return trimmed.Length == 0 ? null : trimmed;
		}

		private static int? ToInt(string text, CultureInfo culture)
			=> Trimmed(text) is { } t && int.TryParse(t, NumberStyles.Integer | NumberStyles.AllowThousands, culture, out var value) ? value : null;

		private static long? ToLong(string text, CultureInfo culture)
			=> Trimmed(text) is { } t && long.TryParse(t, NumberStyles.Integer | NumberStyles.AllowThousands, culture, out var value) ? value : null;

		private static decimal? ToDecimal(string text, CultureInfo culture)
			=> Trimmed(text) is { } t && decimal.TryParse(t, NumberStyles.Number, culture, out var value) ? value : null;

		private static double? ToDouble(string text, CultureInfo culture)
			=> Trimmed(text) is { } t && double.TryParse(t, NumberStyles.Float | NumberStyles.AllowThousands, culture, out var value) ? value : null;

		// A text with an offset is moved to the server's time zone, which can be another day, and is then a local DateTime; one without isn't.
		// With an offset, the date is the one written.
		private static DateOnly AsWritten(DateTime parsed, DateTimeOffset? written)
			=> DateOnly.FromDateTime(parsed.Kind == DateTimeKind.Local && written is { } value ? value.DateTime : parsed);

		private static DateOnly? ToDate(string text, CultureInfo culture)
			=> Trimmed(text) is { } t && DateTime.TryParse(t, culture, DateTimeStyles.None, out var value)
				? AsWritten(value, DateTimeOffset.TryParse(t, culture, DateTimeStyles.None, out var written) ? written : null) : null;

		private static DateOnly? ToDateExact(string text, string format, CultureInfo culture)
			=> Trimmed(text) is { } t && DateTime.TryParseExact(t, format, culture, DateTimeStyles.None, out var value)
				? AsWritten(value, DateTimeOffset.TryParseExact(t, format, culture, DateTimeStyles.None, out var written) ? written : null) : null;

		private static string? FormatValue(object? value, string format, CultureInfo culture)
			=> value is IFormattable formattable ? formattable.ToString(format, culture) : null;
	}
}
