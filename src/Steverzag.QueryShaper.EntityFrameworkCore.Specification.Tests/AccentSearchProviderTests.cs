using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>A search on <see cref="Word.Text"/> that ignores accents and case.</summary>
	public sealed class AccentWordSearch : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
			=> builder.ConfigureSearch<Word>([nameof(Word.Text)], caseSensitive: false, ignoreAccents: true);
	}

	/// <summary>A search on <see cref="Word.Text"/> that ignores accents and compares case.</summary>
	public sealed class CaseSensitiveAccentWordSearch : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
			=> builder.ConfigureSearch<Word>([nameof(Word.Text)], caseSensitive: true, ignoreAccents: true);
	}

	/// <summary>A search on <see cref="Word.Text"/> that compares accents.</summary>
	public sealed class PlainWordSearch : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
			=> builder.ConfigureSearch<Word>([nameof(Word.Text)], caseSensitive: false);
	}

	/// <summary>A search written as an expression that folds accents itself.</summary>
	public sealed class ExpressionWordSearch : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
			=> builder.ConfigureSearch<Word>((w, s) => SearchText.FoldAccents(w.Text)!.ToLower().Contains(SearchText.FoldAccents(s)!));
	}

	/// <summary>
	/// <c>ignoreAccents: true</c> against a real database, through the provider's preset (decisions 067 and 097, Shapely
	/// Shop finding 8). PostgreSQL folds through <c>unaccent()</c>, SQL Server through a <c>_CS_AI</c> collation, and
	/// SQLite can't, so a shaper with such a search doesn't start there.
	/// </summary>
	public abstract class AccentSearchProviderTests<TFixture> : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// 1 "José Pérez", 2 "Anna Müller", 3 "Łódź", 4 "jose", 5 "ÑANDÚ", 6 "Straße", 7 "Ørsted"
		private readonly TFixture _fixture;

		protected AccentSearchProviderTests(TFixture fixture)
		{
			_fixture = fixture;
		}

		private bool Folds => _fixture.Preset.FoldAccents is not null;

		private IQueryShaper Shaper<TConfiguration>() where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection()
				.AddQueryShaper<TConfiguration>(o => o.QueryPreset = _fixture.Preset)
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();

		private int[] Search<TConfiguration>(string text) where TConfiguration : QueryShaperConfiguration, new()
		{
			using var context = _fixture.CreateContext();
			return [.. Shaper<TConfiguration>().Search(context.Words, text).Select(w => w.Id).OrderBy(id => id)];
		}

		private int[] Search(string text, bool caseSensitive = false)
			=> caseSensitive ? Search<CaseSensitiveAccentWordSearch>(text) : Search<AccentWordSearch>(text);

		[Fact]
		public void WithoutThePreset_EFCantTranslateTheFold()
		{
			using var context = _fixture.CreateContext();
			var exception = Assert.Throws<InvalidOperationException>(() =>
				context.Words.WhereSearch([nameof(Word.Text)], "jose", caseSensitive: false, ignoreAccents: true).ToList());
			Assert.Contains("could not be translated", exception.Message);
			Assert.Contains(nameof(SearchText.FoldAccents), exception.Message);
		}

		[Fact]
		public void WithoutTheFlag_AccentsAreCompared()
		{
			Assert.Equal([1, 4], Search<PlainWordSearch>("jos"));
			Assert.Empty(Search<PlainWordSearch>("muller"));
		}

		[Fact]
		public void OnAPresetThatCantFold_TheShaperDoesntStart()
		{
			if (Folds)
				return;

			var exception = Assert.Throws<InvalidOperationException>(() => Shaper<AccentWordSearch>());
			Assert.Contains("ignoreAccents", exception.Message);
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
		public void TheColumnIsFoldedInSql()
		{
			if (!Folds || _fixture.AccentFoldingSql is null)
				return;

			using var context = _fixture.CreateContext();
			var sql = Shaper<AccentWordSearch>().Search(context.Words, "ŁÓDŹ").ToQueryString();
			Assert.Contains(_fixture.AccentFoldingSql, sql);
		}

		[Fact]
		public void AnExpressionSearch_IsFoldedToo()
		{
			if (!Folds)
				return;

			Assert.Equal([2], Search<ExpressionWordSearch>("muller"));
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
}
