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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CollectiveModdingToolkit.Models.FileTypes;

namespace StringsTool;

internal static class Program
{
	private const string Usage = """
	                             StringsTool: exports what the base game's string tables contain, so the Scanner can tell
	                             when a mod or translation replacing one doesn't match the game version.

	                             Commands:
	                               export  (--game-dir <folder> | --strings <folder>) --out <json> [--game <id>] [--plugins <a,b,...>]
	                                   --game-dir  The game's install folder. Reads each plugin's tables from its BA2 archives
	                                               (e.g. "Fallout4 - Interface.ba2"). Loose files in Data\Strings are mods, so
	                                               they are ignored.
	                                   --strings   A folder of already extracted tables instead.
	                                   --plugins   Plugin names without extension. Default: Fallout 4 and its DLC.
	                                   --game      Game id written to the file. Default: fallout4.
	                                   Writes the JSON the app embeds as Assets/Strings/<game>.json.
	                               inspect <file or folder>
	                                   Checks tables and prints every problem found. Use it to confirm a set of files is clean.

	                             Run export again after a game update, then rerun the app's tests.
	                             """;

	private static readonly string[] Fallout4Plugins =
	[
		"Fallout4", "DLCRobot", "DLCworkshop01", "DLCCoast", "DLCworkshop02", "DLCworkshop03", "DLCNukaWorld",
	];

	private static int Main(string[] args)
	{
		if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
		{
			Console.WriteLine(Usage);
			return args.Length == 0 ? 1 : 0;
		}

		try
		{
			return args[0] switch
			{
				"export" => Export(ParseOptions(args.Skip(1).ToArray())),
				"inspect" when args.Length == 2 => Inspect(args[1]),
				_ => Fail($"Unknown command or arguments.\n\n{Usage}"),
			};
		}
		catch (Exception e) when (
			e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
		{
			return Fail(e.Message);
		}
	}

	private static int Fail(string message)
	{
		Console.Error.WriteLine(message);
		return 1;
	}

	private static Dictionary<string, string> ParseOptions(string[] args)
	{
		Dictionary<string, string> options = new(StringComparer.OrdinalIgnoreCase);
		for (var i = 0; i < args.Length; i += 2)
		{
			if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
				throw new ArgumentException($"Expected '--name value', got '{args[i]}'.");

			options[args[i][2..]] = args[i + 1];
		}

		return options;
	}

	/// <summary>One table's bytes, by file name.</summary>
	private static IEnumerable<(string Name, byte[] Data)> ReadTables(Dictionary<string, string> options,
		string[] plugins, out string version)
	{
		version = "unknown";
		if (options.TryGetValue("strings", out var folder))
			return Directory.EnumerateFiles(folder)
				.Select(static f => (Path.GetFileName(f), File.ReadAllBytes(f)))
				.ToList();

		if (!options.TryGetValue("game-dir", out var gameDir))
			throw new ArgumentException("Give --game-dir or --strings.");

		var exe = Path.Combine(gameDir, "Fallout4.exe");
		if (File.Exists(exe)) version = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "unknown";

		var data = Path.Combine(gameDir, "Data");
		List<(string, byte[])> tables = [];
		foreach (var archive in Directory.EnumerateFiles(data, "*.ba2"))
		{
			var archiveName = Path.GetFileName(archive);
			if (!plugins.Any(p => archiveName.StartsWith(p + " - ", StringComparison.OrdinalIgnoreCase))) continue;

			List<Ba2Entry> entries;
			try
			{
				entries = Ba2Reader.Read(archive);
			}
			catch (InvalidDataException)
			{
				continue; // textures, or a version this can't read: no strings in those
			}

			foreach (var entry in entries)
			{
				var path = entry.Path.Replace('/', '\\');
				if (!path.StartsWith("strings\\", StringComparison.OrdinalIgnoreCase) || entry.IsTexture) continue;

				var name = Path.GetFileName(path);
				if (!StringTableName.TryParse(name, out _)) continue;

				tables.Add((name, Ba2Reader.ReadStart(archive, entry, (int)entry.UnpackedSize)));
				Console.WriteLine($"  {name}  <- {archiveName}");
			}
		}

		return tables;
	}

	private static int Export(Dictionary<string, string> options)
	{
		if (!options.TryGetValue("out", out var outPath)) throw new ArgumentException("Give --out.");

		var game = options.GetValueOrDefault("game", "fallout4");
		var plugins = options.TryGetValue("plugins", out var list)
			? list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
			: Fallout4Plugins;

		var tables = ReadTables(options, plugins, out var version);

		// Languages of one table nearly always list the same IDs, so each list is stored once.
		Dictionary<string, StringTableManifestFile> files = new(StringComparer.Ordinal);
		Dictionary<string, StringTableManifestSet> sets = new(StringComparer.Ordinal);
		Dictionary<string, string> setByIds = new(StringComparer.Ordinal);
		var failed = 0;

		foreach (var (name, data) in tables.OrderBy(static t => t.Name, StringComparer.OrdinalIgnoreCase))
		{
			if (!StringTableName.TryParse(name, out var parsed) ||
			    !plugins.Contains(parsed.Plugin, StringComparer.OrdinalIgnoreCase))
				continue;

			var table = StringTable.Parse(data, parsed.Kind);
			if (table.Problems.Count > 0)
			{
				failed++;
				Console.Error.WriteLine($"{name} has problems and was skipped:");
				foreach (var problem in table.Problems) Console.Error.WriteLine($"  {problem.Message}");
				continue;
			}

			var ids = StringTableIds.Encode(table.Entries.Select(static e => e.Id));
			if (!setByIds.TryGetValue(ids, out var setName))
			{
				setName = parsed.Key;
				setByIds[ids] = setName;
				sets[setName] = new StringTableManifestSet(table.Entries.Count, ids);
			}

			files[parsed.Key] = new StringTableManifestFile(table.Entries.Count, table.ActualDataSize, setName,
				table.Encoding.Replacement.Count);
		}

		if (files.Count == 0) throw new InvalidDataException("No string tables found.");

		StringTableManifest manifest = new(game, version, StringTableIds.Name, sets, files);
		JsonSerializerOptions json = new()
		{
			WriteIndented = true,
			PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
			DictionaryKeyPolicy = null,
			DefaultIgnoreCondition = JsonIgnoreCondition.Never,
		};
		File.WriteAllText(outPath, JsonSerializer.Serialize(manifest, json) + "\n");
		Console.WriteLine(
			$"Wrote {files.Count} tables ({sets.Count} distinct ID lists) from game version {version} to {outPath}.");
		return failed == 0 ? 0 : 2;
	}

	private static int Inspect(string path)
	{
		var paths = Directory.Exists(path)
			? Directory.EnumerateFiles(path).Order(StringComparer.OrdinalIgnoreCase).ToArray()
			: [path];
		var bad = 0;
		var checkedCount = 0;

		foreach (var file in paths)
		{
			var name = Path.GetFileName(file);
			if (!StringTableName.TryParse(name, out var parsed)) continue;

			checkedCount++;
			var table = StringTable.Parse(File.ReadAllBytes(file), parsed.Kind);
			var enc = table.Encoding;
			List<string> notes = [];
			notes.AddRange(table.Problems.Select(static p => p.Message));
			if (enc.Legacy.Count > 0)
				notes.Add($"{enc.Legacy.Count:N0} not UTF-8 (e.g. {enc.Legacy.Samples.FirstOrDefault()})");
			if (enc.ByteOrderMark.Count > 0) notes.Add($"{enc.ByteOrderMark.Count:N0} with a BOM");
			if (enc.Replacement.Count > 0) notes.Add($"{enc.Replacement.Count:N0} with U+FFFD");
			if (enc.DoubleEncoded.Count > 0)
				notes.Add(
					$"{enc.DoubleEncoded.Count:N0} look double-encoded (e.g. {enc.DoubleEncoded.Samples.FirstOrDefault()})");

			Console.WriteLine(
				$"{name,-30} {table.Entries.Count,7:N0} strings  utf8={enc.Utf8,-7:N0} {(notes.Count == 0 ? "OK" : string.Join(" | ", notes))}");
			if (table.Problems.Count > 0) bad++;
		}

		Console.WriteLine($"{checkedCount} tables checked, {bad} with structural problems.");
		return bad == 0 ? 0 : 2;
	}
}
