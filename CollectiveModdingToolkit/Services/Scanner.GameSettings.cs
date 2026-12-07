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
		CheckSCOL(game, problems);
		CheckGrass(game, problems);
		CheckNVFlex(game, problems);
	}

	private static void CheckPrevisibines(Game game, List<ProblemInfo> problems)
	{
		if (game.ResolveSetting("General", "bUseCombinedObjects") is
		    { AsBool: false, Source: var precombineSource, Value: var precombineValue })
			problems.Add(SettingProblem(game, precombineSource,
				$"[warning]bUseCombinedObjects={precombineValue}[/warning] is not recommended. This is will result in reduced performance, workshop objects not snapping to some floors, and various mesh placement issues.",
				"[accent]Remove this setting[/accent] or set [accent]bUseCombinedObjects=1[/accent]."));

		if (game.ResolveSetting("Display", "bUsePreCulledObjects") is
		    { AsBool: false, Source: var precullSource, Value: var precullValue })
			problems.Add(SettingProblem(game, precullSource,
				$"[warning]bUsePreCulledObjects={precullValue}[/warning] is not recommended. This is will result in reduced performance as objects will still be rendered when not in view.",
				"[accent]Remove this setting[/accent] or set [accent]bUsePreCulledObjects=1[/accent]."));
	}

	private static void CheckSCOL(Game game, List<ProblemInfo> problems)
	{
		if (game.ResolveSetting("General", "bUsePreCreatedSCOL") is
		    { AsBool: false, Source: var source, Value: var value })
			problems.Add(SettingProblem(game, source,
				$"[warning]bUsePreCreatedSCOL={value}[/warning] is not recommended. This is will result in reduced performance.",
				"[accent]Remove this setting[/accent] or set [accent]bUsePreCreatedSCOL=1[/accent]."));
	}

	private static void CheckGrass(Game game, List<ProblemInfo> problems)
	{
		// TODO: Add default value fallbacks for all game settings
		var uGridsToLoad = game.ResolveSetting("General", "uGridsToLoad")?.AsInt ?? 5;

		if (game.ResolveSetting("Grass", "iGrassCellRadius") is
			    { AsInt: { } iGrassCellRadius, Source: var grassSource } &&
		    iGrassCellRadius != (uGridsToLoad - 1) / 2)
			problems.Add(SettingProblem(game, grassSource,
				$"[warning]iGrassCellRadius={iGrassCellRadius}[/warning] (with [warning]uGridsToLoad={uGridsToLoad}[/warning]) doesn't use the formula [accent](uGridsToLoad - 1) / 2[/accent]. If set higher, grass will disappear when walking. If set lower, grass will pop in jarringly. Negative values disable grass.",
				"[accent]Set iGrassCellRadius[/accent] to [accent](uGridsToLoad - 1) / 2[/accent], or remove custom values for both."));
	}

	private static void CheckNVFlex(Game game, List<ProblemInfo> problems)
	{
		if (game.DllsWinning.ContainsKey("WeaponDebrisCrashFix.dll")) return;

		if (game.ResolveSetting("NVFlex", "bNVFlexEnable") is
		    { AsBool: true, Source: var source, Value: var value })
			problems.Add(SettingProblem(game, source,
				$"NVIDIA FleX Weapon Debris is enabled ([warning]bNVFlexEnable={value}[/warning]) but [accent]Weapon Debris Crash Fix[/accent] is [bad]not installed[/bad]. This will likely result in game crashes.",
				"[accent]Install Weapon Debris Crash Fix[/accent] or set [accent]bNVFlexEnable=0[/accent].",
				SolutionType.DownloadMod,
				UrlWeaponDebrisCrashFix));
	}

	/// <summary>
	///     A medium-severity configuration problem, with resolved mod origin.
	/// </summary>
	private static ProblemInfo SettingProblem(Game game, IniFile source, string summary, string solution,
		SolutionType solutionType = SolutionType.None, string? url = null)
	{
		var origin = game.Manager.Resolve(Path.Combine(game.DataPath, Path.GetFileName(source.Path))) is
			{ IsGameFolder: false } o && o.SourcePath.Equals(source.Path, StringComparison.OrdinalIgnoreCase)
			? o
			: null;

		return new ProblemInfo(
			ProblemType.Configuration,
			Severity.Medium,
			summary,
			source.Path,
			origin is null
				? null
				: Path.GetDirectoryName(source.Path),
			origin?.DisplayName,
			solution,
			solutionType,
			url);
	}
}
