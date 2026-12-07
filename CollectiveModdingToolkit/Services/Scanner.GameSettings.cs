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
using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

public static partial class Scanner
{
	private const string UrlWeaponDebrisCrashFix = "https://www.nexusmods.com/fallout4/mods/48078";

	/// <summary>
	///     Checks the values of settings in the game's INIs. Syntax errors are reported separately.
	/// </summary>
	private static void CheckGameSettings(Game game, List<ProblemInfo> problems)
	{
		CheckPrevisibines(game, problems);
		CheckGrass(game, problems);
		CheckNVFlex(game, problems);
	}

	private static void CheckPrevisibines(Game game, List<ProblemInfo> problems)
	{
		if (game.ResolveSetting("General", "bUseCombinedObjects") is
		    { AsBool: false, Source: var precombineSource, Value: var precombineValue })
			problems.Add(new ProblemInfo(
				ProblemType.Configuration,
				Severity.Medium,
				$"[warning]bUseCombinedObjects={precombineValue}[/warning] is not recommended. This is will result in reduced performance, workshop objects not snapping to some floors, and various mesh placement issues.",
				precombineSource.Path,
				solution: "[accent]Remove this setting[/accent] or set [accent]bUseCombinedObjects=1[/accent]."));

		if (game.ResolveSetting("Display", "bUsePreCulledObjects") is
		    { AsBool: false, Source: var precullSource, Value: var precullValue })
			problems.Add(new ProblemInfo(
				ProblemType.Configuration,
				Severity.Medium,
				$"[warning]bUsePreCulledObjects={precullValue}[/warning] is not recommended. This is will result in reduced performance as objects will still be rendered when not in view.",
				precullSource.Path,
				solution: "[accent]Remove this setting[/accent] or set [accent]bUsePreCulledObjects=1[/accent]."));
	}

	private static void CheckGrass(Game game, List<ProblemInfo> problems)
	{
		// TODO: Add default value fallbacks for all game settings
		var uGridsToLoad = game.ResolveSetting("General", "uGridsToLoad")?.AsInt ?? 5;

		if (game.ResolveSetting("Grass", "iGrassCellRadius") is
			    { AsInt: { } iGrassCellRadius, Source: var grassSource } &&
		    iGrassCellRadius != (uGridsToLoad - 1) / 2)
			problems.Add(new ProblemInfo(
				ProblemType.Configuration,
				Severity.Medium,
				$"[warning]iGrassCellRadius={iGrassCellRadius}[/warning] (with [warning]uGridsToLoad={uGridsToLoad}[/warning]) doesn't use the formula [accent](uGridsToLoad - 1) / 2[/accent]. If set higher, grass will disappear when walking. If set lower, grass will pop in jarringly. Negative values disable grass.",
				grassSource.Path,
				solution:
				"[accent]Set iGrassCellRadius[/accent] to [accent](uGridsToLoad - 1) / 2[/accent], or remove custom values for both."));
	}

	private static void CheckNVFlex(Game game, List<ProblemInfo> problems)
	{
		if (game.DllsWinning.ContainsKey("WeaponDebrisCrashFix.dll")) return;

		if (game.ResolveSetting("NVFlex", "bNVFlexEnable") is
		    { AsBool: true, Source: var source, Value: var value })
			problems.Add(new ProblemInfo(
				ProblemType.Configuration,
				Severity.Medium,
				$"NVIDIA FleX Weapon Debris is enabled ([warning]bNVFlexEnable={value}[/warning]) but [accent]Weapon Debris Crash Fix[/accent] is [bad]not installed[/bad]. This will likely result in game crashes.",
				source.Path,
				solution: "[accent]Install Weapon Debris Crash Fix[/accent] or set [accent]bNVFlexEnable=0[/accent].",
				solutionType: SolutionType.DownloadMod,
				url: UrlWeaponDebrisCrashFix));
	}
}
