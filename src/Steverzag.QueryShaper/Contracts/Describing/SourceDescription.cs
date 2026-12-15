namespace Steverzag.QueryShaper
{
	/// <summary>One named source a table request may name, as <see cref="IQueryShaper.DescribeSources(int)"/> lists it.</summary>
	public sealed class SourceDescription
	{
		internal SourceDescription(string name, string store, QueryDescription fields)
		{
			Name = name;
			Store = store;
			Fields = fields;
		}

		/// <summary>The name to send as <c>source</c>, as registered.</summary>
		public string Name { get; }

		/// <summary>
		/// The name of the store the source is registered in: its own, or its database type's when it has none. A union reads
		/// sources of one store; a blend reads sources of any.
		/// </summary>
		public string Store { get; }

		/// <summary>The source type's fields, under the shaper's selector policy and its store's preset, and the request caps.</summary>
		public QueryDescription Fields { get; }
	}
}
