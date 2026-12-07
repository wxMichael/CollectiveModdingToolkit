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
using System.Text.Json;
using Avalonia.Platform;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     The game's default value for each INI setting, from Bethini Pie's settings.json.
///     Used as a fallback when no INI file sets a value.
/// </summary>
internal static class GameSettingDefaults
{
	private const string Uri = "avares://CollectiveModdingToolkit/Assets/External/Bethini-Pie-Fallout-4-Plugin/settings.json";

	/// <summary>The INI file a setting belongs in when Bethini Pie doesn't name one.</summary>
	public const string DefaultIni = "Fallout4.ini";

	private static readonly Lazy<Dictionary<(string Section, string Key), Entry>> Defaults = new(Load);

	/// <returns>What Bethini Pie knows about the setting, or null if it's unknown.</returns>
	public static Entry? Get(string section, string key) =>
		Defaults.Value.TryGetValue((section, key), out var value) ? value : null;

	private static string? ValueText(JsonElement element) =>
		element.ValueKind switch
		{
			JsonValueKind.String => element.GetString(),
			JsonValueKind.Number => element.GetRawText(),
			_ => null,
		};

	private static Dictionary<(string, string), Entry> Load()
	{
		var result = new Dictionary<(string, string), Entry>(new SettingComparer());
		try
		{
			using var stream = AssetLoader.Open(new Uri(Uri));
			using var doc = JsonDocument.Parse(stream);
			if (!doc.RootElement.TryGetProperty("iniValues", out var values)) return result;

			foreach (var entry in values.EnumerateArray())
			{
				if (!entry.TryGetProperty("section", out var section) ||
				    !entry.TryGetProperty("name", out var name) ||
				    !entry.TryGetProperty("value", out var value) ||
				    !value.TryGetProperty("default", out var def) ||
				    section.GetString() is not { Length: > 0 } s ||
				    name.GetString() is not { Length: > 0 } n)
					continue;

				var text = ValueText(def);
				var recommended = value.TryGetProperty("recommended", out var rec) ? ValueText(rec) : null;
				var ini = entry.TryGetProperty("ini", out var iniElement) &&
				          iniElement.ValueKind == JsonValueKind.String &&
				          iniElement.GetString() is { Length: > 0 } named
					? named
					: DefaultIni;
				if (text != null) result.TryAdd((s, n), new Entry(text, ini, recommended));
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or System.IO.IOException)
		{
			// Fallbacks are best-effort; settings that no INI sets just stay unresolved.
		}

		return result;
	}

	/// <param name="Default">The game's default, as it would appear in an INI file.</param>
	/// <param name="Ini">The INI file the setting belongs in.</param>
	/// <param name="Recommended">Bethini Pie's recommended value, if it has one.</param>
	internal sealed record Entry(string Default, string Ini, string? Recommended);

	private sealed class SettingComparer : IEqualityComparer<(string Section, string Key)>
	{
		public bool Equals((string Section, string Key) x, (string Section, string Key) y) =>
			StringComparer.OrdinalIgnoreCase.Equals(x.Section, y.Section) &&
			StringComparer.OrdinalIgnoreCase.Equals(x.Key, y.Key);

		public int GetHashCode((string Section, string Key) obj) =>
			HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Section),
				StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Key));
	}
}
