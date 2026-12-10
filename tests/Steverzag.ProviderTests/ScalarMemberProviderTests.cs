using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Xunit.Abstractions;
using SelectorPolicy = Steverzag.PropertySelectors.SelectorPolicy;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// The members of the other scalar columns (<see cref="Guid"/>, <see cref="decimal"/>, <see cref="string"/>), filtered
	/// with <c>member == value</c> like <see cref="MemberProbe"/>. Each provider preset must allow exactly the members that
	/// pass, and <see cref="SelectorPolicy.Portable"/> only members that pass. A <c>byte[]</c> is read as a collection, so its
	/// members (<c>Blob.Length</c>) don't parse.
	/// </summary>
	public abstract class ScalarMemberProviderTests<TFixture>(TFixture fixture, ITestOutputHelper output) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly string[] Columns = [nameof(Scalar.Code), nameof(Scalar.Amount), nameof(Scalar.MaybeAmount), nameof(Scalar.Text)];

		private static IEnumerable<(Type Type, PropertyInfo Member, string Selector)> Selectors()
			=> from column in Columns
			   let type = Nullable.GetUnderlyingType(typeof(Scalar).GetProperty(column)!.PropertyType) ?? typeof(Scalar).GetProperty(column)!.PropertyType
			   from member in MemberProbe.Members(type)
			   select (type, member, $"{column}.{member.Name}");

		private ProbeOutcome Run(string selectorText)
		{
			try
			{
				PropertySelector<Scalar> selector = selectorText;
				var parameter = Expression.Parameter(typeof(Scalar), "s");
				var body = SelectorExpressions.CreateMemberAccess(parameter, selector);
				var read = Expression.Lambda<Func<Scalar, object?>>(Expression.Convert(body, typeof(object)), parameter).Compile();

				using var context = fixture.CreateContext();
				foreach (var group in fixture.Scalars.GroupBy(read))
				{
					var expected = group.Select(s => s.Id).Order().ToList();
					var value = Expression.Constant(group.Key, body.Type);
					var where = Expression.Lambda<Func<Scalar, bool>>(Expression.Equal(body, value), parameter);
					var actual = context.Scalars.Where(where).Select(s => s.Id).OrderBy(id => id).ToList();
					if (!actual.SequenceEqual(expected))
						return ProbeOutcome.WrongRows;
				}

				return ProbeOutcome.Ok;
			}
			catch (InvalidOperationException ex) when (ex.Message.Contains("could not be translated"))
			{
				return ProbeOutcome.NotTranslated;
			}
			catch (Exception)
			{
				return ProbeOutcome.Error;
			}
		}

		[Fact]
		public void TheProviderPreset_AllowsExactlyTheMembersThatPass()
		{
			using var context = fixture.CreateContext();
			var preset = ProviderMemberFilters.For(context);
			var mismatches = Selectors()
				.GroupBy(s => (s.Type, s.Member))
				.Select(g => (g.Key.Type, g.Key.Member, Passes: g.All(s => Run(s.Selector) == ProbeOutcome.Ok)))
				.Where(m => m.Passes != preset.Allows(m.Type, m.Member))
				.Select(m => $"{m.Type.Name}.{m.Member.Name}: {(m.Passes ? "passes but is hidden" : "is allowed but fails")}")
				.ToList();

			Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
		}

		[Fact]
		public void Portable_AllowsOnlyMembersThatPass()
		{
			var failures = Selectors()
				.Where(s => SelectorPolicy.Portable.Allows(s.Type, s.Member))
				.Select(s => (s.Selector, Outcome: Run(s.Selector)))
				.Where(r => r.Outcome != ProbeOutcome.Ok)
				.Select(r => $"{r.Selector}: {r.Outcome}")
				.ToList();

			Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
		}

		[Fact]
		public void Report()
		{
			foreach (var (_, _, selector) in Selectors())
				output.WriteLine($"SCALAR|{fixture.Provider}|{selector}|{Run(selector)}");
		}
	}

	public sealed class SqliteScalarMemberTests(SqliteFixture fixture, ITestOutputHelper output) : ScalarMemberProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqlServerScalarMemberTests(SqlServerFixture fixture, ITestOutputHelper output) : ScalarMemberProviderTests<SqlServerFixture>(fixture, output);

	public sealed class PostgreSqlScalarMemberTests(PostgreSqlFixture fixture, ITestOutputHelper output) : ScalarMemberProviderTests<PostgreSqlFixture>(fixture, output);
}
