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
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IniParser;
using IniParser.Exceptions;
using IniParser.Model;
using IniParser.Model.Configuration;
using IniParser.Parser;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     A parsed INI file. Section and key names are case-insensitive.
///     Several files can be layered, later ones overriding earlier ones.
/// </summary>
public sealed partial class IniFile : ISettingsFile
{
	[GeneratedRegex(@"^\s*[;#](.*)")]
	private static partial Regex CommentRegex { get; }

	private static readonly IniParserConfiguration ParserConfig = new()
	{
		AllowCreateSectionsOnFly = true,
		AllowDuplicateKeys = true, // Tested in Fallout 4
		AllowDuplicateSections = true, // Tested in Fallout 4
		AllowKeysWithoutSection = true,
		AssigmentSpacer = string.Empty,
		CaseInsensitive = true, // Tested in Fallout 4
		CommentRegex = CommentRegex,
		SkipInvalidLines = false, // Collected in parser.Errors
		ThrowExceptionsOnError = false,
	};

	private readonly IniData _data;

	private readonly List<SettingsIssue> _issues;

	private IniFile(IniData data, string path, List<SettingsIssue> issues, IReadOnlyList<IniFile>? layers = null)
	{
		_data = data;
		Path = path;
		_issues = issues;
		Layers = layers ?? [this];
	}

	/// <summary>
	///     The individual files this was built from, in override order.
	///     A single file is its own only layer.
	/// </summary>
	public IReadOnlyList<IniFile> Layers { get; }

	public IReadOnlyList<SettingsIssue> Issues => _issues;

	/// <summary>The file this was read from. For layered files, the first one.</summary>
	public string Path { get; }

	public bool HasSection(string section) => _data.Sections.ContainsSection(section);

	/// <summary>Whether the key exists, even if its value is empty.</summary>
	public bool Has(string section, string key) => _data.Sections.ContainsSection(section) &&
	                                               _data[section].ContainsKey(key);

	/// <returns>The raw value, or null if the section or key is missing.</returns>
	public string? Get(string section, string key) =>
		Has(section, key) ? _data[section][key] : null;

	public bool TryGetInt(string section, string key, out int value)
	{
		value = 0;
		return Get(section, key) is { } raw &&
		       int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
	}

	public bool TryGetDouble(string section, string key, out double value)
	{
		value = 0;
		return Get(section, key) is { } raw &&
		       double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
	}

	/// <summary>Reads 0/1 and true/false, case-insensitive.</summary>
	public bool? GetBool(string section, string key)
	{
		var raw = Get(section, key)?.Trim();
		if (raw == null) return null;
		if (bool.TryParse(raw, out var b)) return b;
		return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d != 0 : null;
	}

	/// <returns>The layer read from the file with this name (case-insensitive), or null.</returns>
	public IniFile? GetLayer(string fileName) =>
		Layers.FirstOrDefault(l =>
			System.IO.Path.GetFileName(l.Path).Equals(fileName, StringComparison.OrdinalIgnoreCase));

	/// <summary>Reads a single file.</summary>
	/// <exception cref="IOException" />
	/// <exception cref="UnauthorizedAccessException" />
	/// <exception cref="ParsingException" />
	public static IniFile Read(string path)
	{
		var data = Parse(path, out var issues);
		return new IniFile(data, path, issues);
	}

	/// <summary>
	///     Reads files in order, each overriding the ones before it (like Fallout4.ini then Fallout4Custom.ini).
	///     Files that don't exist are skipped.
	/// </summary>
	/// <returns>Null if none of the files exist.</returns>
	/// <exception cref="IOException" />
	/// <exception cref="UnauthorizedAccessException" />
	/// <exception cref="ParsingException" />
	public static IniFile? ReadLayered(params string[] paths)
	{
		List<IniFile> layers = [];
		foreach (var path in paths)
			if (File.Exists(path))
				layers.Add(Read(path));

		if (layers.Count == 0) return null;
		if (layers.Count == 1) return layers[0];

		// Merge into a copy so the first layer stays exactly what its file says.
		var merged = (IniData)layers[0]._data.Clone();
		foreach (var layer in layers.Skip(1)) merged.Merge(layer._data);

		return new IniFile(merged, layers[0].Path, [.. layers.SelectMany(l => l._issues)], layers);
	}

	/// <summary>Like <see cref="Read" />, but returns null instead of throwing if the file is missing or unreadable.</summary>
	public static IniFile? TryRead(string path)
	{
		try
		{
			return File.Exists(path) ? Read(path) : null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ParsingException)
		{
			Log.Error($"Unable to read INI {path}", e);
			return null;
		}
	}

	private static IniData Parse(string path, out List<SettingsIssue> issues)
	{
		var parser = new IniDataParser(ParserConfig);
		var data = new FileIniDataParser(parser).ReadFile(path, Encoding.UTF8);
		issues = [];
		if (parser.HasError)
			foreach (var e in parser.Errors)
				issues.Add(e is ParsingException p
					? new SettingsIssue(path, p.LineNumber, p.LineValue, "Invalid syntax.")
					: new SettingsIssue(path, null, null, e.Message));

		return data;
	}

	/// <returns>The names of the keys in the section, empty if it's missing.</returns>
	public IEnumerable<string> Keys(string section)
	{
		if (!_data.Sections.ContainsSection(section)) yield break;

		foreach (var key in _data[section]) yield return key.KeyName;
	}
}
