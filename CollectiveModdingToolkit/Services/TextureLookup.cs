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
using System.Threading;
using CollectiveModdingToolkit.Materials;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.FileTypes;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     Finds the textures the game would load: loose files from Data and mods, plus everything in the archives it loads
///     (including the base game's). Reads each texture's header at most once.
/// </summary>
internal sealed class TextureLookup : ITextureLookup
{
	private readonly HashSet<string> _alphaRead = new(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, (string Archive, Ba2Entry Entry, TextureCoverage Coverage)> _archived =
		new(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, TextureFacts?> _facts = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, Scanner.Entry> _loose;
	private readonly TextureCoverage _looseCoverage;
	private readonly Func<Scanner.Entry, string> _sourcePath;
	private readonly string _texturesPrefix = @"textures\";

	/// <param name="loose">Every loose file the game would see, keyed by path relative to Data.</param>
	/// <param name="sourcePath">Gets the real file for a loose file.</param>
	/// <param name="looseCoverage">What the scan reports on loose textures themselves.</param>
	private TextureLookup(Dictionary<string, Scanner.Entry> loose, Func<Scanner.Entry, string> sourcePath,
		TextureCoverage looseCoverage)
	{
		_loose = loose;
		_sourcePath = sourcePath;
		_looseCoverage = looseCoverage;
	}

	public bool Exists(string path) => _loose.ContainsKey(path) || _archived.ContainsKey(path);

	public TextureFacts? GetFacts(string path, bool needsAlpha)
	{
		if (_facts.TryGetValue(path, out var cached) &&
		    (!needsAlpha || _alphaRead.Contains(path) || cached is not { Format: TextureFormatClass.Bc1 }))
			return cached;

		// Pixels are only read for BC1 textures whose alpha matters, once.
		var facts = Read(path, needsAlpha);
		_facts[path] = facts;
		if (needsAlpha) _alphaRead.Add(path);
		return facts;
	}

	public TextureCoverage GetCoverage(string path) =>
		_loose.ContainsKey(path) ? _looseCoverage :
		_archived.TryGetValue(path, out var archived) ? archived.Coverage : TextureCoverage.None;

	/// <summary>Indexes the textures in every archive the game loads.</summary>
	/// <param name="game">The game whose archives are indexed.</param>
	/// <param name="loose">The loose files found by the scan, by path.</param>
	/// <param name="sourcePath">Gives the path on disk of a loose file.</param>
	/// <param name="looseCoverage">What the scan reports on loose textures themselves.</param>
	/// <param name="archiveCoverage">What the scan reports on the textures in an archive, by archive file name.</param>
	/// <param name="progress">Receives a status message as archives are indexed. May be null.</param>
	/// <param name="token">Cancels the indexing.</param>
	public static TextureLookup Build(Game game, Dictionary<string, Scanner.Entry> loose,
		Func<Scanner.Entry, string> sourcePath, TextureCoverage looseCoverage,
		Func<string, TextureCoverage> archiveCoverage, Action<string>? progress, CancellationToken token)
	{
		TextureLookup lookup = new(loose, sourcePath, looseCoverage);
		// The archive loaded last wins, so go through them from the end.
		foreach (var name in Enumerable.Reverse(game.ArchivesLoadOrder))
		{
			token.ThrowIfCancellationRequested();
			if (!game.ArchivesWinning.TryGetValue(Game.ArchiveKey(name), out var archive)) continue;

			progress?.Invoke($"Indexing textures in {name}");
			var coverage = archiveCoverage(name);
			try
			{
				foreach (var entry in Ba2Reader.Read(archive.RealPath, token))
				{
					var path = entry.Path.Replace('/', '\\');
					if (path.StartsWith(lookup._texturesPrefix, StringComparison.OrdinalIgnoreCase))
						lookup._archived.TryAdd(path, (archive.RealPath, entry, coverage));
				}
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
			{
				// Unsupported or damaged archives are reported by the archive checks, not here.
				Log.Warning($"Scanner: unable to index textures in {name}: {e.Message}");
			}
		}

		return lookup;
	}

	private TextureFacts? Read(string path, bool needsAlpha)
	{
		try
		{
			// Loose files win over archives, as in the game.
			if (_loose.TryGetValue(path, out var loose))
			{
				var real = _sourcePath(loose);
				DDS dds = new(Path.GetFileName(real), real, null);
				dds.ReadHeader();
				return dds.IsReadable == true
					? dds.ReadFacts(needsAlpha ? ReadLoose(real, dds.DataOffset) : null)
					: null;
			}

			if (!_archived.TryGetValue(path, out var archived)) return null;

			var texture = archived.Entry;
			DDS header = new(Path.GetFileName(path), archived.Archive, null);
			header.ReadHeader(texture.IsTexture
				? Ba2Reader.BuildDdsHeader(texture)
				: Ba2Reader.ReadStart(archived.Archive, texture, 148));
			if (header.IsReadable != true) return null;

			var dataOffset = texture.IsTexture ? 0 : header.DataOffset;
			return header.ReadFacts(needsAlpha
				? (offset, count) =>
				{
					try
					{
						return Ba2Reader.ReadRange(archived.Archive, texture, dataOffset + offset, count);
					}
					catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
					{
						return null;
					}
				}
				: null);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
		{
			return null;
		}
	}

	private static Func<long, int, byte[]?> ReadLoose(string path, int dataOffset) => (offset, count) =>
	{
		try
		{
			using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
				4096);
			stream.Seek(dataOffset + offset, SeekOrigin.Begin);
			var buffer = new byte[count];
			return stream.ReadAtLeast(buffer, count, false) == count ? buffer : null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	};
}
