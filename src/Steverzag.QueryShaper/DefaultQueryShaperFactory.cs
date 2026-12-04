using Microsoft.Extensions.Options;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal sealed class DefaultQueryShaperFactory(IMapper mapper, IBaseSearchConfiguration search, DefaultOrderConfiguration defaultOrders, IOptions<QueryShaperOptions> options)
		: IQueryShaperFactory
	{
		private readonly DefaultQueryShaper _basis = new(mapper, search, defaultOrders, options);

		public IQueryShaper Create(MemberFilter memberFilter) => _basis.WithMemberFilter(memberFilter);
	}
}
