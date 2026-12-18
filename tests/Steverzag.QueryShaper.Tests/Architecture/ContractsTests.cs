using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Steverzag.QueryShaper.Tests.Architecture
{
	/// <summary>
	/// The types in <c>src/Steverzag.QueryShaper/Contracts/</c> (requests, the filter tree, results, descriptions,
	/// exceptions and their JSON converters) carry no engine type, so they can move to an Abstractions package unchanged
	/// (decision 115). This test stands in for the compile-time check that package would give: no public member, base type
	/// or attribute of a contract names an engine type (<see cref="IQueryable"/>, <see cref="Expression"/>, EF Core) or a
	/// QueryShaper type outside the folder. A type from another library (PropertySelectors) is followed through its own
	/// public members, so an engine type one step away is caught too.
	/// </summary>
	public partial class ContractsTests
	{
		private static readonly Assembly QueryShaper = typeof(QueryRequest).Assembly;

		// The grammar's catalog, which descriptions list and any engine shares; not followed (decision 115, 3a review).
		private static readonly HashSet<Type> SharedGrammar = [typeof(PropertySelectors.Metadata.FunctionMatch), typeof(PropertySelectors.Metadata.OperatorMatch)];

		[Fact]
		public void TheContractsFolder_DeclaresTypesThatExist()
		{
			var contracts = ContractTypes();

			Assert.Contains(typeof(QueryRequest), contracts);
			Assert.Contains(typeof(ConditionNode), contracts);
			Assert.Contains(typeof(Page<>), contracts);
			Assert.Contains(typeof(QueryDescription), contracts);
			Assert.Contains(typeof(QueryRequestException), contracts);
		}

		[Fact]
		public void Contracts_ExposeNoEngineType_AndNoOtherQueryShaperType()
		{
			var contracts = ContractTypes();

			var violations = Violations(contracts);

			Assert.True(violations.Count == 0, "Contracts that break decision 115:\n" + string.Join("\n", violations));
		}

		[Fact]
		public void TheCheck_FindsAnEngineType_OneStepAway()
		{
			var violations = Violations([typeof(FakeContract)]);

			Assert.Contains(violations, v => v.Contains(nameof(FakeContract.Rows)) && v.Contains("IQueryable"));
			Assert.Contains(violations, v => v.Contains(nameof(FakeContract.Selector)) && v.Contains("Expression"));
			Assert.Contains(violations, v => v.Contains(nameof(FakeContract.Shaper)) && v.Contains(nameof(IQueryShaper)));
		}

		private sealed class FakeContract
		{
			public IQueryable<int> Rows { get; } = null!;

			public PropertySelectors.PropertySelector Selector { get; } = null!;

			public IQueryShaper Shaper { get; } = null!;
		}

		private static HashSet<Type> ContractTypes()
		{
			var folder = Path.Combine(RepositoryRoot(), "src", "Steverzag.QueryShaper", "Contracts");
			var byName = QueryShaper.GetTypes().Where(t => !t.IsNested).ToLookup(t => t.Name);
			var types = new HashSet<Type>();
			foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
			{
				var declared = Declaration().Matches(File.ReadAllText(file)).ToList();
				Assert.True(declared.Count > 0, $"No type found in {file}.");
				foreach (Match match in declared)
				{
					var arity = match.Groups["generic"].Success ? match.Groups["generic"].Value.Count(c => c == ',') + 1 : 0;
					var name = arity == 0 ? match.Groups["name"].Value : $"{match.Groups["name"].Value}`{arity}";
					var type = Assert.Single(byName[name]);
					types.Add(type);
					foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
						types.Add(nested);
				}
			}
			return types;
		}

		// A top-level type: at most one tab of indentation, as in a namespace block or a file-scoped namespace.
		[GeneratedRegex(@"^\t?(?:public|internal)\s+(?:(?:sealed|abstract|static|readonly|partial)\s+)*(?:record\s+struct|record|class|struct|enum|interface)\s+(?<name>\w+)(?<generic><[^>]+>)?", RegexOptions.Multiline)]
		private static partial Regex Declaration();

		private static string RepositoryRoot()
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
			{
				if (File.Exists(Path.Combine(dir.FullName, "Steverzag.QueryShaper.sln")))
					return dir.FullName;
			}
			throw new InvalidOperationException("The repository root (Steverzag.QueryShaper.sln) wasn't found above the test's folder.");
		}

		private static List<string> Violations(IReadOnlyCollection<Type> contracts)
		{
			var violations = new List<string>();
			var followed = new Dictionary<Type, string?>();
			foreach (var contract in contracts)
			{
				foreach (var (where, used) in Surface(contract, includeAttributes: true))
				{
					foreach (var type in Parts(used))
					{
						var problem = Problem(type, contracts, followed);
						if (problem is not null)
							violations.Add($"{contract.FullName}.{where}: {problem}");
					}
				}
			}
			return violations.Distinct().ToList();
		}

		private static string? Problem(Type type, IReadOnlyCollection<Type> contracts, Dictionary<Type, string?> followed)
		{
			if (IsEngine(type))
				return $"exposes {type.Name}, an engine type";
			if (type.Assembly == QueryShaper)
				return contracts.Contains(type) ? null : $"uses {type.Name}, a QueryShaper type outside Contracts/";
			if (SharedGrammar.Contains(type))
				return null;
			if (type.Assembly.GetName().Name?.StartsWith("Steverzag.", StringComparison.Ordinal) == true)
				return Followed(type, followed) is { } chain ? $"reaches an engine type through {chain}" : null;
			return null;
		}

		// A type from another of our libraries: allowed unless its own public surface reaches an engine type.
		private static string? Followed(Type type, Dictionary<Type, string?> followed)
		{
			if (followed.TryGetValue(type, out var known))
				return known;
			followed[type] = null;
			string? found = null;
			foreach (var (where, used) in Surface(type, includeAttributes: false))
			{
				foreach (var part in Parts(used))
				{
					var rest = IsEngine(part) ? part.Name
						: part.Assembly.GetName().Name?.StartsWith("Steverzag.", StringComparison.Ordinal) == true && part != type ? Followed(part, followed) : null;
					if (rest is not null)
					{
						found = $"{type.Name}.{where} → {rest}";
						break;
					}
				}
				if (found is not null)
					break;
			}
			followed[type] = found;
			return found;
		}

		private static bool IsEngine(Type type)
			=> type.Namespace == typeof(Expression).Namespace
			|| type == typeof(IQueryable) || type == typeof(IQueryProvider) || type == typeof(IOrderedQueryable)
			|| (type.IsGenericType && type.GetGenericTypeDefinition() is var d && (d == typeof(IQueryable<>) || d == typeof(IOrderedQueryable<>)))
			|| type.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true;

		private static IEnumerable<(string Where, Type Used)> Surface(Type type, bool includeAttributes)
		{
			const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
			static bool Visible(MethodBase? m) => m is not null && (m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly);

			if (type.BaseType is { } baseType)
				yield return ("base type", baseType);
			foreach (var i in type.GetInterfaces())
				yield return ("interface", i);
			if (includeAttributes)
			{
				foreach (var attribute in type.GetCustomAttributesData())
				{
					foreach (var argument in attribute.ConstructorArguments)
					{
						if (argument.Value is Type t)
							yield return ($"[{attribute.AttributeType.Name}]", t);
					}
				}
			}
			foreach (var field in type.GetFields(Declared).Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
				yield return (field.Name, field.FieldType);
			foreach (var property in type.GetProperties(Declared).Where(p => Visible(p.GetMethod) || Visible(p.SetMethod)))
				yield return (property.Name, property.PropertyType);
			foreach (var method in type.GetMethods(Declared).Where(m => Visible(m) && !m.IsSpecialName || m.Name.StartsWith("op_", StringComparison.Ordinal) && m.IsPublic))
			{
				yield return (method.Name, method.ReturnType);
				foreach (var p in method.GetParameters())
					yield return ($"{method.Name}({p.Name})", p.ParameterType);
			}
			foreach (var constructor in type.GetConstructors(Declared).Where(Visible))
			{
				foreach (var p in constructor.GetParameters())
					yield return ($".ctor({p.Name})", p.ParameterType);
			}
		}

		private static IEnumerable<Type> Parts(Type type)
		{
			if (type.HasElementType)
			{
				foreach (var part in Parts(type.GetElementType()!))
					yield return part;
				yield break;
			}
			if (type.IsGenericParameter)
				yield break;
			yield return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
			if (type.IsGenericType)
			{
				foreach (var argument in type.GetGenericArguments())
				{
					foreach (var part in Parts(argument))
						yield return part;
				}
			}
		}
	}
}
