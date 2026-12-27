using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Errors;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A client request is invalid. <see cref="IQueryShaper"/> reports every error in a request with this type, whatever
	/// the part, so a server can map it alone to a 400.
	/// </summary>
	/// <remarks>The message is <see cref="Path"/> and <see cref="Detail"/>, such as <c>filters[1].field: Property 'Pric' was not found on type 'Product'.</c></remarks>
	public sealed class QueryRequestException : Exception
	{
		/// <summary>Initializes the exception.</summary>
		/// <param name="path">Where the error is, such as <c>filters[1].field</c>, or an empty string for the whole input.</param>
		/// <param name="detail">What is wrong, without the path.</param>
		/// <param name="innerException">The original error, if any.</param>
		public QueryRequestException(string path, string detail, Exception? innerException = null)
			: this(innerException, path, HiddenHints.Remove(detail, innerException))
		{
		}

		private QueryRequestException(Exception? innerException, string path, string detail)
			: base(path.Length == 0 ? detail : $"{path}: {detail}", innerException)
		{
			Path = path;
			Detail = detail;
			SelectorCode = (innerException as SelectorParseException)?.Code;
		}

		/// <summary>Initializes the exception for a value that can't be computed.</summary>
		/// <param name="path">Where the error is, or an empty string for the whole input.</param>
		/// <param name="detail">What is wrong, without the path.</param>
		/// <param name="dataError">What the computation ran into.</param>
		/// <param name="innerException">The original error, if any.</param>
		public QueryRequestException(string path, string detail, DataError dataError, Exception? innerException = null)
			: this(path, detail, innerException) => DataError = dataError;

		/// <summary>
		/// Where the error is, relative to what the method received: <c>filters[1].filters[0].field</c> from
		/// <see cref="IQueryShaper.Query{T}"/>, <c>[1].filters[0].field</c> from <see cref="IQueryShaper.Filter{T}"/>.
		/// </summary>
		public string Path { get; }

		/// <summary>What is wrong, without the path.</summary>
		public string Detail { get; }

		/// <summary>
		/// The kind of error in a selector, for a client that acts on it or shows its own text; <c>null</c> when the error isn't in a
		/// selector, such as a filter's value, a limit or the page.
		/// </summary>
		/// <remarks>
		/// A member the policy hides is <see cref="SelectorErrorCode.UnknownProperty"/>, as one that doesn't exist. A new version may add
		/// values, so treat one you don't know as <see cref="SelectorErrorCode.Other"/>.
		/// </remarks>
		public SelectorErrorCode? SelectorCode { get; internal init; }

		/// <summary>
		/// What the read ran into when the request is well formed and a value it asks for can't be computed, such as
		/// <see cref="QueryShaper.DataError.Overflow"/>; <c>null</c> for any other error.
		/// </summary>
		/// <remarks>It can depend on the rows, so the same request can work on other data. A new version may add values.</remarks>
		public DataError? DataError { get; internal init; }

		/// <summary>Returns the same error with its path placed under a parent, for code that passes part of a request on.</summary>
		/// <param name="parent">The parent's path, such as <c>page</c>.</param>
		/// <returns>A new exception: <c>size</c> under <c>page</c> becomes <c>page.size</c>, and <c>[0]</c> under <c>filters</c> becomes <c>filters[0]</c>.</returns>
		public QueryRequestException Within(string parent)
			=> With(Join(parent, Path), Detail);

		internal QueryRequestException With(string path, string detail) => new(path, detail, InnerException) { SelectorCode = SelectorCode, DataError = DataError };

		private static string Join(string parent, string child) => child switch
		{
			"" => parent,
			_ when child.StartsWith('[') => parent + child,
			_ => parent + "." + child,
		};
	}
}
