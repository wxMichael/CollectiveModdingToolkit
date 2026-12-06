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
	/// <summary>
	///     Checks the values of settings in the game's INIs. Syntax errors are reported separately.
	/// </summary>
	private static void CheckGameSettings(Game game, List<ProblemInfo> problems)
	{
		CheckPrevisibines(game, problems);
	}

	private static void CheckPrevisibines(Game game, List<ProblemInfo> problems)
	{
		if (game.ResolveSetting("General", "bUseCombinedObjects") is
			    { Source: var precombineSource, Value: var precombineValue } &&
		    precombineSource.GetBool("General", "bUseCombinedObjects") == false)
			problems.Add(new ProblemInfo(
				ProblemType.Configuration,
				Severity.Medium,
				$"[warning]bUseCombinedObjects={precombineValue}[/warning] is not recommended. This is will result in reduced performance, workshop objects not snapping to some floors, and various mesh placement issues.",
				precombineSource.Path,
				solution: "[accent]Remove this setting[/accent] or set [accent]bUseCombinedObjects=1[/accent]."));

		if (game.ResolveSetting("Display", "bUsePreCulledObjects") is
			    { Source: var precullSource, Value: var precullValue } &&
		    precullSource.GetBool("Display", "bUsePreCulledObjects") == false)
			problems.Add(new ProblemInfo(
				ProblemType.Configuration,
				Severity.Medium,
				$"[warning]bUsePreCulledObjects={precullValue}[/warning] is not recommended. This is will result in reduced performance as objects will still be rendered when not in view.",
				precullSource.Path,
				solution: "[accent]Remove this setting[/accent] or set [accent]bUsePreCulledObjects=1[/accent]."));
	}
}
