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

using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

public static partial class Scanner
{
	private const string MainMenuPath = @"Interface\MainMenu.swf";

	/// <summary>
	///     Reports a MainMenu.swf made for a different game version. Only the winning override is checked.
	/// </summary>
	private static void CheckMainMenu(ScanContext c)
	{
		MainMenuBuild? expected = c.Game.GameVersion switch
		{
			GameVersion.OldGen or GameVersion.DownGrade => MainMenuBuild.OldGen,
			GameVersion.NextGen => MainMenuBuild.NextGen,
			GameVersion.Anniversary => MainMenuBuild.Anniversary,
			_ => null,
		};
		if (expected == null) return;

		if (ReadGameFile(c, MainMenuPath, MainMenuSwf.MaxSize) is not { } file) return;

		var build = MainMenuSwf.Identify(file.Data);
		if (build == MainMenuBuild.Unknown || build == expected) return;

		var buildName = build switch
		{
			MainMenuBuild.PreOldGen => "an early release, older than the final Old-Gen update",
			MainMenuBuild.OldGen => GameVersion.OldGen,
			MainMenuBuild.NextGen => GameVersion.NextGen,
			_ => GameVersion.Anniversary,
		};

		// Downgrading or replacing the interface archive can cause the "base game" file to mismatch.
		var isGameFile = IsFromInterfaceArchive(c, file);

		// A menu from an early release still belongs to the same generation as Old-Gen.
		var severity = isGameFile || (build == MainMenuBuild.PreOldGen && expected == MainMenuBuild.OldGen)
			? Severity.Low
			: Severity.Medium;

		var gameVersion = c.Game.IsOG ? GameVersion.OldGen : c.Game.GameVersion;

		var summary = isGameFile
			? $"The main menu from the base game's archive is from [warning]{buildName}[/warning], but your game is [accent]{gameVersion}[/accent]. "
			  + $"{InterfaceArchive} doesn't match your game's exe, which can happen when downgrading or using a mod which replaces base game archives."
			: $"This main menu was made from the one in [warning]{buildName}[/warning], but your game is [accent]{gameVersion}[/accent].";
		var solution = isGameFile
			? $"Either use the [accent]{InterfaceArchive}[/accent] from [accent]{gameVersion}[/accent], update any mod you have replacing it, or override it with interface files for your game's version."
			: $"Either install a version of this mod made for [accent]{gameVersion}[/accent], override its main menu file with one for that version, or remove it.";

		AddFileProblem(c.Problems, c.Game, c.Manager, file.Entry, ProblemType.MainMenuVersion, severity, summary, null,
			solution, file.Inner);
	}
}
