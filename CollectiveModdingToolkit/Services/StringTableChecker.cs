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
using System.Linq;
using System.Text.Json;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.FileTypes;

namespace CollectiveModdingToolkit.Services;

/// <summary>One problem found with a string table.</summary>
/// <param name="Items">Individual strings the problem applies to, if it lists any.</param>
internal readonly record struct StringTableIssue(
	ProblemType Type,
	Severity Severity,
	string Summary,
	string? Solution = null,
	IReadOnlyList<string>? Items = null);

/// <summary>
///     The base game's string tables, as exported by StringsTool, to compare mod files against.
/// </summary>
internal sealed class VanillaStringTables(StringTableManifest manifest)
{
	private static readonly Dictionary<string, VanillaStringTables?> Cache = new(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, uint[]> _decoded = new(StringComparer.Ordinal);

	public string GameVersion => manifest.GameVersion;

	/// <summary>The tables of a game, or null if none were exported for it.</summary>
	public static VanillaStringTables? For(string gameId)
	{
		lock (Cache)
		{
			if (Cache.TryGetValue(gameId, out var cached)) return cached;

			VanillaStringTables? loaded = null;
			try
			{
				using var stream =
					AssetFiles.Open(new Uri($"avares://CollectiveModdingToolkit/Assets/Strings/{gameId}.json"));
				if (JsonSerializer.Deserialize(stream, AppJsonContext.Default.StringTableManifest) is { } manifest)
					loaded = new VanillaStringTables(manifest);
			}
			catch (Exception e) when (e is IOException or JsonException or FileNotFoundException
				                          or KeyNotFoundException)
			{
				Log.Warning($"Strings: no vanilla string table list for {gameId}: {e.Message}");
			}

			Cache[gameId] = loaded;
			return loaded;
		}
	}

	/// <summary>The game's table with this file name (<see cref="StringTableName.Key" />), or null if it has none.</summary>
	public VanillaTable? Find(string key)
	{
		if (!manifest.Files.TryGetValue(key, out var file) || !manifest.Sets.TryGetValue(file.Set, out var set))
			return null;

		lock (_decoded)
		{
			if (!_decoded.TryGetValue(file.Set, out var ids))
				_decoded[file.Set] = ids = StringTableIds.Decode(set.Ids);

			return new VanillaTable(file.Count, file.Replacement, ids);
		}
	}

	/// <param name="Ids">Ascending.</param>
	internal readonly record struct VanillaTable(int Count, int Replacement, uint[] Ids);
}

/// <summary>Checks Fallout 4 string tables (.STRINGS, .DLSTRINGS, .ILSTRINGS) for corruption and mismatches.</summary>
internal static class StringTableChecker
{
	/// <summary>Everything wrong with these breaks the table or the strings in it.</summary>
	private const Severity Error = Severity.Medium;

	private const Severity Warning = Severity.Low;

	private const string ReportSolution = "[accent]Report it[/accent] to the mod or translation author.";

	private const string RebuildSolution =
		ReportSolution + " The table needs to be [accent]rebuilt[/accent] from its plugin, e.g. with xTranslator.";

	private const int MaxItems = 100;

	/// <summary>Largest table that's read. Fallout 4's biggest is about 10 MB.</summary>
	public const long MaxSize = 256L * 1024 * 1024;

	/// <summary>Smallest table that's read. 8 bytes is an empty table.</summary>
	public const long MinSize = 9L;

	/// <summary>Checks a table's bytes.</summary>
	/// <param name="name">Its file name's parts, or null if the name isn't <c>Plugin_Language.EXT</c>.</param>
	/// <param name="kind">Its type, from the extension.</param>
	/// <param name="data">The file's bytes.</param>
	/// <param name="vanilla">The game's tables, to compare with if this replaces one.</param>
	/// <param name="gameLanguage">The language the game runs in (sLanguage), which decides how much a mismatch matters.</param>
	/// <param name="copyOfEnglish">Whether this is byte-for-byte the mod's English table of the same name.</param>
	public static List<StringTableIssue> Check(StringTableName? name, StringTableKind kind, byte[] data,
		VanillaStringTables? vanilla, string gameLanguage, bool copyOfEnglish = false)
	{
		var table = StringTable.Parse(data, kind);
		List<StringTableIssue> issues = [];

		foreach (var problem in table.Problems) issues.Add(FromProblem(problem));

		// An English table under another language's name is a placeholder, not text in the wrong encoding.
		if (copyOfEnglish && name is { IsKnownLanguage: true } copy &&
		    !copy.Language.Equals("en", StringComparison.OrdinalIgnoreCase))
			issues.Add(new StringTableIssue(ProblemType.StringTableCopy, Severity.NoImpact,
				$"This {copy.Language.ToUpperInvariant()} strings file is [warning]an exact copy of the mod's English file[/warning], so the text is not translated.",
				$"Get a [accent]translation[/accent] if you want this text in {copy.Language.ToUpperInvariant()}."));
		else
			CheckEncoding(table, name, vanilla, issues);

		if (name is { } n && vanilla?.Find(n.Key) is { } expected && table.HasDirectory)
			CheckAgainstGame(table, n, expected, vanilla, gameLanguage, issues);

		return issues;
	}

	private static StringTableIssue FromProblem(StringTableProblem problem) => problem.Kind switch
	{
		StringTableProblemKind.TooSmall or StringTableProblemKind.DirectoryTruncated => new StringTableIssue(
			ProblemType.InvalidStringTable, Error,
			$"This strings file is [bad]corrupt or incomplete[/bad]. {problem.Message}", RebuildSolution),
		StringTableProblemKind.DataSize => new StringTableIssue(ProblemType.StringTableSize, Error,
			$"This strings file's header [bad]doesn't match its contents[/bad]. {problem.Message}", RebuildSolution),
		_ => new StringTableIssue(ProblemType.StringTableEntries, Error,
			$"This strings file has [bad]invalid entries[/bad]. {problem.Message}", RebuildSolution,
			Cap(problem.Samples, problem.Count)),
	};

	private static void CheckEncoding(StringTable table, StringTableName? name, VanillaStringTables? vanilla,
		List<StringTableIssue> issues)
	{
		var encoding = table.Encoding;

		// Fallout 4 reads a string as UTF-8 and, if that's invalid, as a legacy code page. Windows-1252 is that code
		// page for the Latin-script languages (the base game's English files use it), so it's only a problem there if
		// mixed with UTF-8, because a string pasted into another through an alias is then decoded wrongly.
		if (encoding.Legacy.Count > 0 && name is { IsKnownLanguage: true } n)
		{
			if (!n.IsWestern)
				issues.Add(new StringTableIssue(ProblemType.StringTableEncoding, Error,
					$"[warning]{encoding.Legacy.Count:N0}[/warning] strings are [bad]not valid UTF-8[/bad]. The base game's {n.Language.ToUpperInvariant()} text is UTF-8. "
					+ "If the strings are English they are likely just untranslated, but otherwise ANSI text may display incorrectly.",
					"If these are translated, [accent]re-export[/accent] the strings as [accent]UTF-8[/accent] (without a byte order mark).",
					Cap(encoding.Legacy.Samples, encoding.Legacy.Count)));
			else if (encoding.Utf8 > 0)
				issues.Add(new StringTableIssue(ProblemType.StringTableEncoding, Warning,
					$"This file [warning]mixes encodings[/warning]: {encoding.Utf8:N0} strings are UTF-8 and "
					+ $"[warning]{encoding.Legacy.Count:N0}[/warning] are Windows-1252. Text that's inserted into a string of the other encoding "
					+ "(e.g. through an alias) will not display correctly.",
					"[accent]Re-export[/accent] the strings using [accent]one encoding[/accent], preferably UTF-8.",
					Cap(encoding.Legacy.Samples, encoding.Legacy.Count)));
		}

		if (encoding.ByteOrderMark.Count > 0)
			issues.Add(new StringTableIssue(ProblemType.StringTableEncoding, Warning,
				$"[warning]{encoding.ByteOrderMark.Count:N0}[/warning] strings [warning]start with a UTF-8 byte order mark[/warning], which the game "
				+ "treats as part of the text.",
				"[accent]Re-export[/accent] the strings as [accent]UTF-8 without a byte order mark[/accent].",
				Cap(encoding.ByteOrderMark.Samples, encoding.ByteOrderMark.Count)));

		var baseline = name is { } named ? vanilla?.Find(named.Key)?.Replacement ?? 0 : 0;
		if (encoding.Replacement.Count > baseline)
			issues.Add(new StringTableIssue(ProblemType.StringTableEncoding, Error,
				$"[warning]{encoding.Replacement.Count - baseline:N0}[/warning] strings contain [bad]the replacement character (�)[/bad], which means the "
				+ "original characters were lost in a bad conversion.",
				ReportSolution + " The text needs to be re-exported from its source with the right encoding.",
				Cap(encoding.Replacement.Samples, encoding.Replacement.Count)));

		if (encoding.DoubleEncoded.Count > 0)
			issues.Add(new StringTableIssue(ProblemType.StringTableEncoding, Error,
				$"[warning]{encoding.DoubleEncoded.Count:N0}[/warning] strings look [bad]double-encoded[/bad]: UTF-8 text that was converted as if it were "
				+ "ANSI, turning characters like \"é\" into \"Ã©\".",
				ReportSolution + " The text needs to be re-exported from its source with the right encoding.",
				Cap(encoding.DoubleEncoded.Samples, encoding.DoubleEncoded.Count)));
	}

	private static void CheckAgainstGame(StringTable table, StringTableName name,
		VanillaStringTables.VanillaTable expected, VanillaStringTables vanilla, string gameLanguage,
		List<StringTableIssue> issues)
	{
		HashSet<uint> actual = [.. table.Entries.Select(static e => e.Id)];
		uint[] missing = [.. expected.Ids.Where(id => !actual.Contains(id))];
		var known = expected.Ids.ToHashSet();
		uint[] extra = [.. actual.Where(id => !known.Contains(id)).Order()];
		if (missing.Length == 0 && extra.Length == 0) return;

		// A table for another language than the game runs in isn't used, so it matters less.
		var used = name.Language.Equals(gameLanguage, StringComparison.OrdinalIgnoreCase);
		var severity = missing.Length > 0 ? used ? Error : Warning : Severity.NoImpact;

		List<string> items = [.. missing.Take(MaxItems).Select(static id => $"Missing  0x{id:X8}")];
		if (missing.Length > MaxItems) items.Add($"... and {missing.Length - MaxItems:N0} more missing");
		items.AddRange(extra.Take(MaxItems).Select(static id => $"Extra    0x{id:X8}"));
		if (extra.Length > MaxItems) items.Add($"... and {extra.Length - MaxItems:N0} more extra");

		var parts = new List<string>();
		if (missing.Length > 0)
			parts.Add($"[bad]{missing.Length:N0} of the game's {expected.Count:N0} strings are missing[/bad]");
		if (extra.Length > 0) parts.Add($"{extra.Length:N0} strings are not in the game's file");

		issues.Add(new StringTableIssue(ProblemType.StringTableMismatch, severity,
			$"This replaces the game's {name.Plugin}_{name.Language} strings, but {string.Join(" and ", parts)}"
			+ "(game version {vanilla.GameVersion}). This file is probably [warning]for a different game version[/warning]."
			+ (missing.Length > 0
				? " Missing strings display as blank or a placeholder in-game."
				: " The extra strings are unused by the game itself."),
			"[accent]Get an updated translation or mod[/accent], or remove it to use the base game's text.",
			items));
	}

	private static List<string> Cap(IReadOnlyList<string> samples, int total)
	{
		List<string> items = [.. samples];
		if (total > samples.Count) items.Add($"... and {total - samples.Count:N0} more");
		return items;
	}
}
