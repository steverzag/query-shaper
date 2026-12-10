namespace Steverzag.QueryShaper
{
	/// <summary>What a relation the server declared gives a row, as <see cref="FieldDescription.Relation"/> reports it.</summary>
	public enum RelationKind
	{
		/// <summary>A collection of the related rows, declared with <c>AddRelationMany</c>: offer aggregates after it.</summary>
		Many,

		/// <summary>A single related row or <see langword="null"/>, declared with <c>AddRelationOne</c>: offer its members.</summary>
		One,
	}
}
