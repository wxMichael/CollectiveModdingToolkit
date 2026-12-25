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
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using CollectiveModdingToolkit.Managers;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Microsoft.Win32;

namespace CollectiveModdingToolkit.Models;

// Everything the Overview can tell the user is wrong. Counts and tables are in Game.cs; this turns them into problems.
public partial class Game
{
	private const string UrlAddressLibrary = "https://www.nexusmods.com/fallout4/mods/47327";
	private const string UrlEslGuide = "https://themidnightride.moddinglinked.com/esl.html";
	private const string UrlF4SE = "https://www.nexusmods.com/fallout4/mods/42147";

	private const string SolutionVerify = "Verify the game files in Steam (or reinstall) to restore it.";

	/// <summary>Things found while gathering Overview info, most serious first.</summary>
	public ObservableCollection<ProblemInfo> Problems { get; } = [];

	public bool HasProblems => Problems.Count > 0;

	/// <summary>Address Library's version file for the installed game, or null if the game's version couldn't be determined.</summary>
	public string? AddressLibraryPath { get; private set; }

	public bool AddressLibraryFound { get; private set; }
	public string AddressLibraryText => AddressLibraryFound ? "Installed" : "Not Found";
	public StatusLevel AddressLibraryStatus => AddressLibraryFound ? StatusLevel.Good : StatusLevel.Bad;

	/// <summary>Only shown when it's missing.</summary>
	public string? AddressLibraryTip => AddressLibraryFound ? null : "Address Library is required for many F4SE mods.";

	/// <summary>
	///     Backported Archive2 Support System's DLL file, or null if not found or the game's version couldn't be
	///     determined.
	/// </summary>
	public string? BASSPath { get; private set; }

	public bool BASSFound { get; private set; }
	public string BASSText => BASSFound ? "Installed" : "Not Found";

	private ArchiveVersionMod? ArchiveMod =>
		Profile.ArchiveVersions.Select(static v => v.Mod).FirstOrDefault(static m => m != null);

	private bool NeedsArchiveMod =>
		ArchiveMod is { } mod && mod.GameVersions?.Contains(GameVersion) != false;

	public StatusLevel BASSStatus => BASSFound == NeedsArchiveMod ? StatusLevel.Good : StatusLevel.Bad;

	/// <summary>Only shown when it's missing and needed or found and not needed.</summary>
	public string? BASSTip { get; private set; }

	/// <summary>Medium module support mod (MediumMasters.dll), or null if the game doesn't need one.</summary>
	public string? MediumMastersPath { get; private set; }

	public bool MediumMastersFound { get; private set; }
	public string MediumMastersText => MediumMastersFound ? "Installed" : "Not Found";

	public StatusLevel MediumMastersStatus => MediumMastersFound
		? ModRunsOnGameVersion(Profile.MediumModules) ? StatusLevel.Good : StatusLevel.Bad
		: ModulesMediumAsFull.Count > 0
			? StatusLevel.Bad
			: StatusLevel.Neutral;

	public string? MediumMastersTip
	{
		get
		{
			var support = Profile.MediumModules;
			if (!ModRunsOnGameVersion(support))
				return $"{support.ModName ?? support.ModFile} is incompatible with {GameVersion}.";

			if (MediumMastersFound) return null;

			return ModulesMediumAsFull.Count > 0
				? $"{ModulesMediumAsFull.Count} enabled Medium module(s) are loaded as Full modules without it."
				: "Only needed if you use Medium modules.";
		}
	}

	private void AddProblem(
		ProblemType type,
		Severity severity,
		string summary,
		string? path = null,
		string? mod = null,
		string? solution = null,
		SolutionType solutionType = SolutionType.None,
		string? url = null,
		Collection<string>? itemList = null)
	{
		Log.Info($"Problem: {ProblemInfo.Describe(type)}: {summary}{(path == null ? string.Empty : $" ({path})")}");
		Problems.Add(new ProblemInfo(type, severity, summary, path, GetBasePath(path), mod, solution, solutionType, url,
			itemList));
	}

	/// <summary>The mod's staging folder if the file is in one, otherwise the game folder.</summary>
	public string GetBasePath(string? path)
	{
		if (path == null) return GamePath;

		foreach (var stage in Manager.StagePaths)
		{
			var root = Path.TrimEndingDirectorySeparator(stage) + Path.DirectorySeparatorChar;
			if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return stage;
		}

		return GamePath;
	}

	/// <summary>True if the file exists in the game folder as the game (and the mod manager) sees it.</summary>
	private bool FileExistsInGame(string path) => Manager.Resolve(path) != null || File.Exists(path);

	/// <summary>Turns what was gathered into problems. Each check is independent, so one failing doesn't hide the others.</summary>
	private void FindProblems()
	{
		foreach (var (name, check) in new (string, Action)[]
		         {
			         ("game variant", CheckVariant),
			         ("mod manager", CheckModManager),
			         ("game version", CheckGameVersion),
			         ("binaries", CheckBinaries),
			         ("address library", CheckAddressLibrary),
			         ("backported archive2 support system", CheckBASS),
			         ("medium masters", CheckMediumMasters),
			         ("high dpi", CheckHighDpi),
			         ("archives", CheckArchives),
			         ("modules", CheckModules),
		         })
			try
			{
				check();
			}
			catch (Exception e)
			{
				Log.Error($"Checking {name} failed", e);
			}

		// Most serious first, keeping the order found within each severity.
		List<ProblemInfo> sorted = [.. Problems.OrderByDescending(static p => p.Severity)];
		Problems.Clear();
		foreach (var problem in sorted) Problems.Add(problem);
	}

	private void CheckVariant()
	{
		if (Detection.Note != null)
			AddProblem(ProblemType.Configuration, Severity.Low, Detection.Note);

		if (Profile.RequiredGameVersions.Count == 0 ||
		    GameVersion is Models.GameVersion.Unknown or Models.GameVersion.NotFound ||
		    Profile.RequiredGameVersions.Contains(GameVersion)) return;

		var exe = Binaries.FirstOrDefault(b => b.Name.Equals(Profile.MainExe, StringComparison.OrdinalIgnoreCase));
		AddProblem(ProblemType.WrongVersion, Severity.Critical,
			$"{Profile.Name} requires the [accent]{string.Join(" or ", Profile.RequiredGameVersions)}[/accent] version of the game, but this install is [bad]{GameVersion}[/bad].",
			exe?.RealPath,
			exe?.Mod,
			"Downgrade the game with the Downgrader tab.");
	}

	private void CheckModManager()
	{
		if (Manager is not Unmanaged) return;

		AddProblem(
			ProblemType.NoModManager,
			Severity.Low,
			"No mod manager was detected, so the app can't tell which mod a file comes from.",
			solution: "Add this app as an executable in Mod Organizer 2 or Vortex, and launch it from there.");
	}

	private void CheckGameVersion()
	{
		if (GameVersion != Models.GameVersion.Unknown) return;

		var exe = Binaries.FirstOrDefault(b => b.Name.Equals(Profile.MainExe, StringComparison.OrdinalIgnoreCase));
		AddProblem(
			ProblemType.UnknownGameVersion,
			Severity.Medium,
			$"{exe?.Version ?? "This version"} of {Profile.MainExe} is not a known version. "
			+ "Possible causes: the game is an old version and should be updated, the file may be corrupted, "
			+ "or the game is newer than this app.",
			exe?.RealPath,
			exe?.Mod,
			"Update the game or verify its files in Steam. If neither helps, report this version.",
			SolutionType.VerifyFiles);
	}

	private void CheckBinaries()
	{
		foreach (var binary in Binaries)
		{
			if (binary.IsGood || binary.Name.Equals(Profile.MainExe, StringComparison.OrdinalIgnoreCase)) continue;

			var optionalTool = BinariesCK.Contains(binary);
			var isF4SE = binary.Name.StartsWith("f4se_", StringComparison.OrdinalIgnoreCase);
			var isBaseGameFile = !isF4SE;

			if (binary.GameVersion == Models.GameVersion.NotFound)
			{
				if (optionalTool) continue;

				if (isF4SE)
					AddProblem(ProblemType.FileNotFound, Severity.Medium,
						$"[accent]{binary.Name}[/accent] was not found, so [bad]F4SE is not installed[/bad].",
						binary.PathFull,
						solution: $"[accent]Install F4SE[/accent] for {GameVersion}.", url: UrlF4SE);
				else
					AddProblem(ProblemType.FileNotFound, Severity.Critical,
						$"[accent]{binary.Name}[/accent] is a base game file but was [bad]not found[/bad].",
						binary.PathFull,
						solution: SolutionVerify, solutionType: SolutionType.VerifyFiles);

				continue;
			}

			string what;
			var supportedByDowngrader = false;
			switch (binary.GameVersion)
			{
				case Models.GameVersion.Unknown:
					what = "an unrecognized version";
					break;

				case Models.GameVersion.Obsolete:
					what = "an outdated version";
					break;

				default:
					what = $"for {binary.GameVersion}";
					supportedByDowngrader = isBaseGameFile;
					break;
			}

			AddProblem(
				ProblemType.WrongVersion,
				optionalTool ? Severity.Low : Severity.Medium,
				$"[accent]{binary.Name}[/accent] v{binary.Version} is [bad]{what}[/bad], but your game is [accent]{GameVersion}[/accent].",
				binary.RealPath,
				binary.Mod,
				isF4SE
					? $"[accent]Install[/accent] the F4SE version for [accent]{GameVersion}[/accent] or use the [accent]Downgrader[/accent]."
					: supportedByDowngrader
						? "Use the [accent]Downgrader[/accent] to switch versions."
						: "[accent]Update[/accent] your game or [accent]verify[/accent] its files.",
				url: isF4SE ? UrlF4SE : null);
		}
	}

	private void CheckAddressLibrary()
	{
		AddressLibraryPath = null;
		AddressLibraryFound = false;
		if (!Directory.Exists(F4SEPath)) return;

		// Address Library uses one file per game version, e.g. version-1-11-240-0.bin
		var exe = Binaries.FirstOrDefault(b => b.Name.Equals(Profile.MainExe, StringComparison.OrdinalIgnoreCase));
		if (exe?.Version == null || !Version.TryParse(exe.Version, out var version)) return;

		var fileName =
			$"version-{version.Major}-{version.Minor}-{version.Build}-{Math.Max(version.Revision, 0)}.bin";
		AddressLibraryPath = Path.Combine(F4SEPath, fileName);
		AddressLibraryFound = FileExistsInGame(AddressLibraryPath);
		if (AddressLibraryFound) return;

		AddProblem(
			ProblemType.FileNotFound,
			Severity.Medium,
			$"Address Library ({fileName}) was not found. It is required by many F4SE mods and by playing a downgraded game.",
			AddressLibraryPath,
			solution: "Download and install Address Library for F4SE Plugins.",
			solutionType: SolutionType.DownloadMod,
			url: UrlAddressLibrary);
	}

	/// <summary>The mod some game versions need to load newer archives. Unneeded on the others.</summary>
	private void CheckBASS()
	{
		BASSPath = null;
		BASSFound = false;
		BASSTip = null;
		if (ArchiveMod is not { } mod || !Directory.Exists(F4SEPath)) return;

		BASSPath = Path.Combine(F4SEPath, mod.File);
		BASSFound = FileExistsInGame(BASSPath);
		if (NeedsArchiveMod == BASSFound) return;

		if (NeedsArchiveMod)
		{
			BASSTip = $"{mod.Name} is required for {GameVersion}.";
			AddProblem(
				ProblemType.FileNotFound,
				Severity.Critical,
				$"{mod.Name} ({mod.File}) was [bad]not found[/bad]. It is [accent]required[/accent] to load newer archives on {GameVersion}.",
				BASSPath,
				solution: $"[accent]Download and install[/accent] {mod.Name}.",
				solutionType: SolutionType.DownloadMod,
				url: mod.Url);
		}
		else
		{
			BASSTip = $"{mod.Name} is incompatible with {GameVersion}.";
			AddProblem(
				ProblemType.IncompatibleMod,
				Severity.Critical,
				$"{mod.Name} ({mod.File}) is installed. This mod is only for {string.Join(" and ", mod.GameVersions ?? [])} and is incompatible with {GameVersion}.",
				BASSPath,
				solution: $"[accent]Uninstall[/accent] {mod.Name} or use the [accent]Downgrader[/accent].",
				solutionType: SolutionType.RemoveMod,
				url: mod.Url);
		}
	}

	private void CheckMediumMasters()
	{
		MediumMastersPath = null;
		var support = Profile.MediumModules;
		if (!support.Support.Equals(ModuleSupportKind.Mod, StringComparison.OrdinalIgnoreCase) ||
		    support.ModFile == null) return;

		MediumMastersPath = Path.Combine(F4SEPath, support.ModFile);
		var supported = ModRunsOnGameVersion(support);
		// Nothing is wrong if the mod works, or if it's absent and no module needs it.
		if (MediumMastersFound ? supported : ModulesMediumAsFull.Count == 0) return;

		var modName = support.ModName ?? support.ModFile;
		var onlyFor = string.Join(" and ", support.GameVersions ?? []);
		if (MediumMastersFound)
		{
			AddProblem(
				ProblemType.IncompatibleMod,
				Severity.Medium,
				$"{modName} ({support.ModFile}) is installed. This mod is only for {onlyFor} and is incompatible with {GameVersion}.",
				MediumMastersPath,
				solution: $"[accent]Uninstall[/accent] {modName} or use the [accent]Downgrader[/accent].",
				solutionType: SolutionType.RemoveMod,
				url: support.ModUrl,
				itemList: [.. ModulesMediumAsFull]);
			return;
		}

		AddProblem(
			ProblemType.FileNotFound,
			Severity.Medium,
			$"{ModulesMediumAsFull.Count} Medium module(s) are enabled, but {modName} ({support.ModFile}) was [bad]not found[/bad]. Without it, {Name} loads them as [accent]Full[/accent] modules, using up Full slots.",
			MediumMastersPath,
			solution: supported
				? $"[accent]Download and install[/accent] {modName}, or disable the Medium modules."
				: $"[accent]Disable[/accent] the Medium modules, or use the [accent]Downgrader[/accent]: {modName} is only for {onlyFor}.",
			solutionType: supported ? SolutionType.DownloadMod : SolutionType.None,
			url: supported ? support.ModUrl : null,
			itemList: [.. ModulesMediumAsFull]);
	}

	[LibraryImport("user32.dll")]
	private static partial uint GetDpiForSystem();

	/// <summary>
	///     The compatibility flags Windows has for the exe (Properties > Compatibility), per-user then per-machine.
	///     Null if none are set.
	/// </summary>
	private static string? GetCompatibilityFlags(string exePath)
	{
		foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
		{
			using var key = hive.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers");
			if (key?.GetValue(exePath) is string flags) return flags;
		}

		return null;
	}

	/// <summary>
	///     Sets "High DPI scaling override: Application" for the exe.
	///     Returns false if the registry couldn't be written.
	/// </summary>
	public static bool ApplyHighDpiFix(string exePath)
	{
		try
		{
			using var key = Registry.CurrentUser.CreateSubKey(
				@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers");

			// Other DPI behaviors conflict with Application.
			string[] conflicts = ["DPIUNAWARE", "GDIDPISCALING", "HIGHDPIAWARE"];
			var flags = (key.GetValue(exePath) as string ?? string.Empty)
				.Split(' ', StringSplitOptions.RemoveEmptyEntries)
				.Where(f => f != "~" && !conflicts.Contains(f, StringComparer.OrdinalIgnoreCase))
				.Append("HIGHDPIAWARE");
			key.SetValue(exePath, "~ " + string.Join(' ', flags), RegistryValueKind.String);
			return true;
		}
		catch (Exception e)
		{
			Log.Error("Applying the High DPI setting failed", e);
			return false;
		}
	}

	private void CheckHighDpi()
	{
		var scale = GetDpiForSystem() / 96.0;
		if (scale <= 1.001) return;

		var exePath = Path.Combine(GamePath, Profile.MainExe);
		if (!File.Exists(exePath)) return;

		// "High DPI scaling override: Application" is stored as HIGHDPIAWARE.
		var flags = GetCompatibilityFlags(exePath);
		if (flags != null && flags.Contains("HIGHDPIAWARE", StringComparison.OrdinalIgnoreCase)) return;

		AddProblem(
			ProblemType.Configuration,
			Severity.Low,
			$"Display scaling is [accent]{scale:P0}[/accent], but [accent]{Profile.MainExe}[/accent] doesn't have [bad]High DPI scaling override[/bad] set to [accent]Application[/accent]. The game window may be cut off.",
			exePath,
			solution:
			$"Right-click [accent]{Profile.MainExe}[/accent] > Properties > Compatibility > [accent]Change high DPI settings[/accent], then check [accent]Override high DPI scaling behavior[/accent] and set it to [accent]Application[/accent].",
			solutionType: SolutionType.FixHighDpi);
	}

	private void CheckArchives()
	{
		if (ArchivesGeneral.Count > MaxArchivesGeneral)
			AddProblem(ProblemType.LimitExceeded, Severity.Critical,
				$"You have {ArchivesGeneral.Count} General archives. The limit is {MaxArchivesGeneral}.",
				solution: "Reduce the number of archives by unpacking or merging them.");

		if (ArchivesTexture.Count > MaxArchivesTexture)
			AddProblem(ProblemType.LimitExceeded, Severity.Critical,
				$"You have {ArchivesTexture.Count} Texture archives. The limit is {MaxArchivesTexture}.",
				solution: "Reduce the number of archives by unpacking or merging them.");

		foreach (var name in ArchivesUnreadable)
		{
			if (!ArchivesWinning.TryGetValue(ArchiveKey(name), out var archive)) continue;

			AddProblem(ProblemType.InvalidArchive, Severity.Critical,
				"This archive could not be read. The cause is a permissions problem, an unexpected format, or corruption.",
				archive.RealPath, archive.Mod,
				"Re-download or reinstall the mod it belongs to.");
		}

		foreach (var name in ArchivesOtherGame.Union(ArchivesUnknown, StringComparer.OrdinalIgnoreCase))
		{
			if (!ArchivesWinning.TryGetValue(ArchiveKey(name), out var archive)) continue;

			var version = archive.ArchiveVersion.GetValueOrDefault();
			var supported = Profile.ArchiveVersions.Any(v => v.Versions.Contains(version));
			var detail = supported
				? $"format {archive.ArchiveFormat ?? "unknown"}"
				: $"{(ArchiveVersions.IsBsa(version) ? "BSA " : "")}version {version}";
			string[] games = supported ? [] : [.. ArchiveVersions.GamesUsing(version)];
			var forGames = games.Length > 0
				? $" Games that use this version: {string.Join(", ", games)}."
				: string.Empty;

			AddProblem(ProblemType.InvalidArchive, Severity.Medium,
				$"This archive has an unsupported {detail}. {Profile.Definition.Name} archives are General or Texture, version {ArchiveVersionList()}.{forGames}",
				archive.RealPath, archive.Mod,
				"It may be for another game, or corrupted. Re-download the mod it belongs to.");
		}
	}

	private void CheckModules()
	{
		if (ModulesFull.Count > MaxModulesFull)
			AddProblem(ProblemType.LimitExceeded, Severity.Critical,
				$"You have {ModulesFull.Count} Full modules enabled. The limit is {MaxModulesFull}.",
				solution: "Convert modules to Light (ESL) where possible, or remove some.",
				url: UrlEslGuide);

		if (ModulesMedium.Count > MaxModulesMedium)
			AddProblem(ProblemType.LimitExceeded, Severity.Critical,
				$"You have {ModulesMedium.Count} Medium modules enabled. The limit is {MaxModulesMedium}.",
				solution: "Convert modules to Light (ESL) where possible, merge, or remove some.");

		if (ModulesLight.Count > MaxModulesLight)
			AddProblem(ProblemType.LimitExceeded, Severity.Critical,
				$"You have {ModulesLight.Count} Light modules enabled. The limit is {MaxModulesLight}.",
				solution: "Remove or merge modules. Merging with zMerge is risky and can break mods.");

		foreach (var (moduleName, module) in ModulesWinning)
			if (module is { IsLight: true, IsMedium: true })
				AddProblem(ProblemType.InvalidModule, Severity.Critical,
					$"[accent]{moduleName}[/accent] is [bad]flagged as both Light and Medium[/bad]. Modules should only be one or the other, and having both has [warning]undefined behavior[/warning].",
					solution: "Report it to the author, or remove whicher flag is not valid or intended.");

		foreach (var name in ModulesUnreadable)
		{
			if (!ModulesWinning.TryGetValue(name, out var module)) continue;

			AddProblem(ProblemType.InvalidModule, Severity.Critical,
				"This module could not be read. The cause is a permissions problem, an unexpected format, or corruption.",
				module.RealPath, module.Mod,
				"Re-download or reinstall the mod it belongs to.");
		}

		foreach (var name in ModulesOtherGame.Concat(ModulesUnknown))
		{
			if (!ModulesWinning.TryGetValue(name, out var module) || !module.WasRead ||
			    module.IsReadable != true) continue;

			var version = ModuleVersions.Format(module.HEDRVersion);
			string[] games = [.. ModuleVersions.GamesUsing(module.HEDRVersion)];
			var forGames = games.Length > 0
				? $" Games that use this version: {string.Join(", ", games)}."
				: string.Empty;
			var game = Profile.Definition.Name;

			AddProblem(ProblemType.InvalidModule, Severity.Critical,
				$"Module version [bad]{version}[/bad] is not valid for [accent]{game}[/accent], which uses [accent]{ModuleVersionList()}[/accent].{forGames}",
				module.RealPath, module.Mod,
				"Files with invalid versions [warning]should be replaced, recreated, or removed[/warning]. Fixing these requires advanced technical knowledge and involves hex editing the file to correct its data and structure. Use such mods [bad]AT YOUR OWN RISK[/bad] as they have [bad]undefined behavior and conflicts[/bad].");
		}
	}
}
