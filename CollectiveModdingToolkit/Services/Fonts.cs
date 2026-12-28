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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CollectiveModdingToolkit.Services;

/// <summary>A FontConfig.txt: the font files it loads, and the font each of its aliases names.</summary>
internal sealed record FontConfig(IReadOnlyList<string> Libraries, IReadOnlyList<(string Alias, string Font)> Maps);

/// <summary>Reads what's needed to tell whether a FontConfig.txt and its font files belong together.</summary>
internal static partial class Fonts
{
	/// <summary>Font files for Asian languages are large, but nowhere near this.</summary>
	public const int MaxSize = 128 << 20;

	private const int DefineFont2Tag = 48;
	private const int DefineFont3Tag = 75;
	private const int ImportAssetsTag = 57;
	private const int ImportAssets2Tag = 71;

	/// <summary>Scaleform's own tags, such as for the compacted fonts its exporter writes, are numbered from here.</summary>
	private const int FirstScaleformTag = 1000;

	[GeneratedRegex(@"^[ \t]*fontlib[ \t]+""([^""\r\n]+)""", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
	private static partial Regex LibraryRegex();

	[GeneratedRegex(@"^[ \t]*map[ \t]+""([^""\r\n]+)""[ \t]*=[ \t]*""([^""\r\n]+)""",
		RegexOptions.Multiline | RegexOptions.IgnoreCase)]
	private static partial Regex MapRegex();

	public static FontConfig ParseConfig(byte[] data)
	{
		// The game's configs are ASCII apart from a Japanese font name, which is UTF-8.
		var text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
		return new FontConfig(
			[.. LibraryRegex().Matches(text).Select(static m => m.Groups[1].Value.Replace('/', '\\'))],
			[.. MapRegex().Matches(text).Select(static m => (m.Groups[1].Value, m.Groups[2].Value))]);
	}

	/// <summary>
	///     The names of the fonts in a font file. Null if they can't all be determined: the file can't be read, takes
	///     fonts from another file, or holds them in a form this doesn't read.
	/// </summary>
	public static List<string>? ReadNames(byte[] swf)
	{
		try
		{
			List<string> names = [];
			foreach (var (code, data) in Swf.ReadTags(swf, MaxSize))
			{
				if (code is ImportAssetsTag or ImportAssets2Tag or >= FirstScaleformTag) return null;
				if (code is not (DefineFont2Tag or DefineFont3Tag)) continue;

				// Id, flags and language code, then the name's length and the name, which may be null-terminated.
				var tag = data.Span;
				names.Add(Encoding.UTF8.GetString(tag.Slice(5, tag[4])).TrimEnd('\0'));
			}

			return names.Count > 0 ? names : null;
		}
		catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException
			                          or IndexOutOfRangeException)
		{
			return null;
		}
	}

	/// <summary>The aliases whose font isn't among <paramref name="names" />.</summary>
	public static List<(string Alias, string Font)> FindMissing(FontConfig config, IEnumerable<string> names)
	{
		HashSet<string> found = new(names, StringComparer.OrdinalIgnoreCase);

		// The game's own Old-Gen config names this font without the "Cyr" its font file has.
		if (found.Contains("Eurostile LT Cyr Std")) found.Add("Eurostile LT Std");

		return [.. config.Maps.Where(m => !found.Contains(m.Font))];
	}
}
