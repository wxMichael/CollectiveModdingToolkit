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

	private static List<Recommendation> RecommendedSettings =>
	[
		new("Archive", "bInvalidateOlderFiles", "bad", "This will prevent loose mod data files from being loaded."),
		new("Archive", "sResourceDataDirsFinal", "warning", "This may prevent mod files from loading."),
		new("General", "bUseCombinedObjects", "warning",
			"This will result in reduced performance, workshop objects not snapping to some floors, and various mesh placement issues."),
		new("Display", "bUsePreCulledObjects", "warning",
			"This will result in reduced performance as objects will still be rendered when not in view."),
		new("General", "bUsePreCreatedSCOL", "warning", "This will result in reduced performance."),
	];

	/// <summary>
	///     Checks the values of settings in the game's INIs. Syntax errors are reported separately.
	/// </summary>
	private static void CheckGameSettings(Game game, Computer? computer, List<ProblemInfo> problems)
	{
		CheckRecommended(game, problems);
		CheckGrass(game, problems);
		CheckNVFlex(game, computer, problems);
	}

	/// <summary>
	///     Reports a setting whose effective value isn't Bethini's recommendation, or the default.
	/// </summary>
	private static void CheckRecommended(Game game, List<ProblemInfo> problems)
	{
		foreach (var r in RecommendedSettings)
		{
			if (game.ResolveSetting(r.Section, r.Key) is not { Wanted: { } wanted, IsWanted: false } setting) return;

			// TODO: Empty value for boolean appears to be ignored. Need testing, handling, and reporting for invalid values.
			var current = setting.IsDefault
				? setting.Value == string.Empty
					? $"{r.Key} is not set. The default (empty value)"
					: $"{r.Key} is not set. The default ({setting.Value})"
				: setting.Value == string.Empty
					? $"{r.Key}= (empty value)"
					: $"{r.Key}={setting.Value}";

			var fix = wanted == string.Empty
				? $"[accent]{r.Key}={wanted}[/accent] (empty value)"
				: $"[accent]{r.Key}={wanted}[/accent]";

			problems.Add(SettingProblem(game, setting.EffectiveSource(game),
				$"[{r.Tag}]{current}[/{r.Tag}] is not recommended. {r.Consequence}",
				setting.DefaultIsWanted ? $"[accent]Remove this setting[/accent] or set {fix}." : $"Set {fix}."));
		}
	}

	private static void CheckGrass(Game game, List<ProblemInfo> problems)
	{
		var uGridsToLoad = game.ResolveSetting("General", "uGridsToLoad")?.AsInt ?? 5;

		if (game.ResolveSetting("Grass", "iGrassCellRadius") is
			    { AsInt: { } iGrassCellRadius } grass &&
		    iGrassCellRadius != (uGridsToLoad - 1) / 2)
			problems.Add(SettingProblem(game, grass.EffectiveSource(game),
				$"[warning]iGrassCellRadius={iGrassCellRadius}[/warning] (with [warning]uGridsToLoad={uGridsToLoad}[/warning]) doesn't use the formula [accent](uGridsToLoad - 1) / 2[/accent]. If set higher, grass will disappear when walking. If set lower, grass will pop in jarringly. Negative values disable grass.",
				"[accent]Set iGrassCellRadius[/accent] to [accent](uGridsToLoad - 1) / 2[/accent], or remove custom values for both."));
	}

	private static void CheckNVFlex(Game game, Computer? computer, List<ProblemInfo> problems)
	{
		if (game.DllsWinning.ContainsKey("WeaponDebrisCrashFix.dll")) return;

		if (game.ResolveSetting("NVFlex", "bNVFlexEnable") is
		    not { AsBool: true, Value: var value } flex) return;

		var gpuBrand = computer?.GpuBrand;
		var problem = gpuBrand is null or "NVIDIA"
			? "This will likely result in game crashes."
			: $"Your GPU is {gpuBrand}, which the game doesn't support for NVIDIA FleX on its own.";

		problems.Add(SettingProblem(game, flex.EffectiveSource(game),
			$"NVIDIA FleX Weapon Debris is enabled ([warning]bNVFlexEnable={value}[/warning]) but [accent]Weapon Debris Crash Fix[/accent] is [bad]not installed[/bad]. {problem}",
			"[accent]Install Weapon Debris Crash Fix[/accent] or set [accent]bNVFlexEnable=0[/accent].",
			SolutionType.DownloadMod,
			UrlWeaponDebrisCrashFix));
	}

	/// <summary>
	///     A medium-severity configuration problem, with resolved mod origin.
	/// </summary>
	private static ProblemInfo SettingProblem(Game game, IniFile? source, string summary, string solution,
		SolutionType solutionType = SolutionType.None, string? url = null)
	{
		// No source means the INI the setting belongs in doesn't exist, so there's no file to point at.
		if (source is null)
			return new ProblemInfo(ProblemType.Configuration, Severity.Medium, summary, null, null, null, solution,
				solutionType, url);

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

	private readonly record struct Recommendation(string Section, string Key, string Tag, string Consequence);
}
