using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private DefaultQueryShaper In(NamedSource source)
		{
			if (source.Store == _store)
			{
				return this;
			}
			var options = source.Store is { } store ? _rootOptions.WithPreset(store.Preset) : _rootOptions;
			var policy = options.QueryPreset?.Policy is { IsAll: false } preset ? _appPolicy.And(preset) : _appPolicy;
			return new DefaultQueryShaper(this, policy, _context, options, _resolved, store: source.Store, switchStore: true);
		}

		private DefaultQueryShaper InStoreOf(IReadOnlyList<UnionBranch> branches)
		{
			NamedSource? first = null;
			for (var i = 0; i < branches.Count; i++)
			{
				if (branches[i]?.DataSource is not { Source: { } name } || _sources.Find(name) is not { } source)
					continue;
				if (first is null)
				{
					first = source;
				}
				else if (source.Store != first.Store)
				{
					throw new QueryRequestException($"{DataSourcePath}.union[{i}].dataSource.source",
						$"'{source.Name}' is {StoreText(source.Store)}, and '{first.Name}' {StoreText(first.Store)}: a union reads one store. Read them side by side in a blend.");
				}
			}
			return first is null ? this : In(first);
		}

		private DefaultQueryShaper InStoreOf(TableDataSource dataSource)
			=> dataSource is { Blend: null, RowSet: null, Union: { } branches } ? InStoreOf(branches)
				: dataSource.Source is { } name && _sources.Find(name) is { } source ? In(source) : this;

		private static string StoreText(Store? store) => store is null ? "in no store" : $"in the store '{store.Name}'";

		private void CheckAppSelectors()
		{
			var maps = _mapper is Mapper mapper ? mapper.All.ToList() : [];
			foreach (var type in maps.Select(m => m.In).Concat(_defaultOrders.Types).Distinct())
			{
				var stores = _sources.Stores.Where(store => _sources.All.Any(s => s.Store == store && s.ElementType == type)).ToList();
				List<(Store? Store, SelectorPolicy Policy)> presets = stores.Count > 0
					? [.. stores.Select(store => ((Store?)store, store.Preset?.Policy ?? SelectorPolicy.All))]
					: [(null, _options.QueryPreset?.Policy ?? SelectorPolicy.All)];
				foreach (var (store, policy) in presets.Where(p => !p.Policy.IsAll))
				{
					try
					{
						foreach (var map in maps.Where(m => m.In == type))
						{
							map.Under(policy);
						}
						_defaultOrders.For(type, policy);
					}
					catch (InvalidOperationException ex) when (store is not null)
					{
						throw new InvalidOperationException($"In the store '{store.Name}': {ex.Message}", ex);
					}
				}
			}
		}

		private void CheckStores()
		{
			if (_options.QueryPreset is null && _sources.Stores.Any())
			{
				if (_sources.Stores.FirstOrDefault(s => s.Preset is null) is { } bare)
				{
					throw new InvalidOperationException(
						$"The store '{bare.Name}' has no preset, and {nameof(QueryShaperOptions)}.{nameof(QueryShaperOptions.QueryPreset)} is null: give the store its database's preset, or new QueryPreset() for none.");
				}
				if (_sources.All.FirstOrDefault(s => s.Store is null) is { } outside)
				{
					throw new InvalidOperationException(
						$"The source '{outside.Name}' is in no store, and {nameof(QueryShaperOptions)}.{nameof(QueryShaperOptions.QueryPreset)} is null: add it to a store, or set {nameof(QueryShaperOptions.QueryPreset)}.");
				}
			}
			foreach (var store in _sources.Stores)
			{
				if (store.Preset is { IsStarted: false })
				{
					throw new InvalidOperationException(
						$"The preset of the store '{store.Name}' has startup steps that haven't run (such as MappedOnly<TDbContext>()); register the shaper with AddQueryShaper.");
				}
				if (store.Preset is { FoldAccents: null } && _search is BaseSearchConfiguration search
					&& _sources.All.FirstOrDefault(s => s.Store == store && search.IgnoresAccentsOn(s.ElementType)) is { } source)
				{
					throw new InvalidOperationException(
						$"The source '{source.Name}' has a search configured with ignoreAccents, but the preset of its store '{store.Name}' can't fold accents. Configure the search without ignoreAccents for this database.");
				}
			}
		}
	}
}
