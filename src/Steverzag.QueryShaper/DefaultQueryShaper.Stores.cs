using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		public IQueryShaper InStore<TDb>()
			where TDb : class
			=> Pick(_sources.StoreOf(typeof(TDb)));

		public IQueryShaper InStore(string name)
		{
			ArgumentNullException.ThrowIfNull(name);
			return Pick(_sources.StoreOf(name));
		}

		public string? PresetHint(Type rowType)
		{
			ArgumentNullException.ThrowIfNull(rowType);
			if (_store is not null || _options.QueryPreset is not null || _sources.StoresOf(rowType) is not { Count: > 0 } stores)
				return null;

			var row = TypeDisplay.Name(rowType);
			var which = stores is [var only]
				? $"The store '{only.Name}' has a source of {row}: to use its preset, call InStore(\"{only.Name}\"){BindingOf(only)}."
				: $"The stores {string.Join(", ", stores.Select(s => $"'{s.Name}'"))} have sources of {row}: to use one's preset, call InStore with its name.";
			return $"This query of {row} ran with no preset, so nothing checked what the database can run. {which} For every query in no store, set {nameof(QueryShaperOptions)}.{nameof(QueryShaperOptions.QueryPreset)}.";
		}

		private string BindingOf(Store store)
			=> store.ContextType == store.DatabaseType && _sources.Stores.Count(s => s.DatabaseType == store.DatabaseType) == 1
				? $", or WithContext with its {TypeDisplay.Name(store.DatabaseType)}"
				: string.Empty;

		private DefaultQueryShaper Pick(Store store) => _storePicked && store == _store ? this : In(store, _context, pick: true);

		private DefaultQueryShaper In(NamedSource source) => source.Store == _store ? this : In(source.Store, _context);

		private DefaultQueryShaper In(Store? store, object? context, bool pick = false)
		{
			var options = store is null ? _rootOptions : _rootOptions.WithPreset(store.Preset);
			return new DefaultQueryShaper(this, RequestPolicy(_appPolicy, options.QueryPreset), context, options, store: store, switchStore: true, pickStore: pick);
		}

		private static SelectorPolicy RequestPolicy(SelectorPolicy app, QueryPreset? preset)
		{
			var policy = app.And(NullValues.Settled).And(WholeRows.DistinctRefused);
			return preset is null ? policy : policy.And(preset.Policy);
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
						$"'{source.Name}' is in the store '{source.Store.Name}', and '{first.Name}' in the store '{first.Store.Name}': a union reads one store. Read them side by side in a blend.");
				}
			}
			return first is null ? this : In(first);
		}

		private DefaultQueryShaper InStoreOf(TableDataSource dataSource)
			=> dataSource is { Blend: null, RowSet: null, Union: { } branches } ? InStoreOf(branches)
				: dataSource.Source is { } name && _sources.Find(name) is { } source ? In(source) : this;

		private void CheckAppSelectors()
		{
			var maps = _mapper is Mapper mapper ? mapper.All.ToList() : [];
			foreach (var type in maps.Select(m => m.In).Concat(_defaultOrders.Types).Distinct())
			{
				var stores = _sources.StoresOf(type);
				List<(Store? Store, SelectorPolicy Policy)> presets = stores.Count > 0
					? [.. stores.Select(store => ((Store?)store, _sources.AppPolicy(store.Preset)))]
					: [(null, _sources.AppPolicy(_options.QueryPreset))];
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
			_sources.CheckOverrides(_options.QueryPreset, $"The {nameof(QueryShaperOptions.QueryPreset)}");
			foreach (var store in _sources.Stores)
			{
				if (store.Preset is { IsStarted: false })
				{
					throw new InvalidOperationException(
						$"The preset of the store '{store.Name}' has startup steps that haven't run (such as MappedOnly<TDbContext>()); register the shaper with AddQueryShaper.");
				}
				_sources.CheckOverrides(store.Preset, $"The preset of the store '{store.Name}'");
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
