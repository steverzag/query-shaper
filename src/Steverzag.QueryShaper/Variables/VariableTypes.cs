using System.Reflection;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>A request's variables as completion and descriptions read them: their types, with no query and no rows.</summary>
	internal sealed class VariableTypes
	{
		private static readonly MethodInfo AddMethod = typeof(VariableTypes).GetMethod(nameof(Add), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static readonly VariableTypes None = new();

		private readonly Dictionary<string, QueryRequestException> _broken = new(StringComparer.Ordinal);

		public SelectorNames Names { get; private set; } = SelectorNames.Empty;

		public static VariableTypes Of(Type rowType, IReadOnlyDictionary<string, QueryVariable>? let, SelectorPolicy policy, QueryShaperOptions options,
			Func<string, string, string>? rewrite = null, Func<QueryRequestException, QueryRequestException>? translate = null)
		{
			if (let is null || let.Count == 0)
			{
				return None;
			}
			if (let.Count > options.MaxVariables)
			{
				throw new QueryRequestException("let", $"A request can have at most {options.MaxVariables} variables, not {let.Count}.");
			}

			var types = new VariableTypes();
			var add = AddMethod.MakeGenericMethod(rowType).CreateDelegate<Func<SelectorNames, string, QueryVariable?, SelectorPolicy, SelectorNames>>();
			foreach (var (name, variable) in let)
			{
				var path = $"let.{name}";
				try
				{
					var read = rewrite is null || variable?.Selector is null ? variable : variable with { Selector = rewrite(variable.Selector, path) };
					types.Names = add(types.Names, name, read, policy);
				}
				catch (QueryRequestException ex)
				{
					types._broken[name] = new QueryRequestException(path, (translate is null ? ex : translate(ex)).Detail, ex.InnerException ?? ex) { SelectorCode = ex.SelectorCode, DataError = ex.DataError };
				}
			}
			return types;
		}

		public TResult Read<TResult>(Func<TResult> read)
		{
			try
			{
				return read();
			}
			catch (QueryRequestException ex) when (ex.InnerException is SelectorParseException { Token: { Length: > 1 } token }
				&& token[0] == SelectorDefaults.ReservedCharacter && _broken.ContainsKey(token[1..]))
			{
				throw _broken[token[1..]];
			}
		}

		private static SelectorNames Add<T>(SelectorNames names, string name, QueryVariable? variable, SelectorPolicy policy)
			=> RequestVariables<T>.AddType(names, name, variable, policy);
	}
}
