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

// This file has no dependencies on the rest of the app so tools can link it directly.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace CollectiveModdingToolkit.Models.FileTypes;

/// <summary>
///     What the vanilla game's string tables contain, written by StringsTool and read by the Scanner.
/// </summary>
/// <param name="Game">Game ID, e.g. "fallout4".</param>
/// <param name="GameVersion">Version of the game executable the tables were exported from.</param>
/// <param name="IdEncoding">How <see cref="StringTableManifestSet.Ids" /> is encoded. See <see cref="StringTableIds" />.</param>
/// <param name="Sets">Distinct ID lists, by name. Languages of one table usually share a list.</param>
/// <param name="Files">Tables by lowercase file name, e.g. "fallout4_en.strings".</param>
internal sealed record StringTableManifest(
	string Game,
	string GameVersion,
	string IdEncoding,
	Dictionary<string, StringTableManifestSet> Sets,
	Dictionary<string, StringTableManifestFile> Files);

/// <param name="Count">Number of IDs.</param>
/// <param name="Ids">The sorted IDs, encoded.</param>
internal sealed record StringTableManifestSet(int Count, string Ids);

/// <param name="Count">Number of strings (directory entries) in the table.</param>
/// <param name="DataSize">Size of its string data in bytes.</param>
/// <param name="Set">Name of the entry in <see cref="StringTableManifest.Sets" /> with its IDs.</param>
/// <param name="Replacement">Strings that already contain U+FFFD in base game files, which aren't a mod's fault.</param>
internal sealed record StringTableManifestFile(int Count, long DataSize, string Set, int Replacement = 0);

/// <summary>
///     Compact text form of a sorted list of string IDs: differences as variable-length integers (7 bits per byte,
///     high bit means more follow), deflated, then Base64. The vanilla Fallout 4 lists come to about 80 KB.
/// </summary>
internal static class StringTableIds
{
	public const string Name = "delta-varint-zlib-base64";

	/// <summary>Encodes IDs, which are sorted and de-duplicated first.</summary>
	public static string Encode(IEnumerable<uint> ids)
	{
		var sorted = new SortedSet<uint>(ids);
		using MemoryStream raw = new();
		uint previous = 0;
		foreach (var id in sorted)
		{
			var delta = id - previous;
			previous = id;
			while (delta >= 0x80)
			{
				raw.WriteByte((byte)(delta | 0x80));
				delta >>= 7;
			}

			raw.WriteByte((byte)delta);
		}

		using MemoryStream packed = new();
		using (ZLibStream zlib = new(packed, CompressionLevel.SmallestSize, true))
		{
			raw.Position = 0;
			raw.CopyTo(zlib);
		}

		return Convert.ToBase64String(packed.ToArray());
	}

	/// <summary>Decodes IDs, in ascending order.</summary>
	/// <exception cref="InvalidDataException">The text isn't a valid encoding.</exception>
	public static uint[] Decode(string text)
	{
		try
		{
			using MemoryStream packed = new(Convert.FromBase64String(text));
			using ZLibStream zlib = new(packed, CompressionMode.Decompress);
			using MemoryStream raw = new();
			zlib.CopyTo(raw);

			List<uint> ids = [];
			uint previous = 0;
			uint delta = 0;
			var shift = 0;
			foreach (var b in raw.ToArray())
			{
				delta |= (uint)(b & 0x7F) << shift;
				if ((b & 0x80) != 0)
				{
					shift += 7;
					if (shift > 28) throw new InvalidDataException("ID is too large.");

					continue;
				}

				previous += delta;
				ids.Add(previous);
				delta = 0;
				shift = 0;
			}

			return [.. ids];
		}
		catch (FormatException e)
		{
			throw new InvalidDataException("Not valid Base64.", e);
		}
	}
}
