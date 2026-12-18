using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// For a provider package whose database refuses one kind of <see cref="DateTime"/>: a rule for
	/// <see cref="QueryPreset.DateTimeKindOf"/> that also reads the model's columns. Set the preset's
	/// <see cref="QueryPreset.DateTimeKindOf"/> to its <see cref="Of"/>, and <see cref="QueryPreset.ComparableDateTime"/> to its
	/// <see cref="Comparable"/> if it has one. <c>MappedOnly</c> gives both the model.
	/// </summary>
	public interface IDateTimeKinds
	{
		/// <summary>Returns a rule that also knows the columns of <paramref name="model"/>.</summary>
		/// <param name="model">The model <c>MappedOnly</c> reads.</param>
		/// <returns>A new rule; this one is unchanged.</returns>
		IDateTimeKinds With(IModel model);

		/// <summary>The kind the database compares a field with.</summary>
		/// <param name="field">The field's expression.</param>
		/// <returns>The kind, or <see langword="null"/> when either works or the field isn't known.</returns>
		DateTimeKind? Of(Expression field);

		/// <summary>
		/// The form of a field the database can compare with a value and read back right, for <see cref="QueryPreset.ComparableDateTime"/>.
		/// The field itself by default.
		/// </summary>
		/// <param name="field">The field's expression.</param>
		/// <returns>An expression of the same type that gives the same moment.</returns>
		Expression Comparable(Expression field) => field;
	}
}
