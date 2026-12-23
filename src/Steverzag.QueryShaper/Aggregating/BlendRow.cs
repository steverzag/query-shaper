using System.Diagnostics.CodeAnalysis;

namespace Steverzag.QueryShaper
{
	internal struct BlendRow<TLeft, TRight>
	{
		[MaybeNull]
		public TLeft Left { get; init; }

		[MaybeNull]
		public TRight Right { get; init; }
	}
}
