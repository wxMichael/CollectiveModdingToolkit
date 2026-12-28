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

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

public static partial class Scanner
{
	/// <summary>
	///     Reports a font config naming fonts that none of the font files it loads have, which happens when a mod's
	///     config or font file was made from another version of the game's. Only the copies the game uses are checked.
	/// </summary>
	private static void CheckFonts(ScanContext c)
	{
		const int maxConfigSize = 1 << 20;

		// Japanese and Chinese have their own configs.
		var config = c.Game.Language is "ja" or "cn"
			? ReadGameFile(c, $@"Interface\FontConfig_{c.Game.Language}.txt", maxConfigSize)
			: null;
		config ??= ReadGameFile(c, @"Interface\FontConfig.txt", maxConfigSize);
		if (config == null) return;

		var fontConfig = Fonts.ParseConfig(config.Data);
		List<string> names = [];
		List<(string Path, GameFile File)> libraries = [];
		List<string> absent = [];
		foreach (var path in fontConfig.Libraries)
		{
			if (ReadGameFile(c, path, Fonts.MaxSize) is not { } library)
			{
				// Without archives being read, or if the file exists but couldn't be read, nothing can be concluded.
				if (c.ArchiveWinners == null || c.Files.ContainsKey(path) || c.ArchiveWinners.ContainsKey(path)) return;

				absent.Add(path);
				continue;
			}

			if (Fonts.ReadNames(library.Data) is not { } fonts) return;

			names.AddRange(fonts);
			libraries.Add((path, library));
		}

		var missing = Fonts.FindMissing(fontConfig, names);
		if (missing.Count == 0) return;

		// Report against whichever side a mod supplied, preferring the config as it chooses the fonts.
		var modLibrary = libraries.FirstOrDefault(l => !IsFromInterfaceArchive(c, l.File)).File;
		var culprit = IsFromInterfaceArchive(c, config) ? modLibrary ?? config : config;

		Collection<string> details =
		[
			.. missing.Select(static m => $"Missing font: {m.Font}  ({m.Alias})"),
			.. absent.Select(static p => $"Missing file: {p}"),
			$"Font config: {Source(config)}",
			.. libraries.Select(l => $"{Path.GetFileName(l.Path)}: {Source(l.File)}"),
		];

		AddFileProblem(c.Problems, c.Game, c.Manager, culprit.Entry, ProblemType.MissingFont, Severity.Medium,
			"The font config names fonts that [bad]aren't in the font files[/bad] it loads, so some text may not display "
			+ "correctly. This usually means a font or interface mod was made for a different game version.",
			null,
			$"Install versions of your font and interface mods made for [accent]{(c.Game.IsOG ? GameVersion.OldGen : c.Game.GameVersion)}[/accent], or remove them.",
			culprit.Inner, itemList: details);

		string Source(GameFile file)
		{
			var from = file.Inner == null ? "loose file" : Path.GetFileName(file.Entry.FullPath);
			return GetMod(c.Manager, file.Entry) is { } mod ? $"{from} from {mod}" : from;
		}
	}
}
