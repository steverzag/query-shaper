using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.ProviderTests.Infrastructure;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Decision 093.7's provider probe for the casts: what text to number, number to number and number to text translate
	/// to and return per provider, next to LINQ to Objects. Report only; the casts are designed from its output.
	/// </summary>
	public abstract class CastProbeProviderTests<TFixture>(TFixture fixture, ITestOutputHelper output) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly string[] Texts = ["12", "-7", " 12 ", "+5", "1.5", "1,5", "1e3", "0x1F", "n/a", "", "99999999999", "12abc"];

		private static readonly double[] Doubles = [2.7, -2.7, 2.5, 3.5, 0.1, 1e20, 3e9, 1234567.891, 123456.7, 0.123456789, 1.0 / 3];

		private static readonly decimal[] Decimals = [2.7m, -2.7m, 2.5m, 3.5m, 1.50m, 12345678.125m];

		private string Run<T>(Expression<Func<Scalar, T>> selector, int id = 1)
		{
			string Show(object? value) => value switch
			{
				null => "null",
				string s => $"\"{s}\"",
				IFormattable f => $"{f.ToString(null, System.Globalization.CultureInfo.InvariantCulture)} ({value.GetType().Name})",
				_ => value.ToString()!,
			};
			string server;
			try
			{
				using var context = fixture.CreateContext();
				server = Show(context.Scalars.Where(s => s.Id == id).GroupBy(selector).Select(g => g.Key).First());
			}
			catch (Exception ex)
			{
				var inner = ex.InnerException ?? ex;
				server = $"{ex.GetType().Name}/{inner.GetType().Name}: {inner.Message.Split('\n')[0].Trim()}";
			}
			string objects;
			try
			{
				objects = Show(selector.Compile()(fixture.Scalars.Single(s => s.Id == id)));
			}
			catch (Exception ex)
			{
				objects = $"{ex.GetType().Name}";
			}
			return $"{server}|L2O {objects}";
		}

		private void Line(string cast, string input, string result) => output.WriteLine($"CAST|{fixture.Provider}|{cast}|{input}|{result}");

		[Fact]
		public void TextToNumber()
		{
			foreach (var t in Texts)
			{
				Line("int.Parse", t, Run(s => int.Parse(s.Text.Substring(0, 0) + t)));
				Line("Convert.ToInt32(string)", t, Run(s => Convert.ToInt32(s.Text.Substring(0, 0) + t)));
				Line("long.Parse", t, Run(s => long.Parse(s.Text.Substring(0, 0) + t)));
				Line("Convert.ToInt64(string)", t, Run(s => Convert.ToInt64(s.Text.Substring(0, 0) + t)));
				Line("decimal.Parse", t, Run(s => decimal.Parse(s.Text.Substring(0, 0) + t)));
				Line("Convert.ToDecimal(string)", t, Run(s => Convert.ToDecimal(s.Text.Substring(0, 0) + t)));
				Line("double.Parse", t, Run(s => double.Parse(s.Text.Substring(0, 0) + t)));
				Line("Convert.ToDouble(string)", t, Run(s => Convert.ToDouble(s.Text.Substring(0, 0) + t)));
			}
		}

		[Fact]
		public void NumberToNumber()
		{
			foreach (var d in Doubles)
			{
				Line("(int)double", $"{d}", Run(s => (int)(s.Real * 0 + d)));
				Line("Convert.ToInt32(double)", $"{d}", Run(s => Convert.ToInt32(s.Real * 0 + d)));
				Line("(long)double", $"{d}", Run(s => (long)(s.Real * 0 + d)));
				Line("(decimal)double", $"{d}", Run(s => (decimal)(s.Real * 0 + d)));
				Line("Convert.ToDecimal(double)", $"{d}", Run(s => Convert.ToDecimal(s.Real * 0 + d)));
			}
			foreach (var m in Decimals)
			{
				Line("(int)decimal", $"{m}", Run(s => (int)(s.Amount * 0 + m)));
				Line("Convert.ToInt32(decimal)", $"{m}", Run(s => Convert.ToInt32(s.Amount * 0 + m)));
				Line("(double)decimal", $"{m}", Run(s => (double)(s.Amount * 0 + m)));
			}
			Line("(int)long", "9000000000", Run(s => (int)s.Big));
			Line("Convert.ToInt32(long)", "9000000000", Run(s => Convert.ToInt32(s.Big)));
			Line("(double)int", "10", Run(s => (double)s.Number));
			Line("(decimal)int", "10", Run(s => (decimal)s.Number));
			Line("(int)float", "2.5", Run(s => (int)s.Single));
		}

		private void Sql<T>(string name, Expression<Func<Scalar, T>> selector)
		{
			try
			{
				using var context = fixture.CreateContext();
				var sql = context.Scalars.GroupBy(selector).Select(g => g.Key).ToQueryString();
				Line("SQL", name, string.Join(" ", sql.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)));
			}
			catch (InvalidOperationException)
			{
				Line("SQL", name, "not translated");
			}
		}

		[Fact]
		public void TheSql()
		{
			Sql("Convert.ToInt32(string)", s => Convert.ToInt32(s.Text));
			Sql("Convert.ToDecimal(string)", s => Convert.ToDecimal(s.Text));
			Sql("Convert.ToDouble(string)", s => Convert.ToDouble(s.Text));
			Sql("(int)double", s => (int)s.Real);
			Sql("(int)decimal", s => (int)s.Amount);
			Sql("(decimal)double", s => (decimal)s.Real);
			Sql("double.ToString", s => s.Real.ToString());
			Sql("decimal.ToString", s => s.Amount.ToString());
		}

		[Fact]
		public void NumberToText()
		{
			Line("int.ToString", "10", Run(s => s.Number.ToString()));
			Line("long.ToString", "9000000000", Run(s => s.Big.ToString()));
			Line("decimal.ToString", "10.5 column", Run(s => s.Amount.ToString()));
			Line("decimal.ToString", "-0.75 column", Run(s => s.Amount.ToString(), id: 3));
			Line("decimal?.ToString", "null", Run(s => s.MaybeAmount.ToString(), id: 3));
			Line("double.ToString", "10.25 column", Run(s => s.Real.ToString()));
			Line("float.ToString", "2.5 column", Run(s => s.Single.ToString()));
			Line("bool.ToString", "true", Run(s => s.Flag.ToString()));
			Line("Convert.ToString(decimal)", "10.5 column", Run(s => Convert.ToString(s.Amount)));
			Line("Convert.ToString(int)", "10", Run(s => Convert.ToString(s.Number)));
			foreach (var d in Doubles)
			{
				Line("double.ToString", $"{d}", Run(s => (s.Real * 0 + d).ToString()));
			}
			foreach (var m in Decimals)
			{
				Line("decimal.ToString", $"{m}", Run(s => (s.Amount * 0 + m).ToString()));
			}
		}
	}

	public sealed class SqliteCastProbeTests(SqliteFixture fixture, ITestOutputHelper output) : CastProbeProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqlServerCastProbeTests(SqlServerFixture fixture, ITestOutputHelper output) : CastProbeProviderTests<SqlServerFixture>(fixture, output);

	public sealed class PostgreSqlCastProbeTests(PostgreSqlFixture fixture, ITestOutputHelper output) : CastProbeProviderTests<PostgreSqlFixture>(fixture, output);
}
