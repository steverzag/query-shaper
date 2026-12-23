using System.Text.Json.Serialization;
using Steverzag.QueryShaper.Serialization;

namespace Steverzag.QueryShaper
{
	/// <summary>Whether a page counts all the rows. It's written by name in JSON, as <c>page.countMode</c>.</summary>
	[JsonConverter(typeof(NameOnlyEnumConverter<CountMode>))]
	public enum CountMode
	{
		/// <summary>The total is exact. The rows are counted, unless the page read already gives the total.</summary>
		Exact,

		/// <summary>
		/// The rows are never counted. The total is the number of rows known so far, a minimum, and the page's
		/// <c>HasExactCount</c> says whether it's all of them. Whether a page follows is always right.
		/// </summary>
		None
	}
}
