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
using System.Linq;
using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

/// <summary>What a <see cref="Whitelist" />'s values are compared against.</summary>
internal enum WhitelistKey
{
	/// <summary>The problem file's name, or a texture's name for slot problems.</summary>
	FileName,

	/// <summary>The path relative to the scanned folder, or a texture's path for slot problems.</summary>
	RelativePath,

	/// <summary><see cref="RelativePath" />, but checked as a prefix.</summary>
	RelativePathPrefix,
}

internal sealed class Whitelist(WhitelistKey key, params string[] values)
{
	private readonly HashSet<string> _values = [with(StringComparer.OrdinalIgnoreCase), .. values.Select(Normalize)];

	public bool Matches(string? fileName, string? relativePath)
	{
		var candidate = key == WhitelistKey.FileName ? fileName : relativePath;
		if (string.IsNullOrEmpty(candidate)) return false;

		return key == WhitelistKey.RelativePathPrefix
			? _values.Any(v => Normalize(candidate).StartsWith(v, StringComparison.OrdinalIgnoreCase))
			: _values.Contains(Normalize(candidate));
	}

	private static string Normalize(string value) => value.Replace('/', '\\');
}

public static partial class Scanner
{
	// Known-good files that would otherwise be reported.
	// Problem types with texture slot checks (e.g. MaterialUnneededAlpha) match on the texture, not the material.
	private static readonly Dictionary<ProblemType, Whitelist[]> ProblemWhitelists = new()
	{
		[ProblemType.EmptyFile] =
		[
			new Whitelist(WhitelistKey.FileName,
				// Who's the General
				"0001A941_1.hkx",
				"00023D79_1.hkx",
				"000D9CA6_1.hkx",

				"CellOffsetGenerator_Custom.toml",
				"Hydra_Custom.toml"
			),
		],
		[ProblemType.FileCopy] =
		[
			new Whitelist(WhitelistKey.FileName,
				// Material and Model Fixes
				"DLC04_BillboardNukaQuantumNukaQuartz - copy.BGSM"
			),
		],
		[ProblemType.MaterialBlendNoDecal] =
		[
			new Whitelist(WhitelistKey.FileName,
				// Material and Model Fixes
				"VltNULLforSWAP.BGSM"
			),
		],
		[ProblemType.MaterialUnneededAlpha] =
		[
			new Whitelist(WhitelistKey.FileName,
				"WaterCoastFoamTile_n.DDS",

				// Material and Model Fixes
				"ColorNormalSpecUtility.dds"
			),
		],
		[ProblemType.TextureUnneededAlpha] =
		[
			new Whitelist(WhitelistKey.FileName,
				"WaterCoastFoamTile_n.DDS",
				"ColorNormalSpecUtility.dds"
			),
			new Whitelist(WhitelistKey.RelativePathPrefix,
				"Textures/LOD/",
				"Textures/DLC04/LOD/",
				"Textures/Missing/LOD/",

				// Material and Model Fixes
				"Textures/Effects/ColorNormalSpecUtility.dds"
			),
		],
		[ProblemType.TextureNonStandardFormat] =
		[
			new Whitelist(WhitelistKey.RelativePathPrefix,
				"Textures/LOD/",
				"Textures/DLC04/LOD/",
				"Textures/Missing/LOD/"
			),
		],
		[ProblemType.MaterialSlotMismatch] =
		[
			new Whitelist(WhitelistKey.RelativePath,
				// Material and Model Fixes
				"Textures/Shared/Black01_d.DDS",
				"Textures/Shared/Blue_d.DDS",
				"Textures/DLC01/Effects/DarkSwirlsInvertTileLite_n_n.dds",
				"Textures/DLC03/Effects/DLC03_DarkSwirlsInvertTileLite_n_n.dds",
				"Textures/Effects/SmokeBurstsDistort_d.dds",
				"Textures/Effects/IceTile_n.DDS",
				"Textures/Effects/ColorUtilityWurbleLiteNormal_n.DDS",

				// PRP
				"Textures/Architecture/Buildings/BldStreaks01_d.DDS"
			),
		],
		[ProblemType.MaterialNonStandardFormat] =
		[
			new Whitelist(WhitelistKey.RelativePath,
				// Material and Model Fixes
				"Textures/Shared/Black01_d.DDS",
				"Textures/Shared/Blue_d.DDS",
				"Textures/Effects/ColorWhiteUtility.DDS"
			),
		],
		[ProblemType.MaterialMissingChannel] =
		[
			new Whitelist(WhitelistKey.RelativePath,
				// Material and Model Fixes
				"Textures/DLC01/Effects/DarkSwirlsInvertTileLite_n_n.dds",
				"Textures/DLC03/Effects/DLC03_DarkSwirlsInvertTileLite_n_n.dds",
				"Textures/Effects/IceTile_n.DDS",
				"Textures/Effects/ColorUtilityWurbleLiteNormal_n.DDS"
			),
		],
	};

	/// <summary>Whether a problem of this type on the given file or texture is known-good and should be hidden.</summary>
	/// <param name="type">The problem type to check whitelists for.</param>
	/// <param name="fileName">The file's name. For slot problems, the texture's name.</param>
	/// <param name="relativePath">The file's relative path, if known.</param>
	internal static bool IsWhitelisted(ProblemType type, string? fileName, string? relativePath = null) =>
		ProblemWhitelists.TryGetValue(type, out var whitelists) &&
		whitelists.Any(w => w.Matches(fileName, relativePath));
}
