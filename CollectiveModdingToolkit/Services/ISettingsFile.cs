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

namespace CollectiveModdingToolkit.Services;

/// <summary>How a setting's value relates to an expected value. See <see cref="ISettingsFile.Compare" />.</summary>
public enum SettingMatch
{
	/// <summary>The section or key isn't in the file.</summary>
	Missing,

	/// <summary>The key is present and equals the expected value.</summary>
	Equal,

	/// <summary>The key is present with a different value.</summary>
	Different,
}

/// <summary>A line (or the whole file) that couldn't be parsed. The rest of the file is still readable.</summary>
/// <param name="Path">The file it was found in.</param>
/// <param name="Line">1-based line number, or null if it applies to the whole file.</param>
/// <param name="Text">The offending line, if known.</param>
/// <param name="Message">What's wrong with it.</param>
public sealed record SettingsIssue(string Path, int? Line, string? Text, string Message)
{
	public override string ToString() => Line is { } n ? $"Line {n}: {Message}" : Message;
}

/// <summary>
///     A settings file (INI or TOML) that can be asked whether a setting exists and what it's set to. Section and key
///     names are case-insensitive. Values are exposed as text; TOML tables are addressed by dotted path
///     (<c>"tool.options"</c>), and keys at the top level of a TOML file are in section <c>""</c>.
/// </summary>
public interface ISettingsFile
{
	/// <summary>The file this was read from.</summary>
	string Path { get; }

	/// <summary>Syntax problems found while reading.</summary>
	IReadOnlyList<SettingsIssue> Issues { get; }

	/// <summary>Reads a settings file, choosing the parser from the extension (.toml, otherwise INI).</summary>
	/// <returns>Null if the file is missing or unreadable. Invalid syntax doesn't make this null; see <see cref="Issues" />.</returns>
	static ISettingsFile? Open(string path) =>
		System.IO.Path.GetExtension(path).Equals(".toml", StringComparison.OrdinalIgnoreCase)
			? TomlFile.TryRead(path)
			: IniFile.TryRead(path);

	bool HasSection(string section);

	/// <summary>Whether the key exists, even if its value is empty.</summary>
	bool Has(string section, string key);

	/// <returns>The value as text, or null if the section or key is missing.</returns>
	string? Get(string section, string key);

	bool TryGetInt(string section, string key, out int value)
	{
		value = 0;
		return Get(section, key) is { } raw &&
		       int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
	}

	bool TryGetDouble(string section, string key, out double value)
	{
		value = 0;
		return Get(section, key) is { } raw &&
		       double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
	}

	/// <summary>Reads 0/1 and true/false (any case).</summary>
	bool? GetBool(string section, string key)
	{
		var raw = Get(section, key)?.Trim();
		if (raw == null) return null;
		if (bool.TryParse(raw, out var b)) return b;
		return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d != 0 : null;
	}

	/// <summary>
	///     Compares a setting to an expected value. Values that both parse as numbers compare numerically (so
	///     <c>1</c> equals <c>1.0</c>); otherwise they compare as trimmed strings, ignoring case.
	/// </summary>
	SettingMatch Compare(string section, string key, string expected)
	{
		if (Get(section, key) is not { } actual) return SettingMatch.Missing;

		actual = actual.Trim();
		expected = expected.Trim();
		if (double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
		    double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var e))
			return a.Equals(e) ? SettingMatch.Equal : SettingMatch.Different;

		return actual.Equals(expected, StringComparison.OrdinalIgnoreCase)
			? SettingMatch.Equal
			: SettingMatch.Different;
	}
}
