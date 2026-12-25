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
using System.Globalization;
using System.Linq;

namespace CollectiveModdingToolkit.Models.Games;

/// <summary>Matching and naming of module (HEDR) versions.</summary>
public static class ModuleVersions
{
	/// <summary>Versions of games that don't have a <see cref="GameDefinition" />.</summary>
	private static readonly Dictionary<string, string[]> OtherGames = new()
	{
		["Morrowind"] = ["1.2", "1.3"],
		["Oblivion"] = ["0.8", "1.0"],
		["Skyrim LE"] = ["0.94", "1.70"],
		["Skyrim VR"] = ["0.94", "1.70"],
		["Skyrim SE"] = ["0.94", "1.70", "1.71"],
		["Fallout 3"] = ["0.85", "0.94"],
		["Fallout 4 VR"] = ["0.95"],
		["Fallout NV"] = ["0.94", "1.32", "1.33", "1.34"],
		["Fallout 76"] = ["68.0", "216.0", "223.0"],
		["Starfield"] = ["0.96"],
	};

	/// <summary>Whether a module's header version is the version written as <paramref name="version" />.</summary>
	public static bool Matches(string version, double headerVersion) =>
		Math.Abs(double.Parse(version, CultureInfo.InvariantCulture) - headerVersion) < 0.005;

	public static string Format(double headerVersion) =>
		headerVersion.ToString("0.00", CultureInfo.InvariantCulture);

	/// <summary>Every known game that accepts a header version.</summary>
	public static IEnumerable<string> GamesUsing(double headerVersion) =>
		GameCatalog.Games
			.Select(static g => KeyValuePair.Create(g.Name, g.ModuleVersions ?? []))
			.Concat(OtherGames.Select(static g => KeyValuePair.Create(g.Key, (IReadOnlyList<string>)g.Value)))
			.Where(g => g.Value.Any(v => Matches(v, headerVersion)))
			.Select(static g => g.Key);
}
