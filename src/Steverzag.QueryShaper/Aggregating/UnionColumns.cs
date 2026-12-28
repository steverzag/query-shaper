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
			// EF Core reads some UTC dates as a DateTimeOffset.
			if (value is System.DateTimeOffset instant && target == typeof(System.DateTime))
				return instant.UtcDateTime;
			return value.GetType() == target ? value : System.Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
		}
	}

	internal sealed record UnionSlot(string Name, UnionSlotFamily Family);

	internal sealed class UnionDates(IReadOnlyDictionary<string, DateTimeKind> kinds) : ExpressionVisitor
	{
		// Every branch gives a column one kind, UTC when any of them does: a database can move the others to its session's time zone. EF Core takes a literal
		// there only as UTC, and can send a .DateTime in an If as a timestamptz.
		public static UnionDates Of(IReadOnlyList<UnionBranchPlan> plans, IReadOnlyDictionary<string, UnionSlot> slots)
		{
			var kinds = new Dictionary<string, DateTimeKind>(StringComparer.Ordinal);
			if (!ParameterHolder.ReadsKinds)
				return new UnionDates(kinds);
			foreach (var (alias, slot) in slots)
			{
				if (slot.Family != UnionSlotFamily.DateTime)
					continue;
				var values = plans.Select(p => p.Values[alias]).OfType<Expression>().Select(ParameterHolder.DateLiteral).ToList();
				var known = values.Select(v => ParameterHolder.KindOf(ParameterHolder.Comparable(v))).OfType<DateTimeKind>().ToList();
				if (known.Contains(DateTimeKind.Utc) || (values.Any(v => DateKinds.HasLiteral(v) || DateKinds.ReadsDateTime(v)) && values.All(v => DateKinds.HasLiteral(v) || ParameterHolder.KindOf(ParameterHolder.Comparable(v)) is not null)))
					kinds[slot.Name] = DateTimeKind.Utc;
				else if (known.Count > 0)
					kinds[slot.Name] = known[0];
			}
			return new UnionDates(kinds);
		}

		public DateTimeKind? KindOf(UnionSlot slot) => kinds.TryGetValue(slot.Name, out var kind) ? kind : null;

		public Func<Expression, DateTimeKind?>? Read(Func<Expression, DateTimeKind?>? kindOf) => kindOf is null || kinds.Count == 0 ? kindOf : field => kindOf(Visit(field));

		// A date of that kind stands for the column.
		protected override Expression VisitMember(MemberExpression node)
			=> node.Member.DeclaringType == typeof(UnionRow) && kinds.TryGetValue(node.Member.Name, out var kind)
				? Expression.Convert(SpecifiedKind.As(kind, Expression.Default(typeof(DateTime))), node.Type)
				: base.VisitMember(node);
	}

	internal abstract class UnionBranchPlan(int index, string sourceName, IReadOnlyDictionary<string, Expression?> values, IReadOnlyDictionary<string, string?> texts, IReadOnlyList<Expression>? key)
	{
		public int Index { get; } = index;
		public string SourceName { get; } = sourceName;
		public IReadOnlyDictionary<string, Expression?> Values { get; } = values;
		public IReadOnlyDictionary<string, string?> Texts { get; } = texts;
		public IReadOnlyList<Expression>? Key { get; } = key;

		public abstract IQueryable<UnionRow> Project(IReadOnlyDictionary<string, UnionSlot> slots, IReadOnlyList<UnionSlot> ownKeySlots, IReadOnlyList<UnionSlot> allKeySlots, bool perRow, UnionDates dates);

		protected static Expression SlotValue(Expression? value, UnionSlotFamily family, DateTimeKind? kind)
		{
			if (value is null)
				return Expression.Constant(null, family.SlotType);
			if (ParameterHolder.ReadsKinds)
				value = ParameterHolder.DateLiteral(value);
			if (family == UnionSlotFamily.DateTimeOffset && InMemoryFunctions.IsLiteral(value) && value is not ConstantExpression)
				value = Expression.Constant(Expression.Lambda<Func<object?>>(Expression.Convert(value, typeof(object))).Compile(preferInterpretation: true)(), value.Type);
			if (value is ConstantExpression constant)
				return family.ConvertValue(constant.Value) switch
				{
					null => Expression.Constant(null, family.SlotType),
					DateTime date when kind is { } known => ParameterHolder.Parameter(DateTime.SpecifyKind(date, known), family.SlotType),
					DateTimeOffset instant => ParameterHolder.Parameter(instant.ToUniversalTime(), family.SlotType),
					var converted => ParameterHolder.Parameter(converted, family.SlotType),
				};
			return family.Convert(ParameterHolder.ForUnion(value, kind));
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
		public override IQueryable<UnionRow> Project(IReadOnlyDictionary<string, UnionSlot> slots, IReadOnlyList<UnionSlot> ownKeySlots, IReadOnlyList<UnionSlot> allKeySlots, bool perRow, UnionDates dates)
		{
			var bindings = new List<MemberBinding>();
			if (perRow)
			{
				bindings.Add(Bind(nameof(UnionRow.Branch), Expression.Constant(Index)));
			}
			foreach (var (alias, slot) in slots)
			{
				bindings.Add(Bind(slot.Name, SlotValue(Values[alias], slot.Family, dates.KindOf(slot))));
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
				Order = [.. request.Order.Select((o, i) => o?.Field is { } field ? o with { Field = rewrite(field, $"order[{i}].field") } : o!)],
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
					ConditionNode condition => condition with { Field = rewrite(condition.Field, nodePath + ".field") },
					var other => other,
				});
			}
			return rewritten;
		}

		internal static string Rewrite(string text, IReadOnlyDictionary<string, string> names, string path, Func<string, string>? unknown = null, bool keepUnknown = false)
			=> RowNames.Rewrite(text, (result, start, end, _) =>
			{
				if (Keywords.Contains(text[start..end]))
				{
					return null;
				}
				var name = text[start] == '@' ? text[(start + 1)..end] : text[start..end];
				if (names.TryGetValue(name, out var slot))
				{
					result.Append(slot);
					return end;
				}
				return keepUnknown ? null : throw new QueryRequestException(path, (unknown ?? UnknownInUnion)(name)) { SelectorCode = SelectorErrorCode.UnknownProperty };
			});

		public static QueryRequestException Unslot(QueryRequestException ex, IReadOnlyDictionary<string, UnionSlot> slots)
		{
			var aliases = slots.ToDictionary(s => s.Value.Name, s => s.Key, StringComparer.Ordinal);
			var detail = SlotName().Replace(ex.Detail, m => aliases.TryGetValue(m.Value, out var alias) ? alias : m.Value);
			detail = RowTypeNames.Replace(detail, nameof(UnionRow), "a row of the union", "union");
			return ex.With(ex.Path, detail);
		}

		[GeneratedRegex(@"\b(?:S|L|M|F|B|D|O|Day|Time|Dur|G)\d{1,2}\b")]
		private static partial Regex SlotName();
	}
}
