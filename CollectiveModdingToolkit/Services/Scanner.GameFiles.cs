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
using System.IO;
using System.Linq;
using CollectiveModdingToolkit.Models.FileTypes;

namespace CollectiveModdingToolkit.Services;

public static partial class Scanner
{
	private const string InterfaceArchive = "Fallout4 - Interface.ba2";

	/// <summary>
	///     Reads the winning override of a file. Null if not found, larger than <paramref name="maxSize" />, or can't be read.
	///     Archives are only checked if reading BA2s is enabled.
	/// </summary>
	private static GameFile? ReadGameFile(ScanContext c, string relative, int maxSize)
	{
		try
		{
			if (c.Files.TryGetValue(relative, out var loose))
			{
				var path = GetSourcePath(c.Manager, loose);
				return new FileInfo(path).Length > maxSize
					? null
					: new GameFile(loose, null, File.ReadAllBytes(path));
			}

			if (c.ArchiveWinners == null || !c.ArchiveWinners.TryGetValue(relative, out var archive)) return null;

			var inner = Ba2Reader.Read(archive, c.Token).FirstOrDefault(f =>
				f.Path.Replace('/', '\\').Equals(relative, StringComparison.OrdinalIgnoreCase));
			if (inner == null || inner.UnpackedSize > maxSize) return null;

			var name = Path.GetFileName(archive);
			var entry = c.Files.TryGetValue(name, out var indexed)
				? indexed
				: new Entry(name, archive, null, c.Game.DataPath, 0);
			return new GameFile(entry, inner, Ba2Reader.ReadStart(archive, inner, (int)inner.UnpackedSize));
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
		{
			Log.Warning($"Scanner: unable to read {relative}: {e.Message}");
			return null;
		}
	}

	/// <summary>Whether a file is the base game copy from the interface archive.</summary>
	private static bool IsFromInterfaceArchive(ScanContext c, GameFile file) =>
		file.Inner != null &&
		file.Entry.Relative.Equals(InterfaceArchive, StringComparison.OrdinalIgnoreCase) &&
		GetMod(c.Manager, file.Entry) == null;

	/// <summary>A file's contents, and where they came from.</summary>
	/// <param name="Entry">The loose file, or the archive the file is in.</param>
	/// <param name="Inner">The file inside the archive, if it is one.</param>
	/// <param name="Data">The contents.</param>
	private sealed record GameFile(Entry Entry, Ba2Entry? Inner, byte[] Data);
}
