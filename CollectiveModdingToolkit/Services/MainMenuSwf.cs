/*
 *
 * Collective Modding Toolkit
 * Copyright (C) 2024, 2025, 2026  wxMichael
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, see <https://www.gnu.org/licenses/>.
 *
 */

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CollectiveModdingToolkit.Services;

/// <summary>The game release a MainMenu.swf was made from.</summary>
internal enum MainMenuBuild
{
	Unknown,

	/// <summary>Older than the last Old-Gen update.</summary>
	PreOldGen,

	OldGen,
	NextGen,
	Anniversary,
}

/// <summary>
///     Determines which game version a MainMenu.swf is from, based on its exported symbol names.
/// </summary>
internal static class MainMenuSwf
{
	public const int MaxSize = 32 << 20;
	private const int SymbolClassTag = 76;
	private const string Library = "MainMenu_fla.";

	/// <summary>
	///     The game version a MainMenu.swf is from. <see cref="MainMenuBuild.Unknown" /> if it can't be read or recognized.
	/// </summary>
	public static MainMenuBuild Identify(byte[] swf)
	{
		try
		{
			var symbols = ReadSymbolNames(swf);

			// Next-Gen added the installed content panel, and Anniversary the upsell.
			if (Has("InstalledContentPanel_mc_"))
				// The button icon number also tells them apart, in case a mod removed the upsell.
				return Has("Upsell_") || Has("EquippedIcon_") || Has("BSButtonHint_IconHolder_56")
					? MainMenuBuild.Anniversary
					: MainMenuBuild.NextGen;

			// Older releases have the same symbols, numbered differently in each.
			if (Has("MainListPanel_45")) return MainMenuBuild.OldGen;

			return Has("MainListPanel_43") || Has("MainListPanel_44")
				? MainMenuBuild.PreOldGen
				: MainMenuBuild.Unknown;

			bool Has(string name) =>
				symbols.Any(s => s.StartsWith(Library + name, StringComparison.Ordinal));
		}
		catch (Exception e) when (e is InvalidDataException or EndOfStreamException
			                          or ArgumentException or IndexOutOfRangeException)
		{
			return MainMenuBuild.Unknown;
		}
	}

	/// <summary>The class names in the file's SymbolClass tags.</summary>
	private static List<string> ReadSymbolNames(byte[] swf)
	{
		List<string> names = [];
		foreach (var (code, data) in Swf.ReadTags(swf, MaxSize))
		{
			if (code != SymbolClassTag) continue;

			// A count, then that many pairs of symbol id and null-terminated name.
			var tag = data.Span;
			var count = BinaryPrimitives.ReadUInt16LittleEndian(tag);
			var rest = tag[2..];
			for (var i = 0; i < count; i++)
			{
				rest = rest[2..];
				var end = rest.IndexOf((byte)0);
				if (end < 0) throw new InvalidDataException("Unterminated symbol name.");

				names.Add(Encoding.UTF8.GetString(rest[..end]));
				rest = rest[(end + 1)..];
			}
		}

		return names;
	}
}
