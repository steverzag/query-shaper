using Microsoft.EntityFrameworkCore;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// <c>ignoreAccents: true</c> against a real database, with and without <c>UseAccentInsensitiveSearch</c> (decision 067,
	/// Shapely Shop finding 8). PostgreSQL folds through <c>unaccent()</c>, SQL Server through a <c>_CS_AI</c> collation, and
	/// SQLite can't.
	/// </summary>
	public abstract class AccentSearchProviderTests<TFixture> : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// 1 "José Pérez", 2 "Anna Müller", 3 "Łódź", 4 "jose", 5 "ÑANDÚ", 6 "Straße", 7 "Ørsted"
		private readonly TFixture _fixture;

		protected AccentSearchProviderTests(TFixture fixture)
		{
			_fixture = fixture;
			if (fixture.Provider == Provider.PostgreSql)
			{
				using var context = fixture.CreateContext();
				context.Database.ExecuteSqlRaw("CREATE EXTENSION IF NOT EXISTS unaccent");
			}
		}

		protected abstract bool Folds { get; }

		private MomentContext WithSearch() => _fixture.CreateContext(o => o.UseAccentInsensitiveSearch());

		private static int[] Ids(MomentContext context, string text, bool caseSensitive = false)
		{
			using (context)
			{
				return [.. context.Words.ApplyBaseFilter([nameof(Word.Text)], text, caseSensitive, ignoreAccents: true).Select(w => w.Id).OrderBy(id => id)];
			}
		}

		private int[] Search(string text, bool caseSensitive = false) => Ids(WithSearch(), text, caseSensitive);

		[Fact]
		public void WithoutTheInterceptor_EFCantTranslateTheFold()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => Ids(_fixture.CreateContext(), "jose"));
			Assert.Contains("could not be translated", exception.Message);
			Assert.Contains(nameof(SearchText.FoldAccents), exception.Message);
		}

		[Fact]
		public void WithoutTheFlag_AccentsAreCompared_AndTheInterceptorChangesNothing()
		{
			using var context = WithSearch();
			Assert.Equal([1, 4], context.Words.ApplyBaseFilter([nameof(Word.Text)], "jos").Select(w => w.Id).OrderBy(id => id).ToArray());
			Assert.Empty(context.Words.ApplyBaseFilter([nameof(Word.Text)], "muller").Select(w => w.Id).ToArray());
		}

		[Fact]
		public void OnSqlite_TheSearchIsNotSupported()
		{
			if (Folds)
				return;

			var exception = Assert.Throws<NotSupportedException>(() => Search("jose"));
			Assert.Contains("SQLite", exception.Message);
		}

		[Fact]
		public void TheTextWithoutAccents_FindsTheRowsWithThem()
		{
			if (!Folds)
				return;

			Assert.Equal([1, 4], Search("jose"));
			Assert.Equal([2], Search("muller"));
			Assert.Equal([1], Search("perez"));
		}

		[Fact]
		public void TheTextWithAccents_FindsTheRowsWithout()
		{
			if (!Folds)
				return;

			Assert.Equal([1, 4], Search("josé"));
			Assert.Equal([2], Search("mûller"));
		}

		[Fact]
		public void CaseIsIgnored_ByDefault()
		{
			if (!Folds)
				return;

			Assert.Equal([1, 4], Search("JOSE"));
			Assert.Equal([5], Search("nandu"));
			Assert.Equal([5], Search("Ñandú"));
		}

		[Fact]
		public void CaseSensitive_ComparesCase()
		{
			if (!Folds)
				return;

			Assert.Equal([4], Search("jose", caseSensitive: true));
			Assert.Equal([1], Search("Jose", caseSensitive: true));
			Assert.Equal([5], Search("NANDU", caseSensitive: true));
			Assert.Empty(Search("nandu", caseSensitive: true));
		}

		// The search text is folded in .NET (EF evaluates the call on a parameter), the column by the database: unaccent()
		// and the _AI collation fold these as SearchText does.
		[Fact]
		public void LettersThatDontDecompose_AreFoldedOnBothSides()
		{
			if (!Folds)
				return;

			Assert.Equal([3], Search("lodz"));
			Assert.Equal([3], Search("ŁÓDŹ"));
			Assert.Equal([7], Search("orsted"));
			Assert.Equal([7], Search("ørsted"));
			Assert.Equal([6], Search("strasse"));
			Assert.Equal([6], Search("straße"));
		}

		[Fact]
		public void TheColumnIsFoldedInSql_TheTextIsSentFolded()
		{
			if (!Folds)
				return;

			using var context = WithSearch();
			var sql = context.Words.ApplyBaseFilter([nameof(Word.Text)], "ŁÓDŹ", false, true).ToQueryString();
			Assert.Contains(_fixture.Provider == Provider.PostgreSql ? "unaccent(w.\"Text\")" : "COLLATE Latin1_General_100_CS_AI", sql);
			Assert.Contains("'%LODZ%'", sql);
			Assert.Contains("'%lodz%'", sql);
		}

		[Fact]
		public void AConfiguredSearch_RunsThroughTheInterceptor()
		{
			if (!Folds)
				return;

			var configuration = new BaseSearchConfiguration().Configure<Word>([nameof(Word.Text)], caseSensitive: false, ignoreAccents: true);
			using var context = WithSearch();
			Assert.Equal([1, 4], context.Words.ApplyBaseFilter("JOSÉ", configuration).Select(w => w.Id).OrderBy(id => id).ToArray());
		}

		[Fact]
		public void AnExpressionSearch_CanUseTheFoldToo()
		{
			if (!Folds)
				return;

			using var context = WithSearch();
			var search = "muller";
			Assert.Equal([2], context.Words.Where(w => SearchText.FoldAccents(w.Text)!.ToLower().Contains(SearchText.FoldAccents(search)!)).Select(w => w.Id).ToArray());
		}

		[Fact]
		public void LikeWildcardsInTheText_AreLiteral()
		{
			if (!Folds)
				return;

			Assert.Empty(Search("j%z"));
			Assert.Empty(Search("_ose"));
		}
	}

	public sealed class SqliteAccentSearchTests(SqliteFixture fixture) : AccentSearchProviderTests<SqliteFixture>(fixture)
	{
		protected override bool Folds => false;
	}

	public sealed class SqlServerAccentSearchTests(SqlServerFixture fixture) : AccentSearchProviderTests<SqlServerFixture>(fixture)
	{
		protected override bool Folds => true;
	}

	public sealed class PostgreSqlAccentSearchTests(PostgreSqlFixture fixture) : AccentSearchProviderTests<PostgreSqlFixture>(fixture)
	{
		protected override bool Folds => true;
	}
}
