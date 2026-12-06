using System.ComponentModel;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>
	/// A row of a join (decision 091): the rows so far on the left and one joined row on the right, nested left-deep, so
	/// three joins give <c>JoinRow&lt;JoinRow&lt;JoinRow&lt;Contact, WebVisit&gt;, Campaign&gt;, FormSubmission&gt;</c>. A request
	/// never names it: its aliases are rewritten to the pair's paths.
	/// </summary>
	/// <remarks>
	/// It is a struct, so a nested pair is never null and a selector reads through it without a null check. It is public
	/// because a join is queried through it, and hidden from IntelliSense because code doesn't use it.
	/// </remarks>
	/// <typeparam name="TLeft">The rows so far: the source's, or the pair of an earlier join.</typeparam>
	/// <typeparam name="TRight">The joined row, <see langword="null"/> on a left join's row with no match.</typeparam>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public struct JoinRow<TLeft, TRight>
	{
		/// <summary>The rows so far.</summary>
		public TLeft Left { get; init; }

		/// <summary>The joined row.</summary>
		public TRight Right { get; init; }
	}
}
