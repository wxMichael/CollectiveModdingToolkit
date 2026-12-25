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
using System.Linq;

namespace CollectiveModdingToolkit.Models.Games;

/// <summary>Which games use an archive header version.</summary>
public static class ArchiveVersions
{
	/// <summary>
	///     Versions of games that don't have a <see cref="GameDefinition" />. BA2 versions are low numbers, and the
	///     older BSA format uses 100 to 105, so the two don't overlap.
	/// </summary>
	private static readonly Dictionary<string, int[]> OtherGames = new()
	{
		["Oblivion"] = [103],
		["Fallout 3"] = [104],
		["Fallout NV"] = [104],
		["Skyrim LE"] = [104],
		["Skyrim SE"] = [105],
		["Skyrim VR"] = [105],
		["Fallout 4 VR"] = [1],
		["Fallout 76"] = [1],
		["Starfield"] = [2, 3],
	};

	/// <summary>Whether a version belongs to the BSA format, including ones no released game is listed for.</summary>
	public static bool IsBsa(int version) => version is >= 100 and <= 105;

	/// <summary>Whether any known game, or the BSA format, uses a header version.</summary>
	public static bool IsKnown(int version) => IsBsa(version) || GamesUsing(version).Any();

	/// <summary>Every known game that can load a header version.</summary>
	public static IEnumerable<string> GamesUsing(int version) =>
		GameCatalog.Games
			.Where(g => g.Archives?.Versions.Any(v => v.Versions.Contains(version)) == true)
			.Select(static g => g.Name)
			.Concat(OtherGames.Where(g => g.Value.Contains(version)).Select(static g => g.Key));
}
