namespace Steverzag.QueryShaper
{
	/// <summary>One named source a table request may name, as <see cref="IQueryShaper.DescribeSources(int)"/> lists it.</summary>
	public sealed class SourceDescription
	{
		internal SourceDescription(string name, QueryDescription fields)
		{
			Name = name;
			Fields = fields;
		}

		/// <summary>The name to send as <c>source</c>, as registered.</summary>
		public string Name { get; }

		/// <summary>The source type's fields, under the shaper's selector policy, and the request caps.</summary>
		public QueryDescription Fields { get; }
	}
}
