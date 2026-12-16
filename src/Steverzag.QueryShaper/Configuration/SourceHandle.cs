namespace Steverzag.QueryShaper.Configuration
{
	/// <summary>
	/// A source registered with <c>AddSource(name, factory, out var source)</c>, to pass to <c>AddRelationMany</c> or
	/// <c>AddRelationOne</c> in the same store.
	/// </summary>
	/// <typeparam name="TDb">The store's database type.</typeparam>
	/// <typeparam name="T">The source type.</typeparam>
	public sealed class SourceHandle<TDb, T>
		where TDb : class
	{
		internal SourceHandle(NamedSource<TDb, T> source) => Source = source;

		internal NamedSource<TDb, T> Source { get; }
	}
}
