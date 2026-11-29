using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Steverzag.QueryShaper.Filtering;
using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal sealed class AccentInsensitiveSearchInterceptor : IQueryExpressionInterceptor
	{
		public const string SqlServerCollation = "Latin1_General_100_CS_AI";

		public static AccentInsensitiveSearchInterceptor Instance { get; } = new();

		private AccentInsensitiveSearchInterceptor() { }

		private static readonly MethodInfo FoldAccents = typeof(SearchText).GetMethod(nameof(SearchText.FoldAccents))!;

		// A constant, as EF's parameter extraction, which has already run, would have left it.
		private static readonly Expression EfFunctions = Expression.Constant(EF.Functions, typeof(DbFunctions));

		public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
			=> eventData.Context?.Database.ProviderName switch
			{
				ProviderNames.PostgreSql => new Rewriter(PostgreSqlUnaccent).Visit(queryExpression),
				ProviderNames.SqlServer => new Rewriter(SqlServerCollate).Visit(queryExpression),
				ProviderNames.Sqlite => new Rewriter(SqliteUnsupported).Visit(queryExpression),
				_ => queryExpression,
			};

		private static readonly Lazy<MethodInfo> Unaccent = new(() =>
			Type.GetType("Microsoft.EntityFrameworkCore.NpgsqlFullTextSearchDbFunctionsExtensions, Npgsql.EntityFrameworkCore.PostgreSQL")
				?.GetMethod("Unaccent", [typeof(DbFunctions), typeof(string)])
			?? throw new InvalidOperationException("UseAccentInsensitiveSearch found the PostgreSQL provider, but not its EF.Functions.Unaccent(string)."));

		private static readonly Lazy<MethodInfo> Collate = new(() =>
			Type.GetType("Microsoft.EntityFrameworkCore.RelationalDbFunctionsExtensions, Microsoft.EntityFrameworkCore.Relational")
				?.GetMethod("Collate")?.MakeGenericMethod(typeof(string))
			?? throw new InvalidOperationException("UseAccentInsensitiveSearch found the SQL Server provider, but not EF.Functions.Collate."));

		private static Expression PostgreSqlUnaccent(Expression text) => Expression.Call(Unaccent.Value, EfFunctions, text);

		private static Expression SqlServerCollate(Expression text)
			=> Expression.Call(Collate.Value, EfFunctions, text, Expression.Constant(SqlServerCollation));

		private static Expression SqliteUnsupported(Expression text)
			=> throw new NotSupportedException(
				"An accent-insensitive search (ignoreAccents: true) can't run on SQLite, which has no function to remove accents. " +
				"Configure the search without ignoreAccents for SQLite.");

		private sealed class Rewriter(Func<Expression, Expression> fold) : ExpressionVisitor
		{
			protected override Expression VisitMethodCall(MethodCallExpression node)
				=> node.Method == FoldAccents ? fold(Visit(node.Arguments[0])) : base.VisitMethodCall(node);
		}
	}
}
