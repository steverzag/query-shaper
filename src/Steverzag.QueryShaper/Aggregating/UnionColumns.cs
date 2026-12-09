using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed record UnionSlotFamily(string Prefix, Type SlotType, string Description)
	{
		public static readonly UnionSlotFamily Text = new("S", typeof(string), "text");
		public static readonly UnionSlotFamily Integer = new("L", typeof(long?), "an integer");
		public static readonly UnionSlotFamily Decimal = new("M", typeof(decimal?), "a decimal");
		public static readonly UnionSlotFamily Floating = new("F", typeof(double?), "a floating-point number");
		public static readonly UnionSlotFamily Boolean = new("B", typeof(bool?), "a Boolean");
		public static readonly UnionSlotFamily DateTime = new("D", typeof(DateTime?), "a DateTime");
		public static readonly UnionSlotFamily DateTimeOffset = new("O", typeof(DateTimeOffset?), "a DateTimeOffset");
		public static readonly UnionSlotFamily DateOnly = new("Day", typeof(DateOnly?), "a DateOnly");
		public static readonly UnionSlotFamily TimeOnly = new("Time", typeof(TimeOnly?), "a TimeOnly");
		public static readonly UnionSlotFamily TimeSpan = new("Dur", typeof(TimeSpan?), "a TimeSpan");
		public static readonly UnionSlotFamily Guid = new("G", typeof(Guid?), "a Guid");

		public static UnionSlotFamily? Of(Type type)
		{
			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			if (underlying.IsEnum || underlying == typeof(string))
				return Text;
			if (underlying == typeof(sbyte) || underlying == typeof(byte) || underlying == typeof(short) || underlying == typeof(ushort)
				|| underlying == typeof(int) || underlying == typeof(uint) || underlying == typeof(long))
				return Integer;
			if (underlying == typeof(decimal))
				return Decimal;
			if (underlying == typeof(float) || underlying == typeof(double))
				return Floating;
			if (underlying == typeof(bool))
				return Boolean;
			if (underlying == typeof(System.DateTime))
				return DateTime;
			if (underlying == typeof(System.DateTimeOffset))
				return DateTimeOffset;
			if (underlying == typeof(System.DateOnly))
				return DateOnly;
			if (underlying == typeof(System.TimeOnly))
				return TimeOnly;
			if (underlying == typeof(System.TimeSpan))
				return TimeSpan;
			if (underlying == typeof(System.Guid))
				return Guid;
			return null;
		}

		public Expression Convert(Expression value)
		{
			var underlying = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
			if (underlying.IsEnum)
			{
				var toString = typeof(object).GetMethod(nameof(ToString))!;
				return value.Type == underlying
					? Expression.Call(value, toString)
					: Expression.Condition(
						Expression.Property(value, nameof(Nullable<int>.HasValue)),
						Expression.Call(Expression.Property(value, nameof(Nullable<int>.Value)), toString),
						Expression.Constant(null, typeof(string)));
			}
			return value.Type == SlotType ? value : Expression.Convert(value, SlotType);
		}

		public object? ConvertValue(object? value)
		{
			if (value is null)
				return null;
			if (value is Enum)
				return value.ToString();
			var target = Nullable.GetUnderlyingType(SlotType) ?? SlotType;
			return value.GetType() == target ? value : System.Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
		}
	}

	internal sealed record UnionSlot(string Name, UnionSlotFamily Family);

	internal abstract class UnionBranchPlan(int index, string sourceName, IReadOnlyDictionary<string, Expression?> values, IReadOnlyDictionary<string, string?> texts, IReadOnlyList<Expression>? key)
	{
		public int Index { get; } = index;
		public string SourceName { get; } = sourceName;
		public IReadOnlyDictionary<string, Expression?> Values { get; } = values;
		public IReadOnlyDictionary<string, string?> Texts { get; } = texts;
		public IReadOnlyList<Expression>? Key { get; } = key;

		public abstract IQueryable<UnionRow> Project(IReadOnlyDictionary<string, UnionSlot> slots, IReadOnlyList<UnionSlot> ownKeySlots, IReadOnlyList<UnionSlot> allKeySlots, bool perRow);

		protected static Expression SlotValue(Expression? value, UnionSlotFamily family)
		{
			if (value is null)
				return Expression.Constant(null, family.SlotType);
			if (value is ConstantExpression constant)
				return family.ConvertValue(constant.Value) switch
				{
					null => Expression.Constant(null, family.SlotType),
					DateTimeOffset instant => ParameterHolder.Parameter(instant.ToUniversalTime(), family.SlotType),
					var converted => ParameterHolder.Parameter(converted, family.SlotType),
				};
			return family.Convert(value);
		}
	}

	internal sealed class UnionBranchPlan<T>(
		int index,
		string sourceName,
		IQueryable<T> rows,
		ParameterExpression row,
		IReadOnlyDictionary<string, Expression?> values,
		IReadOnlyDictionary<string, string?> texts,
		IReadOnlyList<Expression>? key) : UnionBranchPlan(index, sourceName, values, texts, key)
	{
		public override IQueryable<UnionRow> Project(IReadOnlyDictionary<string, UnionSlot> slots, IReadOnlyList<UnionSlot> ownKeySlots, IReadOnlyList<UnionSlot> allKeySlots, bool perRow)
		{
			var bindings = new List<MemberBinding>();
			if (perRow)
			{
				bindings.Add(Bind(nameof(UnionRow.Branch), Expression.Constant(Index)));
			}
			foreach (var (alias, slot) in slots)
			{
				bindings.Add(Bind(slot.Name, SlotValue(Values[alias], slot.Family)));
			}
			foreach (var keySlot in allKeySlots)
			{
				var part = ownKeySlots.ToList().IndexOf(keySlot);
				var value = part < 0 ? Expression.Constant(null, keySlot.Family.SlotType) : keySlot.Family.Convert(Key![part]);
				bindings.Add(Bind(keySlot.Name, value));
			}
			var body = Expression.MemberInit(Expression.New(typeof(UnionRow)), bindings);
			return rows.Select(Expression.Lambda<Func<T, UnionRow>>(body, row));
		}

		private static MemberAssignment Bind(string name, Expression value)
			=> Expression.Bind(typeof(UnionRow).GetProperty(name)!, value);
	}

	internal static class UnionColumns
	{
		private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "null" };

		public static IReadOnlyList<string> Aliases(IReadOnlyList<UnionBranch> branches, int maxColumns)
		{
			for (var i = 0; i < branches.Count; i++)
			{
				if (branches[i] is null)
				{
					throw new QueryRequestException($"dataSource.union[{i}]", "A branch can't be null.");
				}
			}

			var first = branches[0].Columns;
			if (first.Count == 0)
			{
				throw new QueryRequestException("dataSource.union[0].columns", "A branch needs at least one column.");
			}
			if (first.Count > maxColumns)
			{
				throw new QueryRequestException("dataSource.union[0].columns", $"A union can have at most {maxColumns} columns, not {first.Count}.");
			}

			var aliases = new List<string>(first.Count);
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in first.Keys)
			{
				if (!SelectorNames.IsValidName(name) || Keywords.Contains(name))
				{
					throw new QueryRequestException($"dataSource.union[0].columns.{name}",
						$"'{name}' isn't a valid column name: use a letter or '_', then letters, digits or '_', and not true, false or null.");
				}
				if (!seen.Add(name))
				{
					throw new QueryRequestException($"dataSource.union[0].columns.{name}", $"'{name}' differs from another column only in case.");
				}
				aliases.Add(name);
			}

			for (var i = 1; i < branches.Count; i++)
			{
				var columns = branches[i].Columns;
				foreach (var name in columns.Keys)
				{
					if (!first.ContainsKey(name))
					{
						throw new QueryRequestException($"dataSource.union[{i}].columns.{name}",
							$"'{name}' isn't a column of union[0]. Every branch fills the same columns.");
					}
				}
				foreach (var name in aliases)
				{
					if (!columns.ContainsKey(name))
					{
						throw new QueryRequestException($"dataSource.union[{i}].columns",
							$"This branch doesn't fill '{name}', which union[0] fills. Every branch fills the same columns; write null to leave one empty.");
					}
				}
			}
			return aliases;
		}

		public static IReadOnlyDictionary<string, UnionSlot> Settle(IReadOnlyList<UnionBranchPlan> plans, IReadOnlyList<string> aliases)
		{
			var counts = new Dictionary<UnionSlotFamily, int>();
			var slots = new Dictionary<string, UnionSlot>(StringComparer.Ordinal);
			foreach (var alias in aliases)
			{
				UnionSlotFamily? settled = null;
				UnionBranchPlan? first = null;
				foreach (var plan in plans)
				{
					if (plan.Values[alias] is not { } value)
						continue;

					var path = $"dataSource.union[{plan.Index}].columns.{alias}";
					var family = UnionSlotFamily.Of(value.Type)
						?? throw new QueryRequestException(path,
							$"'{plan.Texts[alias]}' can't be a union column: it's {TypeDisplay.Name(value.Type)}. A column is text, a number, a Boolean, a date or time, or a Guid.");
					if (settled is null || family == settled)
					{
						settled ??= family;
						first ??= plan;
						continue;
					}
					if (IsIntegerAndDecimal(settled, family))
					{
						settled = UnionSlotFamily.Decimal;
						continue;
					}
					var firstType = TypeDisplay.Name(first!.Values[alias]!.Type);
					var hint = IsDecimalAndFloating(settled, family)
						? " A decimal and a floating-point number aren't widened, since precision would be lost silently."
						: " Every branch fills a column with the same kind of value.";
					throw new QueryRequestException(path,
						$"'{alias}' is {firstType} in union[{first.Index}] and {TypeDisplay.Name(value.Type)} here.{hint}");
				}
				if (settled is null)
				{
					throw new QueryRequestException($"dataSource.union[0].columns.{alias}", $"Every branch leaves '{alias}' empty; at least one must fill it.");
				}
				counts.TryGetValue(settled, out var count);
				counts[settled] = count + 1;
				slots[alias] = new UnionSlot(settled.Prefix + count, settled);
			}
			return slots;
		}

		public static IReadOnlyList<UnionSlot> KeySlots(UnionBranchPlan plan)
		{
			var counts = new Dictionary<UnionSlotFamily, int>();
			var slots = new List<UnionSlot>();
			foreach (var part in plan.Key ?? [])
			{
				var family = UnionSlotFamily.Of(part.Type)
					?? throw new InvalidOperationException(
						$"The key of the source '{plan.SourceName}' has a part of type {TypeDisplay.Name(part.Type)}, which a union can't hold.");
				counts.TryGetValue(family, out var count);
				if (count >= UnionRow.KeySlotsPerType)
				{
					throw new InvalidOperationException(
						$"The key of the source '{plan.SourceName}' has more than {UnionRow.KeySlotsPerType} parts of type {TypeDisplay.Name(family.SlotType)}, which a union can't hold.");
				}
				counts[family] = count + 1;
				slots.Add(new UnionSlot("Key" + family.Prefix + count, family));
			}
			return slots;
		}

		private static bool IsIntegerAndDecimal(UnionSlotFamily a, UnionSlotFamily b)
			=> (a == UnionSlotFamily.Integer && b == UnionSlotFamily.Decimal) || (a == UnionSlotFamily.Decimal && b == UnionSlotFamily.Integer);

		private static bool IsDecimalAndFloating(UnionSlotFamily a, UnionSlotFamily b)
			=> (a == UnionSlotFamily.Floating && b == UnionSlotFamily.Decimal) || (a == UnionSlotFamily.Decimal && b == UnionSlotFamily.Floating);
	}

	internal static partial class UnionAliases
	{
		private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "null" };

		public static TableRequest Rewrite(TableRequest request, IReadOnlyDictionary<string, UnionSlot> slots)
			=> Rewrite(request, slots.ToDictionary(s => s.Key, s => s.Value.Name, StringComparer.Ordinal), UnknownInUnion);

		private static string UnknownInUnion(string name) => $"'{name}' isn't a column of the union. Use one of the columns its branches fill.";

		public static TableRequest Rewrite(TableRequest request, IReadOnlyDictionary<string, string> names, Func<string, string> unknown)
			=> Rewrite(request, (text, path) => Rewrite(text, names, path, unknown));

		public static TableRequest Rewrite(TableRequest request, Func<string, string, string> rewrite)
		{
			return request with
			{
				DataSource = null,
				Search = null,
				Columns = [.. request.Columns.Select((c, i) => c is null ? null! : rewrite(c, $"columns[{i}]"))],
				GroupBy = [.. request.GroupBy.Select((g, i) => g is null ? null! : rewrite(g, $"groupBy[{i}]"))],
				Filters = Rewrite(request.Filters, "filters", rewrite),
				Having = Rewrite(request.Having, "having", rewrite),
				Let = request.Let.ToDictionary(
					v => v.Key,
					v => v.Value is null || v.Value.Selector is null ? v.Value! : v.Value with { Selector = rewrite(v.Value.Selector, $"let.{v.Key}") },
					StringComparer.Ordinal),
			};
		}

		private static IReadOnlyList<FilterNode> Rewrite(IReadOnlyList<FilterNode> nodes, string path, Func<string, string, string> rewrite)
		{
			var rewritten = new List<FilterNode>(nodes.Count);
			for (var i = 0; i < nodes.Count; i++)
			{
				var nodePath = $"{path}[{i}]";
				rewritten.Add(nodes[i] switch
				{
					GroupNode group => group with { Filters = Rewrite(group.Filters, nodePath + ".filters", rewrite) },
					ConditionNode condition => Rewrite(condition, rewrite(condition.FieldText, nodePath + ".field")),
					var other => other,
				});
			}
			return rewritten;
		}

		private static ConditionNode Rewrite(ConditionNode condition, string field)
		{
			PropertySelector selector;
			try
			{
				selector = field;
			}
			catch (SelectorParseException ex)
			{
				return new ConditionNode(field, ex) { Condition = condition.Condition, Value = condition.Value, Connector = condition.Connector };
			}
			return condition with { Field = selector };
		}

		internal static string Rewrite(string text, IReadOnlyDictionary<string, string> names, string path, Func<string, string>? unknown = null, bool keepUnknown = false)
		{
			var result = new StringBuilder(text.Length);
			var i = 0;
			while (i < text.Length)
			{
				var c = text[i];
				if (c == '"')
				{
					var end = i + 1;
					while (end < text.Length)
					{
						if (text[end] == '"')
						{
							if (end + 1 < text.Length && text[end + 1] == '"')
							{
								end += 2;
								continue;
							}
							end++;
							break;
						}
						end++;
					}
					result.Append(text, i, end - i);
					i = end;
					continue;
				}
				if (char.IsDigit(c))
				{
					var end = i;
					while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '.'))
						end++;
					result.Append(text, i, end - i);
					i = end;
					continue;
				}
				var nameStart = c == '@' ? i + 1 : i;
				if (nameStart < text.Length && (char.IsLetter(text[nameStart]) || text[nameStart] == '_'))
				{
					var end = nameStart;
					while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
						end++;
					var name = text[nameStart..end];
					var isFunction = end < text.Length && text[end] == '(';
					if (!IsHead(text, i) || isFunction || (c != '@' && Keywords.Contains(name)))
					{
						result.Append(text, i, end - i);
					}
					else if (names.TryGetValue(name, out var slot) || keepUnknown)
					{
						result.Append(slot ?? text[i..end]);
					}
					else
					{
						throw new QueryRequestException(path, (unknown ?? UnknownInUnion)(name));
					}
					i = end;
					continue;
				}
				result.Append(c);
				i++;
			}
			return result.ToString();
		}

		internal static bool IsHead(string text, int start)
		{
			var k = start - 1;
			while (k >= 0 && char.IsWhiteSpace(text[k]))
				k--;
			if (k < 0)
				return true;
			var previous = text[k];
			if (previous == '|')
				return k > 0 && text[k - 1] == '|';
			return previous is '(' or ',' or '+' or '-' or '*' or '/' or '<' or '>' or '=' or '!' or '&';
		}

		public static QueryRequestException Unslot(QueryRequestException ex, IReadOnlyDictionary<string, UnionSlot> slots)
		{
			var aliases = slots.ToDictionary(s => s.Value.Name, s => s.Key, StringComparer.Ordinal);
			var detail = SlotName().Replace(ex.Detail, m => aliases.TryGetValue(m.Value, out var alias) ? alias : m.Value);
			detail = detail.Replace(nameof(UnionRow), "union", StringComparison.Ordinal);
			return new QueryRequestException(ex.Path, detail, ex.InnerException);
		}

		[GeneratedRegex(@"\b(?:S|L|M|F|B|D|O|Day|Time|Dur|G)\d{1,2}\b")]
		private static partial Regex SlotName();
	}
}
