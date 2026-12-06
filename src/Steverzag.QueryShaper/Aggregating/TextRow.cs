using System.ComponentModel;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>
	/// The row of a row set (decision 093): the text an app hands over through <c>AddRowSets</c>, one numbered slot per
	/// column. A request names the columns by the app's names, and each name resolves to one slot.
	/// </summary>
	/// <remarks>It is public because a row set is queried through it, and hidden from IntelliSense because code doesn't use it.</remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public sealed class TextRow
	{
		/// <summary>The slots: 64, the largest <see cref="QueryShaperOptions.MaxRowSetColumns"/>.</summary>
		public const int SlotsPerType = 64;

		private readonly string?[] _values;

		internal TextRow(int index, string?[] values)
		{
			Index = index;
			_values = values;
		}

		/// <summary>The row's position in the row set, 0-based: the last tie-breaker of every order.</summary>
		public int Index { get; }

		internal string? Slot(int slot) => slot < _values.Length ? _values[slot] : null;

		/// <summary>A column.</summary>
		public string? S0 => Slot(0);
		/// <summary>A column.</summary>
		public string? S1 => Slot(1);
		/// <summary>A column.</summary>
		public string? S2 => Slot(2);
		/// <summary>A column.</summary>
		public string? S3 => Slot(3);
		/// <summary>A column.</summary>
		public string? S4 => Slot(4);
		/// <summary>A column.</summary>
		public string? S5 => Slot(5);
		/// <summary>A column.</summary>
		public string? S6 => Slot(6);
		/// <summary>A column.</summary>
		public string? S7 => Slot(7);
		/// <summary>A column.</summary>
		public string? S8 => Slot(8);
		/// <summary>A column.</summary>
		public string? S9 => Slot(9);
		/// <summary>A column.</summary>
		public string? S10 => Slot(10);
		/// <summary>A column.</summary>
		public string? S11 => Slot(11);
		/// <summary>A column.</summary>
		public string? S12 => Slot(12);
		/// <summary>A column.</summary>
		public string? S13 => Slot(13);
		/// <summary>A column.</summary>
		public string? S14 => Slot(14);
		/// <summary>A column.</summary>
		public string? S15 => Slot(15);
		/// <summary>A column.</summary>
		public string? S16 => Slot(16);
		/// <summary>A column.</summary>
		public string? S17 => Slot(17);
		/// <summary>A column.</summary>
		public string? S18 => Slot(18);
		/// <summary>A column.</summary>
		public string? S19 => Slot(19);
		/// <summary>A column.</summary>
		public string? S20 => Slot(20);
		/// <summary>A column.</summary>
		public string? S21 => Slot(21);
		/// <summary>A column.</summary>
		public string? S22 => Slot(22);
		/// <summary>A column.</summary>
		public string? S23 => Slot(23);
		/// <summary>A column.</summary>
		public string? S24 => Slot(24);
		/// <summary>A column.</summary>
		public string? S25 => Slot(25);
		/// <summary>A column.</summary>
		public string? S26 => Slot(26);
		/// <summary>A column.</summary>
		public string? S27 => Slot(27);
		/// <summary>A column.</summary>
		public string? S28 => Slot(28);
		/// <summary>A column.</summary>
		public string? S29 => Slot(29);
		/// <summary>A column.</summary>
		public string? S30 => Slot(30);
		/// <summary>A column.</summary>
		public string? S31 => Slot(31);
		/// <summary>A column.</summary>
		public string? S32 => Slot(32);
		/// <summary>A column.</summary>
		public string? S33 => Slot(33);
		/// <summary>A column.</summary>
		public string? S34 => Slot(34);
		/// <summary>A column.</summary>
		public string? S35 => Slot(35);
		/// <summary>A column.</summary>
		public string? S36 => Slot(36);
		/// <summary>A column.</summary>
		public string? S37 => Slot(37);
		/// <summary>A column.</summary>
		public string? S38 => Slot(38);
		/// <summary>A column.</summary>
		public string? S39 => Slot(39);
		/// <summary>A column.</summary>
		public string? S40 => Slot(40);
		/// <summary>A column.</summary>
		public string? S41 => Slot(41);
		/// <summary>A column.</summary>
		public string? S42 => Slot(42);
		/// <summary>A column.</summary>
		public string? S43 => Slot(43);
		/// <summary>A column.</summary>
		public string? S44 => Slot(44);
		/// <summary>A column.</summary>
		public string? S45 => Slot(45);
		/// <summary>A column.</summary>
		public string? S46 => Slot(46);
		/// <summary>A column.</summary>
		public string? S47 => Slot(47);
		/// <summary>A column.</summary>
		public string? S48 => Slot(48);
		/// <summary>A column.</summary>
		public string? S49 => Slot(49);
		/// <summary>A column.</summary>
		public string? S50 => Slot(50);
		/// <summary>A column.</summary>
		public string? S51 => Slot(51);
		/// <summary>A column.</summary>
		public string? S52 => Slot(52);
		/// <summary>A column.</summary>
		public string? S53 => Slot(53);
		/// <summary>A column.</summary>
		public string? S54 => Slot(54);
		/// <summary>A column.</summary>
		public string? S55 => Slot(55);
		/// <summary>A column.</summary>
		public string? S56 => Slot(56);
		/// <summary>A column.</summary>
		public string? S57 => Slot(57);
		/// <summary>A column.</summary>
		public string? S58 => Slot(58);
		/// <summary>A column.</summary>
		public string? S59 => Slot(59);
		/// <summary>A column.</summary>
		public string? S60 => Slot(60);
		/// <summary>A column.</summary>
		public string? S61 => Slot(61);
		/// <summary>A column.</summary>
		public string? S62 => Slot(62);
		/// <summary>A column.</summary>
		public string? S63 => Slot(63);
	}
}
