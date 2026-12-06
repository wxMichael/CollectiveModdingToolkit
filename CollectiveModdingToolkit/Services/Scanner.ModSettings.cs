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
using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

public static partial class Scanner
{
	/// <summary>
	///     Checks mod settings values. Syntax errors are reported separately, during the walk.
	/// </summary>
	private static void CheckModSettings(ScanContext c)
	{
		SettingsCache cache = new(c);
		CheckBuffout(c, cache);
	}

	private static void CheckBuffout(ScanContext c, SettingsCache cache)
	{
		if (c.Game.IsOG)
		{
			if (c.Game.DllsWinning.ContainsKey("Buffout4.dll"))
			{
				if (cache.Open(@"F4SE\Plugins\Buffout4\config.toml") is var (entry, file, path) &&
				    file.GetBool("Patches", "ArchiveLimit") == true)
					c.Problems.Add(new ProblemInfo(
						ProblemType.Configuration,
						Severity.Medium,
						"Buffout 4's [warning]ArchiveLimit[/warning] patch is enabled. This setting is known to cause issues.",
						path,
						GetBasePath(c.Game, entry, path),
						GetMod(c.Manager, entry),
						"Set [accent]ArchiveLimit = false[/accent] in Buffout 4's config.toml. If you've reached the limit, [accent]merging or extracting[/accent] archives is the only reliable solution."));
			}
		}
	}

	/// <summary>Opens settings files by path relative to Data.</summary>
	private sealed class SettingsCache(ScanContext c)
	{
		private readonly Dictionary<string, (Entry, ISettingsFile, string)?> _opened =
			new(StringComparer.OrdinalIgnoreCase);

		/// <returns>The winning entry, its parsed file, and its source path. Null if there is no such readable file.</returns>
		public (Entry Entry, ISettingsFile File, string Path)? Open(string relative)
		{
			if (_opened.TryGetValue(relative, out var cached)) return cached;

			(Entry, ISettingsFile, string)? result = null;
			if (c.Files.TryGetValue(relative, out var entry))
			{
				var path = GetSourcePath(c.Manager, entry);
				if (ISettingsFile.Open(path) is { } file) result = (entry, file, path);
			}

			_opened[relative] = result;
			return result;
		}
	}
}
