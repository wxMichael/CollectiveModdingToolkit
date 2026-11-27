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

namespace CollectiveModdingToolkit.Models.FileTypes;

/// <summary>
///     Where a DDS texture can be read from: a loose file, or a file inside a BA2 (GNRL archives hold whole DDS
///     files; DX10 archives hold the pixel data and a description to rebuild the header from).
/// </summary>
public sealed class TextureSource
{
	/// <summary>The largest texture that will be read into memory.</summary>
	private const long MaxBytes = 1L << 30;

	private TextureSource(string name, string location, string filePath, string? innerPath)
	{
		Name = name;
		Location = location;
		FilePath = filePath;
		InnerPath = innerPath;
	}

	/// <summary>The texture's file name.</summary>
	public string Name { get; }

	/// <summary>Where it is: the file's path, or the archive's path and the texture's path inside it.</summary>
	public string Location { get; }

	/// <summary>The loose file, or the archive that holds the texture.</summary>
	public string FilePath { get; }

	/// <summary>The texture's path inside <see cref="FilePath" />, or null for a loose file.</summary>
	public string? InnerPath { get; }

	/// <summary>True if the texture is inside an archive.</summary>
	public bool IsArchived => InnerPath != null;

	/// <summary>A loose DDS file.</summary>
	public static TextureSource FromFile(string path) => new(Path.GetFileName(path), path, path, null);

	/// <summary>A DDS file inside a BA2, of either type.</summary>
	/// <param name="archivePath">The BA2.</param>
	/// <param name="innerPath">The texture's path in the archive, e.g. "textures\foo\bar_d.dds".</param>
	public static TextureSource FromArchive(string archivePath, string innerPath) =>
		new(Path.GetFileName(innerPath.Replace('/', '\\')),
			$"{Path.GetFileName(archivePath)} > {innerPath.Replace('/', '\\')}", archivePath, innerPath);

	/// <summary>Reads the whole DDS file, header included.</summary>
	/// <exception cref="IOException">The file can't be read, or isn't in the archive.</exception>
	/// <exception cref="InvalidDataException">The archive is invalid, or the texture is too big.</exception>
	internal byte[] ReadAll()
	{
		if (InnerPath == null)
		{
			using FileStream stream = new(FilePath, FileMode.Open, FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete, 1 << 16);
			if (stream.Length > MaxBytes) throw new InvalidDataException("The texture is too large to view.");

			var data = new byte[stream.Length];
			stream.ReadExactly(data);
			return data;
		}

		var wanted = InnerPath.Replace('/', '\\');
		Ba2Entry? entry = null;
		foreach (var candidate in Ba2Reader.Read(FilePath))
			if (candidate.Path.Replace('/', '\\').Equals(wanted, StringComparison.OrdinalIgnoreCase))
			{
				entry = candidate;
				break;
			}

		if (entry == null) throw new FileNotFoundException("The texture isn't in the archive.", Location);
		if (entry.UnpackedSize > MaxBytes) throw new InvalidDataException("The texture is too large to view.");

		var pixels = Ba2Reader.ReadRange(FilePath, entry, 0, (int)entry.UnpackedSize) ??
		             throw new InvalidDataException("The texture's data in the archive is damaged.");
		if (!entry.IsTexture) return pixels;

		var header = Ba2Reader.BuildDdsHeader(entry);
		var file = new byte[header.Length + pixels.Length];
		header.CopyTo(file, 0);
		pixels.CopyTo(file, header.Length);
		return file;
	}
}
