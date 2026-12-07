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
using System.IO;
using System.Linq;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit.Models;

/// <summary>The effective value of a setting and the file that decided it.</summary>
public sealed record ResolvedSetting(string Section, string Key, string Value, IniFile Source)
{
	/// <summary>The value as an integer, or null if it isn't one.</summary>
	public int? AsInt => Source.TryGetInt(Section, Key, out var value) ? value : null;

	/// <summary>The value as a floating-point number, or null if it isn't one.</summary>
	public double? AsDouble => Source.TryGetDouble(Section, Key, out var value) ? value : null;

	/// <summary>The value as a bool (0/1 or true/false), or null if it isn't one.</summary>
	public bool? AsBool => Source.GetBool(Section, Key);
}

// Final values of INI settings, after every file that can override them.
public partial class Game
{
	private List<IniFile>? _pluginInis;

	/// <summary>
	///     INIs named after enabled plugins (Plugin.ini for Plugin.esp) in plugin load order. Read on first use.
	/// </summary>
	public IReadOnlyList<IniFile> PluginInis => _pluginInis ??= ReadPluginInis();

	/// <summary>
	///     Every INI that can set a game setting, lowest priority first: Fallout4.ini, Fallout4Custom.ini,
	///     Fallout4Prefs.ini, then plugin INIs in load order. Files that don't exist are skipped.
	/// </summary>
	public IEnumerable<IniFile> SettingsLayers =>
		new[] { GetGameIni("Fallout4.ini"), GetGameIni("Fallout4Custom.ini"), GetGameIni("Fallout4Prefs.ini") }
			.OfType<IniFile>()
			.Concat(PluginInis);

	/// <summary>
	///     The final value of a setting, accounting for the game INIs and every enabled plugin's INI.
	///     To check a single file instead, use <see cref="GetGameIni" /> or <see cref="PluginInis" />.
	/// </summary>
	/// <returns>Null if no file sets it.</returns>
	public ResolvedSetting? ResolveSetting(string section, string key)
	{
		foreach (var ini in SettingsLayers.Reverse())
			if (ini.Get(section, key) is { } value)
				return new ResolvedSetting(section, key, value, ini);

		return null;
	}

	private List<IniFile> ReadPluginInis()
	{
		List<IniFile> result = [];
		foreach (var module in ModulesLoadOrder)
		{
			var path = Path.Combine(DataPath, Path.ChangeExtension(module, ".ini"));
			path = Manager.Resolve(path)?.SourcePath ?? path;
			if (IniFile.TryRead(path) is { } ini) result.Add(ini);
		}

		return result;
	}
}
